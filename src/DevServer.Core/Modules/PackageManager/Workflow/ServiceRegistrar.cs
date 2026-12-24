using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Results;
using Microsoft.Extensions.Logging;

namespace DevServer.Core.Modules.PackageManager.Workflow;

/// <summary>
/// The registration half of an installation and the deregistration half of a removal.
/// </summary>
/// <remarks>
/// <para>
/// <b>Why this is the Package Manager's and not the Service Manager's.</b> CR-3(a) requires a
/// removal to deregister and CR-3(b) requires a failed registration to be undone <em>inside
/// the operation</em>. Both are acts of an operation that already has an approval, a restore
/// point and a history row, and `02` draws no edge from the Package Manager to the Service
/// Manager. So registration reaches the machine the way the search path already does — an
/// outward capability every module may use (`14` §6.13, §6.14 rule 3) — rather than through
/// an edge invented to make the work fit.
/// </para>
/// <para>
/// <b>Why it is not a step.</b> A <c>defineService</c> step records a definition and changes
/// nothing (`17` §3.5), and it must stay that way: steps run inside the pipeline's ordered
/// execution, and a step that raised a consent prompt would put an elevation dialog in the
/// middle of an operation the user has already approved, with a restore point held open
/// behind it. The definition is read here, after the steps have put the files where the
/// definition points.
/// </para>
/// <para>
/// <b>Every method here is safe to call for a Package that declares no service.</b> That is
/// what lets the three workflows call it unconditionally instead of each deciding whether a
/// Package is the kind that has one — which is the branch on tool identity Rule 3 forbids,
/// arriving as an <c>if</c> in a workflow.
/// </para>
/// <para>
/// <b>None of them can be stopped.</b> Each is short and bounded, and each is half of something:
/// a server that has been told to stop, or files whose entry does not describe them yet.
/// </para>
/// </remarks>
internal sealed class ServiceRegistrar
{
    private readonly IDeclaredServiceSource _declared;
    private readonly IServiceRegistry _registry;
    private readonly IPackageActivity _activity;
    private readonly ILogger _log;

    public ServiceRegistrar(
        IDeclaredServiceSource declared, IServiceRegistry registry, IPackageActivity activity, ILogger log)
    {
        _declared = declared;
        _registry = registry;
        _activity = activity;
        _log = log;
    }

    /// <summary>Whether this installation exposes anything that would be registered.</summary>
    /// <remarks>
    /// Asked before the user is asked to approve, so the effect list names a service
    /// registration only when one is going to happen. An approval that mentioned a Windows
    /// service for every Package would train the user to stop reading it.
    /// </remarks>
    public bool Declares(InstallationRecord record, IReadOnlyDictionary<string, string> values) =>
        _declared.Service(record, values) is not null;

