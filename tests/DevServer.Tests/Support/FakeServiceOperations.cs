using DevServer.Core.Domain;
using DevServer.Core.Modules.ServiceManager;
using DevServer.Core.Results;

namespace DevServer.Tests.Support;

/// <summary>
/// The Service Manager as a screen sees it: what the machine says about each installed
/// version, and a record of what was asked of it.
/// </summary>
/// <remarks>
/// <para>
/// <b><see cref="StartAsync"/> and <see cref="RestartAsync"/> throw by default, and that is
/// the point.</b> CR-16 says nothing starts because a screen was opened, and a double that
/// quietly answered a start would let that regression pass every test in the suite. A
/// screen that reaches either of these fails here, loudly, with the rule in the message.
/// </para>
/// <para>
/// <b><see cref="Startable"/> is the one way past that, and it is opt-in per test.</b> A
/// Project's start <em>is</em> a user asking (CR-16), and it runs through this contract with
/// <c>ServiceRequester.ForProject</c> attached (CR-4), so the tests that cover it need a
/// double that answers rather than throws. Setting it is a sentence in the arrangement of the
/// one test that means it — every other test keeps the guard by saying nothing.
/// </para>
/// <para>
/// A report is keyed by the installation it belongs to and defaults to "declares no
/// service" — which is the true answer for most Packages and the one a screen has to
/// render as a Package with nothing to control rather than as a missing row.
/// </para>
/// <para>
/// A start or a stop rewrites the stored report before returning it, so a status read a
/// caller performs afterwards agrees with what the operation reported. That ordering is what
/// makes "asked again rather than trusted" testable: a screen that reported its own request
/// would look identical until the stored report and the returned one are made to differ.
/// </para>
/// </remarks>
internal sealed class FakeServiceOperations : IServiceOperations
{
    private readonly Dictionary<string, ServiceReport> _reports = new(StringComparer.Ordinal);
    private readonly List<ServiceSubject> _stops = [];
    private readonly List<ServiceStartRequest> _starts = [];
    private readonly List<string> _operations = [];

    /// <summary>Every subject a stop was asked for, in order.</summary>
    public IReadOnlyList<ServiceSubject> Stops => _stops;

    /// <summary>Every start request, in order, including who it was attributed to (CR-4).</summary>
    public IReadOnlyList<ServiceStartRequest> Starts => _starts;

    /// <summary>Every start and stop, interleaved, as <c>"start:&lt;package&gt;"</c>.</summary>
    /// <remarks>
    /// The two lists above answer "what" and this one answers "in what order" — which is the
    /// only way to assert CR-46(a)'s derived order and a restart's stop-then-start shape.
    /// </remarks>
    public IReadOnlyList<string> Operations => _operations;

    /// <summary>When true, a start answers instead of throwing. Off by default; see the remarks.</summary>
    public bool Startable { get; init; }

    /// <summary>When set, a start leaves the service where it was and reports this.</summary>
    public Problem? StartRefusal { get; init; }

    /// <summary>The Packages whose start refuses, when the refusal must be one of several.</summary>
    public HashSet<string> Unstartable { get; } = new(StringComparer.Ordinal);

    /// <summary>How many times the batch status was read.</summary>
    /// <remarks>
    /// Counted because "read once and held" and "asked again after acting" produce the same
    /// screen and differ only in this number.
    /// </remarks>
    public int StatusReads { get; private set; }

    /// <summary>When set, every batch status throws it instead of reporting.</summary>
    /// <remarks>
    /// The shape a screen meets when a realization is backed by something that goes away
    /// underneath it — a defect (`14` §17.2), which must reach the user as a sentence
    /// rather than as an unhandled exception.
    /// </remarks>
    public Exception? Unavailable { get; init; }

    /// <summary>When set, a stop leaves the service where it was and reports this.</summary>
    public Problem? StopRefusal { get; init; }

