using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Results;
using Microsoft.Extensions.Logging;

namespace DevServer.Core.Modules.ProjectManager.Workflow;

/// <summary>
/// Removes a Project from the application, and its files only when asked and approved.
/// </summary>
/// <remarks>
/// <para>
/// `04`: "Removing a Project from the application shall not delete the project files unless
/// explicitly requested by the user." Slice 3.10 adds approval before any deletion. Both are
/// enforced here, in that order, and the ordinary path — the one a caller reaches by not
/// asking for anything unusual — never touches a file the user owns.
/// </para>
/// <para>
/// <b>The registration goes first, then the files.</b> Not the other way round, and the
/// order is the recovery design. If the row cannot be removed, nothing is deleted and the
/// user still has both their Project and their files — a state they can retry from. If the
/// files cannot be deleted after the row has gone, they have a folder on disk and a report
/// naming it, which they can remove themselves. Deleting first would make the bad case a
/// Project entry pointing at a directory that no longer exists, and the only way out of that
/// is a removal that is now impossible to describe.
/// </para>
/// <para>
/// Approval is asked once, before anything is removed, and it names the directory. `07`
/// requires the effects to be enumerated rather than summarized, so the user reads the path
/// they are about to lose instead of the word "delete" — this is the one operation in this
/// module that can destroy something the application did not create.
/// </para>
/// <para>
/// Every outcome names what completed and what did not (Rule 13). Three things can happen
/// independently — the registration, the application's own configuration file, and the
/// user's directory — and a report that collapsed them would leave a user whose Project has
/// gone from the list, and whose folder has not, unable to tell which half happened.
/// </para>
/// </remarks>
internal sealed class ProjectRemover
{
    /// <summary>Names this module in a <see cref="Problem"/>, per `07`.</summary>
    private const string Component = "ProjectManager";

    /// <summary>The stable code the approval carries for this operation.</summary>
    /// <remarks>
    /// A code, never a sentence: the presentation layer decides the wording (`14` §17.3
    /// rule 5), and a workflow that composed the message would decide it in a language.
    /// </remarks>
    private const string ApprovalOperationCode = "project.remove";

    /// <summary>The step names the report uses. Stable codes, not sentences.</summary>
    private const string RegistrationStep = "registration";

    private const string ConfigurationStep = "configuration";

    private const string ProjectFilesStep = "project_files";

    private readonly IProjectStore _store;
    private readonly IProjectConfigurationStore _configuration;
    private readonly IProjectFileRemover _files;
    private readonly IApprovalService _approval;
    private readonly ILogger _log;

    public ProjectRemover(
        IProjectStore store,
        IProjectConfigurationStore configuration,
        IProjectFileRemover files,
        IApprovalService approval,
        ILogger log)
    {
        _store = store;
        _configuration = configuration;
        _files = files;
        _approval = approval;
        _log = log;
    }

    /// <summary>Removes one Project.</summary>
    public async Task<ProjectRemovalReport> RemoveAsync(
        RemoveProjectRequest request,
        CancellationToken cancellationToken)
    {
        var found = await _store.GetAsync(request.ProjectId, cancellationToken).ConfigureAwait(false);

        if (found is not { IsSuccess: true, Value: { } project })
        {
            // Nothing is removed and nothing is deleted. A removal of something that is not
            // registered is not the idempotent case the store handles — the store can say
            // "that row is already gone"; this cannot, because without the row it does not
            // know which directory the request was about, and guessing is the one thing a
            // deletion may never do.
            return new ProjectRemovalReport
            {
                ProjectId = request.ProjectId,
                Result = OperationResult.Failure(Carried(found.Problems)),
                Location = string.Empty,
                ProjectFilesDeleted = false,
            };
        }

        // Asked before anything is removed, so a declined approval costs the user nothing
        // and a granted one is granted against a Project that still exists.
        var approved = request.DeleteProjectFiles
            && await ApprovedAsync(project, cancellationToken).ConfigureAwait(false);

        var removed = await _store.RemoveAsync(project.Id, cancellationToken).ConfigureAwait(false);

        if (!removed.IsSuccess)
        {
            // Nothing has been deleted at this point, and nothing will be. The user's files
            // are exactly where they were, which is what makes this failure retryable.
            return new ProjectRemovalReport
            {
                ProjectId = project.Id,
                Result = OperationResult.Failure(Carried(removed.Problems)),
                Location = project.Location,
                ProjectFilesDeleted = false,
            };
        }

        var problems = new List<Problem>();
        var completed = new List<string> { RegistrationStep };
        var incomplete = new List<string>();

        await RemoveConfigurationAsync(project, problems, completed, incomplete, cancellationToken)
            .ConfigureAwait(false);

        var filesDeleted = await RemoveFilesAsync(
                project,
                request.DeleteProjectFiles,
                approved,
                problems,
                completed,
                incomplete,
                cancellationToken)
            .ConfigureAwait(false);

        return new ProjectRemovalReport
        {
            ProjectId = project.Id,

            // Partial the moment anything did not complete, and only then. A removal that
            // did everything asked of it reports success even though the user's files are
            // still there — because in that case nobody asked for them to go, and `04`
            // calls that the correct outcome rather than an unfinished one.
            Result = incomplete.Count == 0 && problems.Count == 0
                ? OperationResult.Success()
                : OperationResult.Partial(completed, incomplete, [.. problems]),
            Location = project.Location,
            ProjectFilesDeleted = filesDeleted,
        };
    }