    /// <summary>
    /// Ensures the service this installation exposes is registered, and reports what it took.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Idempotent by query rather than by attempt. The name is derived from identity and
    /// version, so an entry that already carries it describes <em>this</em> installation at
    /// <em>this</em> root — there is nothing to change and nothing to prompt for, which is
    /// what lets a repair re-declare a service (`17` §4.2) without a second consent dialog.
    /// </para>
    /// <para>
    /// <paramref name="replace"/> is for the one caller that knows better: settings that were just
    /// saved may be on the command line the entry holds.
    /// </para>
    /// <para>
    /// <b>A failed registration is undone before this returns</b> (Rule 13, CR-3(b)). The
    /// helper takes back what it created inside the elevated process, because it is the only
    /// party that can: deleting a service entry is itself privileged, and by the time this
    /// method learned of the failure that process would have exited and its privilege with
    /// it. What is left here is to say so.
    /// </para>
    /// <para>
    /// Never fatal to the operation that called it. The files are installed and working; what
    /// the user does not have is a service they can control, and reporting that as a failed
    /// installation would be false and would invite them to install it again.
    /// </para>
    /// </remarks>
    public async Task<IReadOnlyList<Problem>> EnsureAsync(
        InstallationRecord record,
        IReadOnlyDictionary<string, string> values,
        bool replace = false)
    {
        var service = _declared.Service(record, values);

        if (service is null)
        {
            return [];
        }

        var name = ServiceName.Derive(record.PackageId, record.Version);
        var entry = _registry.Query(name);

        if (entry.IsRegistered && !replace)
        {
            return [];
        }

        // A query that could not be answered is not an absence. Attempting a registration on
        // top of one would meet the Service Control Manager's own refusal and report it as a
        // collision, which sends the user looking for an entry that may not be there.
        if (entry.State == ServiceRunState.Unknown)
        {
            return [Problem.Warning(ProblemCodes.ServiceStateUnreadable, name.Value)];
        }

        var registered = await _registry.RegisterAsync(
            new ServiceRegistration
            {
                Name = name,
                DisplayName = service.DisplayName,
                StartType = service.StartType,
                Account = service.Account,
                Executable = service.Executable,
                Arguments = service.Arguments,

                // CR-42. Carried through to the helper, which writes it into the image path.
                Environment = service.Environment,

                // The installed root. A Windows service inherits the system directory, so a
                // tool resolving a relative path out of its own configuration would resolve
                // it there — which is a failure that looks like a corrupt installation.
                WorkingDirectory = service.WorkingDirectory ?? record.InstallRoot,
            },
            CancellationToken.None).ConfigureAwait(false);

        if (registered.IsSuccess)
        {
            _log.LogInformation(
                "Registered service {Service} for {Package} {Version}",
                name.Value,
                record.PackageId.Value,
                record.Version);

            return [];
        }

        _log.LogWarning(
            "Could not register service {Service} for {Package} {Version}",
            name.Value,
            record.PackageId.Value,
            record.Version);

        // Confirmed rather than assumed. The helper undoes a half-finished registration
        // itself, and this checks that it did — because the one outcome CR-3(b) rules out is
        // an entry the user did not get and cannot see, and an unverified rollback is exactly
        // how that entry survives.
        var problems = new List<Problem>(registered.Problems);

        if (!entry.IsRegistered && _registry.Query(name) is { IsRegistered: true })
        {
            problems.Add(Problem.Error(ProblemCodes.ServiceRegistrationRolledBack, name.Value));
        }

        return problems;
    }

    /// <summary>
    /// Takes the service entry off the machine, if this installation has one.
    /// </summary>
    /// <remarks>
    /// <para>
    /// CR-3(a), and the defect it names is one this repository has already shipped once in
    /// another form: a removal deleted its files and left its <c>PATH</c> entry behind. A
    /// service entry left the same way is worse — it points the Service Control Manager at a
    /// directory that no longer exists, and Windows retries it at every boot.
    /// </para>
    /// <para>
    /// <b>Driven by the query, not by the declaration.</b> The name is derived, so this can
    /// ask the machine directly whether there is anything to take away — which means a
    /// removal of a Package that declares no service raises no consent prompt at all, and a
    /// removal of one whose declaration is no longer shipped still deregisters. A version of
    /// this that read the declaration first would fail on exactly the installation that most
    /// needs cleaning up.
    /// </para>
    /// </remarks>
    public async Task<IReadOnlyList<Problem>> RemoveAsync(InstallationRecord record)
    {
        var problems = await StopAsync(record, deregister: true).ConfigureAwait(false);

        if (problems.Count > 0)
        {
            _log.LogWarning(
                "Removed {Package} {Version} and could not deregister {Service}",
                record.PackageId.Value,
                record.Version,
                ServiceName.Derive(record.PackageId, record.Version).Value);
        }

        return problems;
    }

    /// <summary>
    /// Keeps the service from being started, and from being reported as one that ended by itself,
    /// while a repair has its files. Its entry stays, so nothing else would say so.
    /// </summary>
    public IDisposable Hold(InstallationRecord record) =>
        _activity.Hold(ServiceName.Derive(record.PackageId, record.Version));

    /// <summary>
    /// Lets go of the installed root ahead of a repair's file steps: the service is stopped, and
    /// its entry stays.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The entry stays because a repair may fail.</b> It used to go, and came back only when
    /// everything had worked, so one setting that could not be saved left a server that could not be
    /// started at all. What can fail in between is no reason to forget how it is started, and nor is
    /// this program being closed half-way.
    /// </para>
    /// <para>
    /// <b>CR-36, the repair half.</b> A registry whose registration denies the user write to the
    /// root (<see cref="IServiceRegistry.LocksInstallRoot"/>) is the exception. Only a
    /// deregistration loosens that, so there the entry does go first, and
    /// <see cref="EnsureAsync"/> or <see cref="PutBackAsync"/> writes it again.
    /// </para>
    /// <para>
    /// <b>A failure here stops the repair before its first file step</b>, so a root that is still in
    /// use is reported rather than met as a write failure mid-operation. A Package that never
    /// registered a service has nothing to stop (Rule 3: no branch on tool identity).
    /// </para>
    /// </remarks>
    public async Task<IReadOnlyList<Problem>> LoosenForRepairAsync(InstallationRecord record)
    {
        var problems = await StopAsync(record, _registry.LocksInstallRoot).ConfigureAwait(false);

        if (problems.Count > 0)
        {
            _log.LogWarning(
                "Repair of {Package} {Version} could not let go of its root; {Service} is still there",
                record.PackageId.Value,
                record.Version,
                ServiceName.Derive(record.PackageId, record.Version).Value);
        }

        return problems;
    }

