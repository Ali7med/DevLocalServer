using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.EnvironmentManager;
using DevServer.Core.Results;

namespace DevServer.Core.Modules.ProjectManager.Workflow;

/// <summary>
/// Answers CR-24: assigns a Project to an Environment, after confirming it fits.
/// </summary>
/// <remarks>
/// <para>
/// The gap `14` §6.10 named rather than filled, closed. <see cref="IEnvironmentOperations.CanAssignAsync"/>
/// already answers whether an Environment would work for a Project's requirements — CR-15's
/// question, asked here rather than re-derived — and this is the part that never followed
/// it: keeping the answer.
/// </para>
/// <para>
/// <b>It asks and it writes, and it writes only what it asked about.</b> Unlike
/// <see cref="ProjectRequirementVerifier"/>, which only ever verifies, this workflow is
/// allowed to persist — the operation is an assignment, not a question, and `04` gives a
/// Project no other way to record one. What it does not do is decide compatibility itself:
/// every rule for "does this Environment fit" stays the Environment Manager's, asked through
/// the one edge §6.11 permits for it, and reused rather than restated (CR-15).
/// </para>
/// <para>
/// <b>Refused before anything is written, never after.</b> The Environment is checked, and
/// only a compatible one reaches <see cref="IProjectStore.SetAssignedEnvironmentAsync"/> —
/// there is no path here that records an assignment and then discovers it does not fit, the
/// half-configured state Rule 13 exists to prevent.
/// </para>
/// </remarks>
internal static class ProjectEnvironmentAssigner
{
    /// <summary>Names this module in a <see cref="Problem"/>, per `07`.</summary>
    private const string Component = "ProjectManager";

    public static async Task<OperationResult> AssignAsync(
        ProjectId projectId,
        EnvironmentId environmentId,
        IProjectStore store,
        IEnvironmentOperations environments,
        CancellationToken cancellationToken)
    {
        var requirements = await store
            .GetRequirementsAsync(projectId, cancellationToken)
            .ConfigureAwait(false);

        if (!requirements.IsSuccess)
        {
            // Carries `ProjectNotFound` when the Project itself does not exist, and the
            // store's own read-failure code otherwise — surfaced rather than replaced, so a
            // caller sees the same reason `VerifyRequirementsAsync` would give for the same
            // Project.
            return OperationResult.Failure([.. requirements.Problems]);
        }

        var report = await environments
            .CanAssignAsync(environmentId, requirements.Value ?? [], cancellationToken)
            .ConfigureAwait(false);

        if (!report.IsCompatible)
        {
            return OperationResult.Failure(
            [
                .. report.Problems,
                Problem.Error(
                    ProblemCodes.ProjectEnvironmentIncompatible,
                    component: Component,
                    detail: environmentId.Value),
            ]);
        }

        return await store
            .SetAssignedEnvironmentAsync(projectId, environmentId, cancellationToken)
            .ConfigureAwait(false);
    }
}
