using DevServer.Core.Abstractions;
using DevServer.Core.Modules.ServiceManager;
using DevServer.Core.Modules.VersionManager;
using Microsoft.Extensions.Logging;

namespace DevServer.App.Services;

/// <summary>The realization of <see cref="IServiceHealthWatcher"/>.</summary>
/// <remarks>
/// <para>
/// <see cref="ReadSubjectsAsync"/> mirrors <c>ServicesViewModel.ReadSubjectsAsync</c>
/// deliberately and by name: both ask the same three contracts the same question — every
/// installed version, paired with the configuration its service was declared against — and
/// a third implementation of "how do I get subjects" would be the drift a shared source of
/// truth is supposed to prevent. What is duplicated here is the assembly, not a rule; the
/// rule (what counts as a problem) lives only in <see cref="Classify"/>, which reads two
/// booleans straight off <see cref="ServiceReport"/> and invents nothing beyond them.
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

    private readonly IPackageIndexSource _catalog;
    private readonly IVersionManager _versions;
    private readonly IPackageConfigurationStore _configuration;
    private readonly IServiceOperations _services;
    private readonly ILogger<ServiceHealthWatcher> _log;

    /// <summary>The last answer that was written to the log.</summary>
    private (int Count, ServiceHealthSnapshot Snapshot)? _said;

    private CancellationTokenSource? _cts;
    private Task? _loop;

    public ServiceHealthWatcher(
        IPackageIndexSource catalog,
        IVersionManager versions,
        IPackageConfigurationStore configuration,
        IServiceOperations services,
        ILogger<ServiceHealthWatcher> log)
    {
        _catalog = catalog;
        _versions = versions;
        _configuration = configuration;
        _services = services;
        _log = log;
    }

    public event EventHandler<ServiceHealthSnapshot>? HealthChanged;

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

    private async Task PollOnceAsync(CancellationToken cancellationToken)
    {
        try
        {
            var subjects = await ReadSubjectsAsync(cancellationToken).ConfigureAwait(false);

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

    /// <summary>Which report earns a red icon, and why — the only rule this file owns.</summary>
    /// <remarks>
    /// The owner's own wording: red the instant any <em>registered</em> service reports
    /// Impaired or TerminatedUnexpectedly; green otherwise, including nothing registered at
    /// all. <c>IsRegistered</c> is checked explicitly so a Package that simply has not been
    /// registered yet — the ordinary state of most installs — never reads as a problem.
    /// </remarks>
    private static ServiceHealthSnapshot Classify(
        IReadOnlyList<(ServiceSubject Subject, string PackageName)> subjects,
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
                return Problem(subjects[index].PackageName, report, ServiceHealthProblemKind.Terminated);
            }

            if (report.IsRunning && report.RequirementNotRunning)
            {
                return Problem(subjects[index].PackageName, report, ServiceHealthProblemKind.Impaired);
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
            ServiceDisplayName = string.IsNullOrWhiteSpace(report.DisplayName) ? packageName : report.DisplayName,
            Problem = kind,
        };

    /// <summary>
    /// Every installed version, paired with the name to show and the configuration its
    /// service was declared against — the same question <c>ServicesViewModel</c> asks the
    /// same three contracts (see this type's remarks).
    /// </summary>
    private async Task<List<(ServiceSubject Subject, string PackageName)>> ReadSubjectsAsync(
        CancellationToken cancellationToken)
    {
        var subjects = new List<(ServiceSubject, string)>();
        var catalog = await _catalog.ReadAsync(cancellationToken).ConfigureAwait(false);

        foreach (var summary in catalog.Value ?? [])
        {
            foreach (var record in await _versions.InstalledAsync(summary.PackageId, cancellationToken)
                .ConfigureAwait(false))
            {
                var configuration = await _configuration
                    .ReadAsync(record.PackageId, record.Version, record.InstallRoot, cancellationToken)
                    .ConfigureAwait(false);

                subjects.Add((
                    new ServiceSubject
                    {
                        Installation = record,
                        ConfigurationValues = configuration.Value?.Values
                            ?? new Dictionary<string, string>(StringComparer.Ordinal),
                    },
                    summary.Name));
            }
        }

        return subjects;
    }
}
