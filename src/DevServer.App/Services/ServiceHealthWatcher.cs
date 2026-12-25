using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.ServiceManager;
using Microsoft.Extensions.Logging;

namespace DevServer.App.Services;

/// <summary>The realization of <see cref="IServiceHealthWatcher"/>.</summary>
/// <remarks>
/// <para>
/// What is installed comes from <see cref="IInstalledServices"/>, as for every page. It is kept
/// here and read again only when something was written: asking every five seconds for as long as
/// the window is open read every settings file each time, for a list that seldom changes. What
/// counts as a problem lives only in <see cref="Classify"/>, which reads two booleans straight
/// off <see cref="ServiceReport"/> and invents nothing beyond them.
/// </para>
/// <para>
/// Registered as a singleton and started once, by <see cref="TrayIconService"/>. Nothing
/// else may start a second instance, or the "one poll" invariant the interface documents
/// stops being true.
/// </para>
/// </remarks>
internal sealed class ServiceHealthWatcher : IServiceHealthWatcher
{
    /// <summary>
    /// How often the machine is asked. Short enough that "red the instant a service reports
    /// a problem" is true within a few seconds rather than minutes; long enough that a tray
    /// icon is not itself the reason ten status reads happen every second on a machine with
    /// several servers installed.
    /// </summary>
    /// <remarks>
    /// No existing convention in this codebase to follow here — nothing else polls
    /// (`13`/App.xaml.cs's remarks confirm every other screen reads on navigation or after a
    /// command). Five seconds is this file's own choice, not a value read from anywhere
    /// else, and is worth the owner's confirmation if a different cadence is expected.
    /// </remarks>
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(5);

    private readonly IInstalledServices _installed;
    private readonly IInstalledChanges _changes;
    private readonly IServiceOperations _services;
    private readonly ILogger<ServiceHealthWatcher> _log;

    /// <summary>The last answer that was written to the log.</summary>
    private (int Count, ServiceHealthSnapshot Snapshot)? _said;

    /// <summary>What is installed, as it was last read, and what tells whether that is still so.</summary>
    private IReadOnlyList<InstalledService>? _kept;
    private InstalledStamp? _keptAt;

    /// <summary>The installations of the last reading, kept or not: their files are what is looked at.</summary>
    private InstallationRecord[] _records = [];

    private CancellationTokenSource? _cts;
    private Task? _loop;

    public ServiceHealthWatcher(
        IInstalledServices installed,
        IInstalledChanges changes,
        IServiceOperations services,
        ILogger<ServiceHealthWatcher> log)
    {
        _installed = installed;
        _changes = changes;
        _services = services;
        _log = log;
    }

    public event EventHandler<ServiceHealthSnapshot>? HealthChanged;

    public event EventHandler<IReadOnlyList<string>>? Ended;

    /// <summary>What had ended by itself at the last look, by where it is installed. Null before the first one.</summary>
    private HashSet<string>? _ended;

    public ServiceHealthSnapshot Current { get; private set; } = ServiceHealthSnapshot.Healthy;

    public void Start()
    {
        if (_cts is not null)
        {
            return;
        }

        _cts = new CancellationTokenSource();
        _loop = Task.Run(() => RunAsync(_cts.Token));
    }