    /// <summary>Deletes the application's own configuration file for this Project.</summary>
    /// <remarks>
    /// Ours, not the user's: it lives in the application's configuration directory and was
    /// never part of the project's source tree, so deleting it is not the deletion `04`
    /// protects against. A failure here is reported and never fatal — the Project is already
    /// gone from the application, and failing the whole removal over a leftover file of ours
    /// would leave the user unable to finish an operation that has, in every way they can
    /// see, finished.
    /// </remarks>
    private async Task RemoveConfigurationAsync(
        Project project,
        List<Problem> problems,
        List<string> completed,
        List<string> incomplete,
        CancellationToken cancellationToken)
    {
        var result = await _configuration.RemoveAsync(project.Id, cancellationToken).ConfigureAwait(false);

        if (result.IsSuccess)
        {
            completed.Add(ConfigurationStep);
            return;
        }

        _log.LogWarning(
            "Project {Project} was removed and its configuration file could not be",
            project.Id.Value);

        incomplete.Add(ConfigurationStep);
        problems.AddRange(result.Problems);
    }

    /// <summary>Deletes the project's own files, if that was asked for and approved.</summary>
    /// <returns>True only when the files were requested, approved and actually deleted.</returns>
    private async Task<bool> RemoveFilesAsync(
        Project project,
        bool requested,
        bool approved,
        List<Problem> problems,
        List<string> completed,
        List<string> incomplete,
        CancellationToken cancellationToken)
    {
        if (!requested)
        {
            // `04`'s ordinary removal, and the guarantee that matters: the registration is
            // gone and not one byte the user wrote has been touched. Nothing is added to
            // either list, because a deletion nobody asked for is not an incomplete step.
            return false;
        }

        if (!approved)
        {
            problems.Add(Problem.Warning(
                ProblemCodes.ProjectFilesDeletionNotApproved,
                Component,
                project.Location));

            // Incomplete rather than failed: what the user asked for did not all happen, and
            // the half that did is the half they are looking at. Declining is the approval
            // contract working (`14` §17.2 class 1), not an error.
            incomplete.Add(ProjectFilesStep);
            return false;
        }

        var deleted = await _files.DeleteAsync(project.Location, cancellationToken).ConfigureAwait(false);

        problems.AddRange(deleted.Problems);

        if (!deleted.IsComplete)
        {
            _log.LogWarning(
                "Project {Project} was removed and part of {Location} remains",
                project.Id.Value,
                project.Location);

            incomplete.Add(ProjectFilesStep);
            return false;
        }

        completed.Add(ProjectFilesStep);
        return true;
    }

    /// <summary>Asks the user, naming the directory that would go.</summary>
    /// <remarks>
    /// One effect, of kind <see cref="ApprovalEffectKind.Delete"/>, carrying the resolved
    /// path. `07` requires effects to be enumerated rather than summarized precisely so that
    /// the user can check the operation against what it says it will do — and here there is
    /// exactly one thing to check, which is which directory.
    /// </remarks>
    private async Task<bool> ApprovedAsync(Project project, CancellationToken cancellationToken)
    {
        var decision = await _approval
            .RequestAsync(
                new ApprovalRequest
                {
                    OperationCode = ApprovalOperationCode,
                    Component = Component,
                    Effects =
                    [
                        new ApprovalEffect
                        {
                            Kind = ApprovalEffectKind.Delete,
                            Target = project.Location,
                        },
                    ],
                },
                cancellationToken)
            .ConfigureAwait(false);

        return decision == ApprovalDecision.Approved;
    }

    /// <summary>What the store reported, or a stand-in when it reported nothing.</summary>
    private static Problem[] Carried(IReadOnlyList<Problem> reported) =>
        reported.Count > 0
            ? [.. reported]
            : [Problem.Error(ProblemCodes.ProjectUnavailable, component: Component)];
}