    /// <summary>
    /// Leaves the service as it was before a repair that did not succeed: registered with its old
    /// values, and running if it was running.
    /// </summary>
    /// <param name="record">The installation the repair was about.</param>
    /// <param name="before">What the machine held before <see cref="LoosenForRepairAsync"/>.</param>
    /// <param name="values">The settings in force again, now that the restore point has put them back.</param>
    public async Task<IReadOnlyList<Problem>> PutBackAsync(
        InstallationRecord record,
        ServiceRegistryEntry before,
        IReadOnlyDictionary<string, string> values)
    {
        if (!before.IsRegistered)
        {
            return [];
        }

        var problems = new List<Problem>(await EnsureAsync(record, values).ConfigureAwait(false));
        var name = ServiceName.Derive(record.PackageId, record.Version);

        if (IsUp(before) && _registry.Query(name) is { IsRegistered: true } now && !IsUp(now))
        {
            problems.AddRange((await _registry.StartAsync(name, CancellationToken.None).ConfigureAwait(false)).Problems);
        }

        return problems;
    }

    private static bool IsUp(ServiceRegistryEntry entry) =>
        entry.State is not (ServiceRunState.Stopped or ServiceRunState.NotRegistered);

    /// <summary>
    /// Stops the service if it is running and, when asked to, takes its entry off the machine,
    /// handing over the install root so registration's access-tightening is loosened (CR-36).
    /// </summary>
    /// <remarks>
    /// Shared by removal — which deletes the root next — and by a repair, which overwrites
    /// files inside it next. Both need the root unlocked first.
    /// </remarks>
    private async Task<IReadOnlyList<Problem>> StopAsync(InstallationRecord record, bool deregister)
    {
        var name = ServiceName.Derive(record.PackageId, record.Version);
        var entry = _registry.Query(name);

        if (!entry.IsRegistered)
        {
            return [];
        }

        // Stopped before it is deregistered, and this is the one place `17` §4.6's "no step
        // kind stops anything" is answered rather than deferred: a running service holds its
        // own files open, so deleting or overwriting the root while it runs would touch some
        // of it and fail on the rest. Unelevated, because the registration granted control to
        // the account that asked for it.
        if (IsUp(entry))
        {
            var stopped = await _registry.StopAsync(name, CancellationToken.None).ConfigureAwait(false);

            if (!stopped.IsSuccess)
            {
                // Reported and not pushed past. Deregistering a running service leaves the
                // entry marked for deletion and present until it stops, and disturbing its root
                // underneath it is how a database server is killed mid-write — the state
                // Rule 13 exists to prevent.
                return stopped.Problems;
            }
        }

        if (!deregister)
        {
            return [];
        }

        // The install root goes with the name so the elevated helper restores the write access
        // registration removed (CR-36) before the caller's own writes run against the root.
        var deregistered = await _registry
            .DeregisterAsync(name, record.InstallRoot, CancellationToken.None)
            .ConfigureAwait(false);

        return deregistered.IsSuccess
            ? []
            : [.. deregistered.Problems, Problem.Error(ProblemCodes.ServiceDeregistrationFailed, name.Value)];
    }

    /// <summary>Whether this installation already has an entry on the machine.</summary>
    /// <remarks>
    /// Used to describe a removal before the user approves it. Asked of the machine rather
    /// than of the declaration for the reason <see cref="RemoveAsync"/> is: what matters is
    /// what is there, not what the current catalog says should be.
    /// </remarks>
    public bool IsRegistered(InstallationRecord record) => Entry(record).IsRegistered;

    /// <summary>What the machine holds for this installation now.</summary>
    public ServiceRegistryEntry Entry(InstallationRecord record) =>
        _registry.Query(ServiceName.Derive(record.PackageId, record.Version));
}
