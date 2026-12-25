using System.Collections.Concurrent;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Results;
using Microsoft.Extensions.Logging;

namespace DevServer.Core.Modules.ServiceManager.Workflow;

/// <summary>
/// Controls the registered Windows services the installed Packages expose.
/// </summary>
/// <remarks>
/// <para>
/// Everything it depends on is an outward capability (`14` §8.2 Category A) or a Package
/// Definition projection (Category B). There is no module among them, which is what keeps
/// this a leaf: §6.11 permits it no edges, and a dependency on the Version Manager to look
/// up an installation would have been the first one.
/// </para>
/// <para>
/// <b>The only state it holds is who asked.</b> Everything else — registered, running,
/// disabled — is read from the Service Control Manager on every call, because the machine is
/// the authority and a cached answer is how a screen comes to report a service that stopped
/// ten minutes ago. What cannot be read from the machine is intent: Windows knows a service
/// is stopped and does not know anybody expected otherwise, so this module keeps the one
/// fact that turns "stopped" into "died" (CR-34 consequence 4).
/// </para>
/// <para>
/// That state is per session and deliberately not persisted. A record surviving a restart
/// would claim this application started something it did not — the service may have been
/// started at boot by Windows, by another user, or by the Services applet — and CR-4's rule
/// is about what <em>this</em> run started.
/// </para>
/// </remarks>
public sealed class ServiceManagerModule : IServiceOperations
{
    /// <summary>How often readiness is re-asked while waiting.</summary>
    /// <remarks>
    /// Short enough that a server which comes up quickly is not made to look slow, long
    /// enough that waiting thirty seconds is not thirty seconds of connection attempts
    /// against a port something else may be listening on.
    /// </remarks>
    private static readonly TimeSpan ReadinessInterval = TimeSpan.FromMilliseconds(250);

    private readonly IDeclaredServiceSource _declared;

    /// <summary>
    /// Which Packages declare a requirement on which, so a report can say that a service is
    /// running without the one it depends on (CR-40 consequence 1).
    /// </summary>
    /// <remarks>
    /// A Package Definition projection (`14` §8.2 Category B), the position
    /// <see cref="IDeclaredServiceSource"/> already occupies here — not a module, so this
    /// module keeps the empty edge set §6.11 gives it. The relation is declared
    /// (<c>17</c> §3.3) and only that layer may read a declaration, so asking it is the only
    /// way this one can know a web server needs a runtime without knowing what either is.
    /// </remarks>
    private readonly IDeclaredRequirementSource _requirements;

    private readonly IServiceRegistry _registry;

    /// <summary>
    /// How a declared readiness port is observed.
    /// </summary>
    /// <remarks>
    /// The same capability the port-conflict rule uses, asked the opposite question. Reusing
    /// it means there is one definition in this application of what "something is listening
    /// there" means, rather than a diagnostic and a start that could disagree about the same
    /// port on the same machine.
    /// </remarks>
    private readonly IPortProbe _ports;

    /// <summary>What a web server has to be told before it starts (CR-53). A capability, not an edge.</summary>
    private readonly IProjectSites _sites;

    /// <summary>Says which servers an operation has stopped for its own work. A capability, not an edge.</summary>
    private readonly IPackageActivity? _activity;
    private readonly IClock _clock;
    private readonly ILogger<ServiceManagerModule> _log;

    /// <summary>How many stops of each service are on their way.</summary>
    private readonly ConcurrentDictionary<string, int> _stopping = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The starts whose unexpected end is in the log already.</summary>
    private readonly ConcurrentDictionary<string, DateTimeOffset> _saidGone = new(StringComparer.Ordinal);

    /// <summary>The services whose missing requirement is in the log already.</summary>
    private readonly ConcurrentDictionary<string, bool> _saidLacking = new(StringComparer.Ordinal);

    /// <summary>What this session started, keyed by the derived service name.</summary>
    private readonly ConcurrentDictionary<string, StartedService> _started =
        new(StringComparer.OrdinalIgnoreCase);

    public ServiceManagerModule(
        IDeclaredServiceSource declared,
        IDeclaredRequirementSource requirements,
        IServiceRegistry registry,
        IPortProbe ports,
        IProjectSites sites,
        IClock clock,
        ILogger<ServiceManagerModule> log,
        IPackageActivity? activity = null)
    {
        _activity = activity;
        _declared = declared;
        _requirements = requirements;
        _registry = registry;
        _ports = ports;
        _sites = sites;
        _clock = clock;
        _log = log;
    }