    public void Dispose()
    {
        if (_cts is null)
        {
            return;
        }

        _cts.Cancel();

        try
        {
            _loop?.Wait(TimeSpan.FromSeconds(2));
        }
        catch (AggregateException ex) when (ex.InnerExceptions.All(inner => inner is OperationCanceledException))
        {
            // Expected: RunAsync observes the cancellation and unwinds through its own
            // catch below. Anything else is rethrown by not being caught here.
        }
        finally
        {
            _cts.Dispose();
            _cts = null;
            _loop = null;
        }
    }

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        try
        {
            // Read once immediately rather than waiting out the first interval, so the icon
            // reflects reality from the moment the tray entry appears instead of showing
            // green-by-default for up to PollInterval.
            await PollOnceAsync(cancellationToken).ConfigureAwait(false);

            using var timer = new PeriodicTimer(PollInterval);

            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                await PollOnceAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // Stop() cancelling the token. Not a failure.
        }
    }

    internal async Task PollOnceAsync(CancellationToken cancellationToken)
    {
        try
        {
            var subjects = await InstalledAsync(cancellationToken).ConfigureAwait(false);

            IReadOnlyList<ServiceReport> reports = subjects.Count == 0
                ? []
                : await _services.StatusAsync([.. subjects.Select(s => s.Subject)], cancellationToken)
                    .ConfigureAwait(false);

            var snapshot = Classify(subjects, reports);

            // Only when the answer is another one. Written at every look, it was eight of ten
            // lines in the log, and what somebody opens the log for was among the other two.
            var answer = (subjects.Count, snapshot);

            if (answer != _said)
            {
                _said = answer;
                _log.LogDebug(
                    "Service health check: {Count} subject(s), {IsHealthy}",
                    subjects.Count,
                    snapshot.IsHealthy ? "healthy" : $"problem ({snapshot.Problem} on {snapshot.ServiceDisplayName})");
            }

            Apply(snapshot);
            Tell(subjects, reports);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            // A defect in a collaborator (`14` §17.2), not an operational condition — the
            // module contracts this reads do not themselves report failure through an
            // exception. Logged and skipped rather than propagated: a health check that
            // crashed its own background loop over one bad read would leave the tray frozen
            // on whatever it last knew, silently, which is worse than one missed tick.
            _log.LogWarning(ex, "A service health check did not complete; the tray icon keeps its last known state");
        }
    }

    private void Apply(ServiceHealthSnapshot snapshot)
    {
        if (snapshot == Current)
        {
            return;
        }

        Current = snapshot;
        HealthChanged?.Invoke(this, snapshot);
    }

    /// <summary>Tells of what has ended since the last look, all of it at once.</summary>
    private void Tell(IReadOnlyList<InstalledService> subjects, IReadOnlyList<ServiceReport> reports)
    {
        var ended = subjects.Zip(reports)
            .Where(pair => pair.Second is { IsRegistered: true, TerminatedUnexpectedly: true })
            .DistinctBy(pair => pair.First.Subject.Installation.InstallRoot)
            .ToDictionary(pair => pair.First.Subject.Installation.InstallRoot, pair => NameOf(pair.First.Name, pair.Second));
        var before = _ended;
        _ended = [.. ended.Keys];

        if (before is not null && ended.Where(server => !before.Contains(server.Key)).Select(server => server.Value).ToArray() is { Length: > 0 } names)
        {
            Ended?.Invoke(this, names);
        }
    }

    private static string NameOf(string packageName, ServiceReport report) =>
        string.IsNullOrWhiteSpace(report.DisplayName) ? packageName : report.DisplayName;

    /// <summary>Which report earns a red icon, and why — the only rule this file owns.</summary>
    /// <remarks>
    /// The owner's own wording: red the instant any <em>registered</em> service reports
    /// Impaired or TerminatedUnexpectedly; green otherwise, including nothing registered at
    /// all. <c>IsRegistered</c> is checked explicitly so a Package that simply has not been
    /// registered yet — the ordinary state of most installs — never reads as a problem.
    /// </remarks>
    private static ServiceHealthSnapshot Classify(
        IReadOnlyList<InstalledService> subjects,
        IReadOnlyList<ServiceReport> reports)
    {
        for (var index = 0; index < reports.Count && index < subjects.Count; index++)
        {
            var report = reports[index];

            if (!report.IsRegistered)
            {
                continue;
            }

            if (report.TerminatedUnexpectedly)
            {
                return Problem(subjects[index].Name, report, ServiceHealthProblemKind.Terminated);
            }

            if (report.IsRunning && report.RequirementNotRunning)
            {
                return Problem(subjects[index].Name, report, ServiceHealthProblemKind.Impaired);
            }
        }

        return ServiceHealthSnapshot.Healthy;
    }

    private static ServiceHealthSnapshot Problem(
        string packageName,
        ServiceReport report,
        ServiceHealthProblemKind kind) => new()
        {
            IsHealthy = false,
            ServiceDisplayName = NameOf(packageName, report),
            Problem = kind,
        };

    /// <summary>What is installed: the list that is kept, as long as nothing was written since it was read.</summary>
    private async Task<IReadOnlyList<InstalledService>> InstalledAsync(CancellationToken cancellationToken)
    {
        // Before reading: what is written meanwhile is then a change at the next look.
        var now = _changes.Stamp(_records);

        if (_kept is { } kept && _keptAt == now)
        {
            return kept;
        }

        _kept = null;

        var before = _records;
        var installed = await _installed.ListAsync(cancellationToken).ConfigureAwait(false);
        _records = Records(installed);

        // Not kept when it may be wrong only for now. Nothing at all is also what a store says that could
        // not be read, and a settings file may have been in use. Nor when other files were looked at than
        // those that were read: a setting saved in between would never be seen. Each costs one more reading.
        if (now.Store is not null && installed.Count > 0 && installed.All(entry => entry.Settings.IsSuccess) &&
            _records.Select(record => record.InstallRoot).SequenceEqual(before.Select(record => record.InstallRoot)))
        {
            _kept = installed;
            _keptAt = now;
        }

        return installed;
    }

    private static InstallationRecord[] Records(IReadOnlyList<InstalledService> installed) =>
        [.. installed.Select(entry => entry.Record)];
}
