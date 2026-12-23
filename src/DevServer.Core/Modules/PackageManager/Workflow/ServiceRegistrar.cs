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
/// </remarks>
internal sealed class ServiceRegistrar
{
    private readonly IDeclaredServiceSource _declared;
    private readonly IServiceRegistry _registry;
    private readonly ILogger _log;

    public ServiceRegistrar(IDeclaredServiceSource declared, IServiceRegistry registry, ILogger log)
    {
        _declared = declared;
        _registry = registry;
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
        CancellationToken cancellationToken)
    {
        var service = _declared.Service(record, values);

        if (service is null)
        {
            return [];
        }

        var name = ServiceName.Derive(record.PackageId, record.Version);
        var entry = _registry.Query(name);

        if (entry.IsRegistered)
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
            cancellationToken).ConfigureAwait(false);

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

        if (_registry.Query(name) is { IsRegistered: true })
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
    public async Task<IReadOnlyList<Problem>> RemoveAsync(
        InstallationRecord record,
        CancellationToken cancellationToken)
    {
        var problems = await StopAndDeregisterAsync(record, cancellationToken).ConfigureAwait(false);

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
    /// Loosens the installed root ahead of a repair's file steps, the way a removal loosens it
    /// ahead of its deletion.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>CR-36, the repair half.</b> Registration denies the interactive user write to the
    /// root so a <c>LocalSystem</c> service's image cannot be swapped. A repair then re-runs
    /// <c>extractArchive</c> and <c>renderTemplate</c> as <em>unelevated</em> writes into that
    /// same root — and an ACL cannot tell a legitimate repair-write from the swap it guards
    /// against, because they are the same write. So the root is loosened first, through the
    /// elevated helper, exactly as a removal loosens it: the service is deregistered, which is
    /// what carries the root to the helper's loosen, and <see cref="EnsureAsync"/> re-registers
    /// it as the repair's terminal step, which re-tightens. Mirroring removal, the
    /// deregistration is elevated and precedes the unelevated writes.
    /// </para>
    /// <para>
    /// <b>Query-driven, so only a repair of an installation that actually has a registered
    /// service raises a prompt.</b> A repair of a Package that never registered one finds no
    /// entry, loosens nothing and asks the user for nothing — the same restraint
    /// <see cref="RemoveAsync"/> keeps, and for the same reason (Rule 3: no branch on tool
    /// identity, arriving as an <c>if</c> in a workflow).
    /// </para>
    /// <para>
    /// <b>A failure here stops the repair before its first file step</b>, so a root that could
    /// not be loosened is reported rather than met as a write failure mid-operation. If a
    /// repair instead fails <em>after</em> this loosens — in a later step — the root is left
    /// loose and the service deregistered: that is the pre-CR-36 state, not a new regression;
    /// the restore point puts the files back (CR-23), and the next successful registration
    /// re-tightens. Nothing here re-tightens on that path, by decision.
    /// </para>
    /// </remarks>
    public async Task<IReadOnlyList<Problem>> LoosenForRepairAsync(
        InstallationRecord record,
        CancellationToken cancellationToken)
    {
        var problems = await StopAndDeregisterAsync(record, cancellationToken).ConfigureAwait(false);

        if (problems.Count > 0)
        {
            _log.LogWarning(
                "Repair of {Package} {Version} could not loosen its root; {Service} did not deregister",
                record.PackageId.Value,
                record.Version,
                ServiceName.Derive(record.PackageId, record.Version).Value);
        }

        return problems;
    }

    /// <summary>
    /// Stops the service if it is running and takes its entry off the machine, handing the
    /// elevated helper the install root so registration's access-tightening is loosened
    /// (CR-36).
    /// </summary>
    /// <remarks>
    /// Shared by removal — which deletes the root next — and by a repair, which overwrites
    /// files inside it next. Both need the root writable and unlocked first, and both reach it
    /// the same way: deregistration is the only verb that loosens, so a caller that must write
    /// into a tightened root deregisters through it and re-registers afterwards if it still
    /// wants the service. One implementation, so the two cannot drift on the ordering CR-36
    /// depends on.
    /// </remarks>
    private async Task<IReadOnlyList<Problem>> StopAndDeregisterAsync(
        InstallationRecord record,
        CancellationToken cancellationToken)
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
        if (entry.State is not (ServiceRunState.Stopped or ServiceRunState.NotRegistered))
        {
            var stopped = await _registry.StopAsync(name, cancellationToken).ConfigureAwait(false);

            if (!stopped.IsSuccess)
            {
                // Reported and not pushed past. Deregistering a running service leaves the
                // entry marked for deletion and present until it stops, and disturbing its root
                // underneath it is how a database server is killed mid-write — the state
                // Rule 13 exists to prevent.
                return stopped.Problems;
            }
        }

        // The install root goes with the name so the elevated helper restores the write access
        // registration removed (CR-36) before the caller's own writes run against the root.
        var deregistered = await _registry
            .DeregisterAsync(name, record.InstallRoot, cancellationToken)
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
    public bool IsRegistered(InstallationRecord record) =>
        _registry.Query(ServiceName.Derive(record.PackageId, record.Version)).IsRegistered;
}
