using DevServer.Core.Domain;
using DevServer.Core.Results;

namespace DevServer.Core.Abstractions;

/// <summary>
/// Starts and stops the service one supplied Package exposes, named by identity and version.
/// </summary>
/// <remarks>
/// <para>
/// <b>What this is, and why it exists.</b> CR-46 says an Environment's activation starts
/// several services in a derived order and contains a failure to what depends on it. The
/// module that owns that workflow is the Environment Manager, and `14` §6.11 gives it exactly
/// one edge — the Package Manager. It has none to the Service Manager, deliberately and still:
/// CR-3 being answered is not a licence to draw one, and the whole point of that arrangement
/// is that the states which depend on services arrive from outside rather than being observed
/// from within.
/// </para>
/// <para>
/// <b>So this is CR-43's answer applied to CR-46's workflow.</b> The owner's decision on CR-43
/// was the general one — cross the boundary with a capability contract at Category A rather
/// than by widening a module's edge set — and this is the same shape for the same reason, one
/// operation further along. <b>It is a contract the owner did not name, and it is recorded as
/// such in `14` §21</b>: if they would rather the Environment Manager simply gained a Service
/// Manager edge, this file and one line of <c>ModuleEdgeTests</c> are the whole change.
/// </para>
/// <para>
/// <b>It speaks no Service Manager vocabulary, and that is not decoration.</b> A
/// <c>ServiceSubject</c> here would be a type from
/// <c>DevServer.Core.Modules.ServiceManager</c> appearing in an Environment Manager
/// constructor, which the conformance suite reads as the edge this contract exists to avoid.
/// So the arguments are a <see cref="PackageId"/> and a version — which is exactly what
/// <c>SuppliedPackage</c> already carries — and the resolution of those into a startable
/// subject happens on the far side, where both facts are reachable.
/// </para>
/// <para>
/// <b>Every start it makes is recorded as a person's.</b> An Environment holds no Project
/// identifier (CR-24), so it has nothing to attribute a start to except the user who asked for
/// the activation — which is what CR-16 says a start always is. A Project starting its own
/// services does not come through here: it resolves them with
/// <see cref="IProjectServiceResolver"/> and starts them through the Service Manager edge it
/// already has, so that <c>ServiceRequester.ForProject</c> is what CR-4 finds in the record.
/// </para>
/// </remarks>
public interface ISuppliedServiceControl
{
    /// <summary>Starts one supplied Package's service, and waits for the evidence it declares.</summary>
    /// <remarks>
    /// Succeeds when the service is running, and succeeds when the Package declares no service
    /// at all — an Environment supplying a runtime with nothing to run is ordinary, and
    /// reporting it as a failed activation would tell the user something is wrong with a
    /// perfectly correct Environment. Everything else is a failure carrying the reported
    /// conditions, including a Package that is not installed at the version named.
    /// </remarks>
    Task<OperationResult> StartAsync(
        PackageId packageId,
        string version,
        CancellationToken cancellationToken = default);

    /// <summary>Stops one supplied Package's service.</summary>
    /// <remarks>
    /// Bounded, never forced: a service that has not stopped in time is reported and left
    /// alone, because an abruptly killed database server is the partly written state Rule 13
    /// exists to prevent. Stopping something that is not running, or that declares no service,
    /// is a success — deactivation asks for a state, not for an event.
    /// </remarks>
    Task<OperationResult> StopAsync(
        PackageId packageId,
        string version,
        CancellationToken cancellationToken = default);

    /// <summary>Answers whether one supplied Package's service is running right now.</summary>
    /// <remarks>
    /// <para>
    /// <b>Here rather than anywhere else for the same reason the other two are.</b> Reading a
    /// service's state needs the Service Manager and a resolved subject, and neither the
    /// Environment Manager nor a screen listing Environments can reach both. It is the weakest
    /// of the three operations — it changes nothing — so a contract that already grants start
    /// and stop cannot be made more permissive by also answering a question.
    /// </para>
    /// <para>
    /// <b>What it is for.</b> <c>EnvironmentStatusRequest.ServiceStates</c> is specified as
    /// something the caller observes and hands in, precisely so that reporting an Environment's
    /// status needs no edge; this is what a caller observes it with. A Package that declares no
    /// service answers <c>false</c>, which reads as "not running" — correct for a status, since
    /// nothing about that Environment is running on its account.
    /// </para>
    /// </remarks>
    Task<OperationResult<bool>> IsRunningAsync(
        PackageId packageId,
        string version,
        CancellationToken cancellationToken = default);
}