    /// <inheritdoc />
    public Task<ServiceReport> StatusAsync(ServiceSubject subject, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(subject);

        return Task.FromResult(Observe(subject));
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<ServiceReport>> StatusAsync(
        IReadOnlyList<ServiceSubject> subjects,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(subjects);

        // One report per subject, in order, including the Packages that declare no service.
        // A list that dropped them would have a screen show fewer rows than it asked about,
        // which reads as a failure to answer rather than as an answer.
        var observed = subjects.Select(Observe).ToArray();

        // And the one thing only this overload can establish, because it is the only one
        // holding more than one installation at a time.
        return await WithUnmetRequirementsAsync(observed, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<ServiceReport> StartAsync(
        ServiceStartRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var subject = request.Subject;
        var service = _declared.Service(subject.Installation, subject.ConfigurationValues);

        if (service is null)
        {
            return NotDeclared(subject);
        }

        var name = NameOf(subject);
        var entry = _registry.Query(name);

        if (Refuse(subject, service, name, entry) is { } refusal)
        {
            return refusal;
        }

        var running = entry.State == ServiceRunState.Running;
        var prepared = await _sites.PrepareAsync(subject, running, cancellationToken).ConfigureAwait(false);

        if (!prepared.IsSuccess)
        {
            return Observe(subject, service, name, [.. prepared.Problems]);
        }

        if (running && prepared.Value)
        {
            // It read its settings when it started. Without this a new Project would be started,
            // reported as running and answered by another one's folder.
            var stopped = await StopAsync(name, service.ReadinessPort, cancellationToken).ConfigureAwait(false);

            if (!stopped.IsSuccess)
            {
                return Observe(subject, service, name, [.. stopped.Problems, .. prepared.Problems]);
            }

            running = false;
        }

        // Asked again: the program AI tools use, or the window, may have started this very service meanwhile, and then
        // it is the service itself that has the port.
        if (!running && await HolderOfPortAsync(service, cancellationToken).ConfigureAwait(false) is { } holder &&
            _registry.Query(name).State != ServiceRunState.Running)
        {
            _log.LogWarning("Service {Service} was not started: {Holder}", name.Value, holder);

            return Observe(
                subject, service, name, [Problem.Error(ProblemCodes.ServicePortInUse, name.Value, holder)]);
        }

        var started = await _registry.StartAsync(name, cancellationToken).ConfigureAwait(false);

        if (!started.IsSuccess)
        {
            _log.LogWarning(
                "Service {Service} for {Package} {Version} did not start",
                name.Value,
                subject.Installation.PackageId.Value,
                subject.Installation.Version);

            return Observe(subject, service, name, [.. started.Problems]);
        }

        // Recorded before readiness is waited for, not after. The service is running from
        // this moment whatever the readiness check goes on to say, and a record written only
        // on a fully successful start would leave a running service this application had no
        // note of — which is the one thing CR-4's rule cannot survive.
        _started[name.Value] = new StartedService
        {
            Name = name,
            PackageId = subject.Installation.PackageId,
            Version = subject.Installation.Version,
            RequestedBy = request.RequestedBy,
            At = _clock.UtcNow,
        };

        var problems = await AwaitReadinessAsync(service, name, cancellationToken).ConfigureAwait(false);

        return Observe(subject, service, name, [.. problems, .. prepared.Problems]);
    }

    /// <summary>
    /// What listens on the port this service needs, or null when it is free. A service that has
    /// just stopped may hold it a moment longer, so a taken port is asked about again.
    /// </summary>
    private async Task<string?> HolderOfPortAsync(DeclaredService service, CancellationToken cancellationToken)
    {
        if (service.ReadinessPort is not { } port)
        {
            return null;
        }

        if (await _ports.IsReleasedAsync(port, cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        var holder = await _ports.DescribeListenerAsync(port, cancellationToken).ConfigureAwait(false);

        return $"{port}: {holder ?? "in use"}";
    }

    /// <inheritdoc />
    public async Task<ServiceReport> StopAsync(
        ServiceSubject subject,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(subject);

        var service = _declared.Service(subject.Installation, subject.ConfigurationValues);

        if (service is null)
        {
            return NotDeclared(subject);
        }

        var name = NameOf(subject);
        var entry = _registry.Query(name);

        if (!entry.IsRegistered)
        {
            return Observe(
                subject,
                service,
                name,
                [Problem.Warning(ProblemCodes.ServiceNotRegistered, name.Value)]);
        }

        var stopped = await StopAsync(
            name, entry.State == ServiceRunState.Running ? service.ReadinessPort : null, cancellationToken).ConfigureAwait(false);

        return Observe(subject, service, name, [.. stopped.Problems]);
    }

    /// <param name="usedPort">The port it answers on, when it was running.</param>
    private async Task<OperationResult> StopAsync(ServiceName name, int? usedPort, CancellationToken cancellationToken)
    {
        // Whoever looks meanwhile sees a service that is gone, and must not take that for a crash.
        _stopping.AddOrUpdate(name.Value, 1, (_, stops) => stops + 1);

        try
        {
            var stopped = await _registry.StopAsync(name, cancellationToken).ConfigureAwait(false);

            if (stopped.IsSuccess)
            {
                // Forgotten on a successful stop, and only then. The record's whole job is to
                // distinguish "we stopped it" from "it stopped"; keeping it after a stop the user
                // asked for would report the next observation as an unexpected termination. The same
                // goes for a web server that is only started again to read its sites (CR-88).
                _started.TryRemove(name.Value, out _);

                // "Stopped" is taken to mean that the port can be used. Not reported when it stays
                // taken: another program may have it, and the next start says which.
                if (usedPort is { } port && !await _ports.IsReleasedAsync(port, CancellationToken.None).ConfigureAwait(false))
                {
                    _log.LogWarning("Service {Service} has stopped and port {Port} is still in use", name.Value, port);
                }
            }

            return stopped;
        }
        finally
        {
            _stopping.AddOrUpdate(name.Value, 0, (_, stops) => stops - 1);
        }
    }

    /// <inheritdoc />
    public async Task<ServiceReport> RestartAsync(
        ServiceStartRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var stopped = await StopAsync(request.Subject, cancellationToken).ConfigureAwait(false);

        // A restart whose stop failed does not go on to start something that never stopped.
        // The Service Control Manager would refuse the start anyway; what matters is that the
        // user is told the stop is the half that failed, rather than meeting a start failure
        // for a service that is still running.
        if (stopped.Problems.Any(problem => problem.Severity >= ProblemSeverity.Error))
        {
            return stopped;
        }

        return await StartAsync(request, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public IReadOnlyList<StartedService> StartedInThisSession() =>
        [.. _started.Values.OrderBy(started => started.At)];

    // ---- observation ----

    /// <summary>Reads what the machine says, and adds the one thing it cannot say.</summary>
    private ServiceReport Observe(ServiceSubject subject)
    {
        var service = _declared.Service(subject.Installation, subject.ConfigurationValues);

        return service is null
            ? NotDeclared(subject)
            : Observe(subject, service, NameOf(subject), []);
    }

    private ServiceReport Observe(
        ServiceSubject subject,
        DeclaredService service,
        ServiceName name,
        IReadOnlyList<Problem> reported)
    {
        var entry = _registry.Query(name);
        var problems = new List<Problem>(reported);
        var record = _started.TryGetValue(name.Value, out var started) ? started : null;

        // Crash detection, and the only place it can happen: this application asked for a
        // start, the machine says the service is not running, and nothing asked it to stop — a
        // repair, a removal and the program AI tools start do, through the registry, which says so.
        // Neither half of that sentence is knowable from the other side alone.
        var terminated =
            record is not null &&
            _stopping.GetValueOrDefault(name.Value) == 0 &&
            entry.IsRegistered &&
            entry.State is ServiceRunState.Stopped &&
            !entry.WasAskedToStop &&
            !IsHeld(name);

        // Once: a page that is open looks every few seconds.
        if (terminated && (!_saidGone.TryGetValue(name.Value, out var said) || said != record!.At))
        {
            _saidGone[name.Value] = record!.At;
            _log.LogWarning(
                "Service {Service} for {Package} {Version} is no longer running and nothing stopped it",
                name.Value,
                subject.Installation.PackageId.Value,
                subject.Installation.Version);
        }

        if (terminated)
        {
            problems.Add(Problem.Error(ProblemCodes.ServiceTerminatedUnexpectedly, name.Value));
        }

        if (entry.State == ServiceRunState.Unknown)
        {
            problems.Add(Problem.Warning(ProblemCodes.ServiceStateUnreadable, name.Value));
        }

        return new ServiceReport
        {
            PackageId = subject.Installation.PackageId,
            Version = subject.Installation.Version,
            Name = name,
            IsDeclared = true,
            IsRegistered = entry.IsRegistered,
            State = entry.State,
            DisplayName = service.DisplayName,
            StartType = entry.StartType,
            StartedBy = record?.RequestedBy,
            StartedAt = record?.At,
            TerminatedUnexpectedly = terminated,
            Problems = problems,
        };
    }

    /// <summary>
    /// Marks every running service whose declaration requires one that is not running.
    /// </summary>
    /// <remarks>
    /// <para>
    /// CR-40 consequence 1. Two services now have to be started rather than one, and the
    /// consequence a user meets is a server that starts, serves what it holds itself, and
    /// hands everything else to a listener nobody started. The tool answers that with its
    /// own error and this application would otherwise have said nothing — so the row that
    /// reads "Running" is the row that has to carry the correction.
    /// </para>
    /// <para>
    /// <b>Only the batch overload can answer it</b>, and that is a property of the question
    /// rather than a shortcut: the fact is about two installations at once, and a report
    /// produced for one subject has no standing to describe the other. A caller that
    /// controls a service and then re-reads only that one gets a row that has forgotten the
    /// notice — which is why both screens re-read the whole list after a control.
    /// </para>
    /// <para>
    /// <b>Reported per Package and not per installed version.</b> Several versions of a
    /// runtime may be installed and one of them serving is enough, because a web server
    /// points at an address rather than at a version — so the requirement is unmet only when
    /// nothing the required Package installed is running.
    /// </para>
    /// <para>
    /// Silent when the declarations cannot be read at all. Nothing here can then establish
    /// the relationship, and a notice raised on a guess would send a user to start something
    /// that was never needed.
    /// </para>
    /// <para>
    /// <b>Silent as well where nothing served needs it</b> (CR-88). A web server names the runtime it can pass
    /// pages to, and a Project that is answered by a program of its own has none for it: the user of such
    /// Projects only was told for as long as they ran that something was missing.
    /// </para>
    /// </remarks>
    private async Task<IReadOnlyList<ServiceReport>> WithUnmetRequirementsAsync(
        ServiceReport[] observed, CancellationToken cancellationToken)
    {
        if (observed.Length == 0 || !_requirements.CanReadDeclarations)
        {
            return observed;
        }

        var present = observed.Select(report => report.PackageId).Distinct().ToArray();

        // A Package is "not serving" only when it has something to serve with. One that
        // declares no service is not a prerequisite anybody can start, and treating it as
        // one would mark every web server whose declaration names a command line tool.
        var idle = present
            .Where(candidate => observed.Any(
                report => report.PackageId == candidate && report.IsDeclared))
            .Where(candidate => !observed.Any(
                report => report.PackageId == candidate && report.IsRunning))
            .ToArray();

        if (idle.Length == 0)
        {
            return observed;
        }

        var lacking = idle
            .SelectMany(candidate => _requirements.Dependants(candidate, present).Select(dependant => (Dependant: dependant, Missing: candidate)))
            .ToLookup(entry => entry.Dependant, entry => entry.Missing);
        var reports = new List<ServiceReport>(observed.Length);

        foreach (var report in observed)
        {
            if (!report.IsRunning)
            {
                _saidLacking.TryRemove(report.Name.Value, out _);
            }

            if (!report.IsRunning || !lacking.Contains(report.PackageId) ||
                !await _sites.NeedsAsync(report.PackageId, report.Version, [.. lacking[report.PackageId]], cancellationToken).ConfigureAwait(false))
            {
                reports.Add(report);
                continue;
            }

            // Once for as long as it runs: somebody looks every few seconds.
            if (_saidLacking.TryAdd(report.Name.Value, true))
            {
                _log.LogInformation(
                    "Service {Service} for {Package} {Version} is running and something it requires is not",
                    report.Name.Value,
                    report.PackageId.Value,
                    report.Version);
            }

            reports.Add(report with
            {
                RequirementNotRunning = true,
                Problems =
                [
                    .. report.Problems,
                    Problem.Warning(ProblemCodes.ServiceRequirementNotRunning, report.Name.Value),
                ],
            });
        }

        return reports;
    }

    /// <summary>The answer for a Package that exposes nothing controllable.</summary>
    /// <remarks>
    /// A report rather than an absence, and a warning rather than an error: most of the
    /// shipped catalog is command line tools, and a screen reporting a fault for each of them
    /// would be reporting that a compiler is not a server.
    /// </remarks>
    private static ServiceReport NotDeclared(ServiceSubject subject) => new()
    {
        PackageId = subject.Installation.PackageId,
        Version = subject.Installation.Version,
        Name = NameOf(subject),
        IsDeclared = false,
        IsRegistered = false,
        State = ServiceRunState.NotRegistered,
        Problems = [Problem.Warning(ProblemCodes.ServiceNotDeclared, subject.Installation.PackageId.Value)],
    };

    /// <summary>Why a start must not be attempted, or nothing.</summary>
    /// <remarks>
    /// All are states the user can act on and none is a fault. A service that
    /// is not registered needs registering — which is an installation's act, not this
    /// module's. A disabled one was disabled by somebody, and the start type belongs to the
    /// user (CR-4 revision 2): asking the Service Control Manager anyway would produce an
    /// access error that says nothing about the choice behind it.
    /// </remarks>
    private ServiceReport? Refuse(
        ServiceSubject subject,
        DeclaredService service,
        ServiceName name,
        ServiceRegistryEntry entry)
    {
        if (!entry.IsRegistered)
        {
            return Observe(
                subject,
                service,
                name,
                [Problem.Warning(ProblemCodes.ServiceNotRegistered, name.Value)]);
        }

        // Its entry is there, and its files are only half there.
        if (IsHeld(name))
        {
            return Observe(subject, service, name, [Problem.Warning(ProblemCodes.ServiceBeingRepaired, name.Value)]);
        }

        return entry.StartType == ServiceStartType.Disabled
            ? Observe(subject, service, name, [Problem.Warning(ProblemCodes.ServiceDisabled, name.Value)])
            : null;
    }

    /// <summary>
    /// Waits for the evidence the declaration names that the tool is actually serving.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A started process is not a ready service. Without this, a start would report success
    /// the instant the Service Control Manager accepted it and a Project would proceed
    /// against a database that has not finished opening its files.
    /// </para>
    /// <para>
    /// A declaration observing nothing but the process waits for nothing, and that is
    /// honest rather than lax: <c>processAlive</c> is the weakest evidence a declaration can
    /// name, and manufacturing a delay would not turn it into a stronger one.
    /// </para>
    /// <para>
    /// The bound expiring is reported as its own condition and never as a failed start. The
    /// service <em>is</em> running; what is unproven is whether the tool inside it is
    /// serving, and those send the user to two different places.
    /// </para>
    /// </remarks>
    private async Task<IReadOnlyList<Problem>> AwaitReadinessAsync(
        DeclaredService service,
        ServiceName name,
        CancellationToken cancellationToken)
    {
        if (service.ReadinessPort is not { } port)
        {
            return [];
        }

        // Counted rather than measured against a clock. The injected clock is the one every
        // recorded timestamp comes from (Rule 12) and it is legitimately frozen in a test —
        // so a loop that compared it against a deadline would be a loop that never ends on
        // the one bench where this code is exercised. Attempts derived from the declared
        // bound give the same behaviour in production and terminate everywhere.
        var attempts = (int)Math.Max(1, Math.Ceiling(service.ReadinessTimeout / ReadinessInterval));

        for (var attempt = 0; attempt < attempts; attempt++)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                // Not reported as unready. The user stopped waiting; the service is still
                // starting, and saying it failed to become ready would describe the machine
                // by what the person watching it did.
                return [];
            }

            if (await _ports.IsInUseAsync(port, cancellationToken).ConfigureAwait(false))
            {
                return [];
            }

            // Between attempts only. Waiting after the last probe would spend the interval
            // proving nothing and would make every unready start report a quarter of a second
            // later than it knew.
            if (attempt < attempts - 1)
            {
                await Task.Delay(ReadinessInterval, cancellationToken).ConfigureAwait(false);
            }
        }

        _log.LogWarning(
            "Service {Service} started and nothing was listening on {Port} within {Timeout}",
            name.Value,
            port,
            service.ReadinessTimeout);

        return [Problem.Warning(ProblemCodes.ServiceNotReady, name.Value)];
    }

    private bool IsHeld(ServiceName name) => _activity?.IsHeld(name) == true;

    private static ServiceName NameOf(ServiceSubject subject) =>
        ServiceName.Derive(subject.Installation.PackageId, subject.Installation.Version);
}