    /// <summary>Arranges what the machine says about one installed version.</summary>
    public FakeServiceOperations Declaring(
        InstallationRecord record,
        ServiceRunState state,
        bool isRegistered = true,
        bool terminatedUnexpectedly = false,
        bool requirementNotRunning = false,
        params Problem[] problems)
    {
        ArgumentNullException.ThrowIfNull(record);

        _reports[Key(record.PackageId, record.Version)] = new ServiceReport
        {
            PackageId = record.PackageId,
            Version = record.Version,
            Name = ServiceName.Derive(record.PackageId, record.Version),
            IsDeclared = true,
            IsRegistered = isRegistered,
            State = state,
            StartType = ServiceStartType.Manual,
            TerminatedUnexpectedly = terminatedUnexpectedly,

            // Stated by the caller rather than worked out here, because the real module can
            // only answer it from several subjects at once (CR-40 consequence 1) and a
            // double that derived it would be answering a different question.
            RequirementNotRunning = requirementNotRunning,
            Problems = [.. problems],
        };

        return this;
    }

    public Task<ServiceReport> StatusAsync(
        ServiceSubject subject,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(For(subject));

    public Task<IReadOnlyList<ServiceReport>> StatusAsync(
        IReadOnlyList<ServiceSubject> subjects,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(subjects);

        StatusReads++;

        if (Unavailable is not null)
        {
            throw Unavailable;
        }

        IReadOnlyList<ServiceReport> reports = [.. subjects.Select(For)];

        return Task.FromResult(reports);
    }

    public Task<ServiceReport> StartAsync(
        ServiceStartRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!Startable)
        {
            throw new NotSupportedException(
                "Nothing starts a service except a user asking for it (CR-16). A screen reached this.");
        }

        // The real one asks for the port and prepares the sites with this token.
        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled<ServiceReport>(cancellationToken);
        }

        _starts.Add(request);

        return Task.FromResult(Settle(request.Subject, "start", running: true));
    }

    public Task<ServiceReport> StopAsync(
        ServiceSubject subject,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(subject);

        _stops.Add(subject);

        return Task.FromResult(Settle(subject, "stop", running: false));
    }

    public Task<ServiceReport> RestartAsync(
        ServiceStartRequest request,
        CancellationToken cancellationToken = default) => cancellationToken.IsCancellationRequested
        ? Task.FromCanceled<ServiceReport>(cancellationToken)
        : Startable
        ? Task.FromResult(Settle(request.Subject, "restart", running: true))
        : throw new NotSupportedException(
            "Nothing restarts a service except a user asking for it (CR-16). A screen reached this.");

    /// <summary>
    /// Moves the stored report to where the verb asked for, unless it was arranged to refuse.
    /// </summary>
    /// <remarks>
    /// The store is rewritten before the report is returned, so a status read a caller performs
    /// afterwards agrees with what the operation reported. That ordering is what makes "asked
    /// again rather than trusted" testable.
    /// </remarks>
    private ServiceReport Settle(ServiceSubject subject, string verb, bool running)
    {
        var record = subject.Installation;
        var key = Key(record.PackageId, record.Version);
        var current = For(subject);

        _operations.Add($"{verb}:{record.PackageId.Value}");

        var refusal = running
            ? StartRefusal ?? (Unstartable.Contains(record.PackageId.Value)
                ? Problem.Error(ProblemCodes.ServiceStartFailed, detail: record.PackageId.Value)
                : null)
            : StopRefusal;

        var settled = refusal is { } problem
            ? current with { Problems = [problem] }
            : current with
            {
                State = running ? ServiceRunState.Running : ServiceRunState.Stopped,
                TerminatedUnexpectedly = false,
                Problems = [.. current.Problems.Where(entry => entry.Severity < ProblemSeverity.Error)],
            };

        _reports[key] = settled;

        return settled;
    }

    public IReadOnlyList<StartedService> StartedInThisSession() => [];

    /// <summary>What this double says about one subject, defaulting to "declares nothing".</summary>
    private ServiceReport For(ServiceSubject subject)
    {
        var record = subject.Installation;

        return _reports.TryGetValue(Key(record.PackageId, record.Version), out var report)
            ? report
            : new ServiceReport
            {
                PackageId = record.PackageId,
                Version = record.Version,
                Name = ServiceName.Derive(record.PackageId, record.Version),
                IsDeclared = false,
                IsRegistered = false,
                State = ServiceRunState.NotRegistered,
            };
    }

    private static string Key(PackageId packageId, string version) => $"{packageId.Value}|{version}";
}
