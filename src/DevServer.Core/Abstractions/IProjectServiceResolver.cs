using DevServer.Core.Domain;
using DevServer.Core.Modules.ServiceManager;
using DevServer.Core.Results;

namespace DevServer.Core.Abstractions;

/// <summary>
/// Resolves a Project into the services it runs on, in the order they start.
/// </summary>
/// <remarks>
/// <para>
/// <b>CR-43's answer, built.</b> Starting a Project means starting the services its assigned
/// Environment supplies, and a <see cref="ServiceSubject"/> needs two facts the Project
/// Manager cannot reach: the <see cref="InstallationRecord"/> the Version Manager holds, and
/// the resolved configuration values a declared command line substitutes. `14` §6.11 permits
/// that module three edges — Package, Service and Environment Manager — and neither of those
/// two is among them. The owner chose a capability contract at Category A over widening the
/// edge set, so this belongs to no module and the permitted-edge table is unchanged.
/// </para>
/// <para>
/// <b>Why that is not an edge wearing a different hat.</b> A module edge licenses one module
/// to ask another arbitrary questions for the life of the application; this states one
/// question and answers only it. The Project Manager does not learn that a Version Manager
/// exists and cannot ask it anything else — the same trade
/// <see cref="IDeclaredServiceSource"/> made to keep declaration-reading inside L2 without
/// giving every caller an edge into the Package Definition layer.
/// </para>
/// <para>
/// <b>The order is part of the answer.</b> The list comes back in start order (CR-46(a)):
/// topological over the declared dependencies, ties settled by the Environment's own
/// <c>Supplies</c> order. A caller that had to sort it would be a second definition of the
/// order, and the first thing to disagree with it would be the Environment Manager's own
/// activation.
/// </para>
/// <para>
/// <b>It starts nothing.</b> Resolution and control are kept apart deliberately: this answers
/// what the Project's services <em>are</em>, and the Project Manager acts on that through the
/// Service Manager edge §6.11 already grants it — which is what records
/// <see cref="ServiceRequester.ForProject"/> against every start, the fact CR-4 needs to stop
/// only what this application started.
/// </para>
/// </remarks>
public interface IProjectServiceResolver
{
    /// <summary>
    /// The services one Project runs on, in start order, or a reported reason there are none.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>An unassigned Project is a failure, not an empty list.</b> `04` requires a Project
    /// to reference the Environment it runs in; a Project that has not been assigned one
    /// cannot be started, and answering with no services would report that as a start of
    /// nothing that succeeded.
    /// </para>
    /// <para>
    /// <b>A supplied Package that is not installed is also a failure.</b> Resolving the rest
    /// and starting those would half-start the Project and report success — and the caller
    /// has <c>VerifyRequirementsAsync</c> for the question "what is missing", answered before
    /// anything is started rather than discovered during.
    /// </para>
    /// <para>
    /// A Package that declares no service still resolves to a subject. The Service Manager
    /// reports <c>IsDeclared</c> false for it and starts nothing, which is an answer a caller
    /// can render; dropping it here would make "this Package has nothing to run" look
    /// identical to "this Package was left out".
    /// </para>
    /// </remarks>
    Task<OperationResult<IReadOnlyList<ServiceSubject>>> ResolveAsync(
        ProjectId projectId,
        CancellationToken cancellationToken = default);
}
