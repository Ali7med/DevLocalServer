using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Results;
using Microsoft.Extensions.Logging;

namespace DevServer.Core.Modules.ProjectManager.Workflow;

/// <summary>
/// Removes a Project from the application, and its files only when the user chooses that.
/// </summary>
/// <remarks>
/// <para>
/// `04`: "Removing a Project from the application shall not delete the project files unless
/// explicitly requested by the user." The user is asked once, before anything is changed, and
/// answers for the files in the same question. The directory is named, because `07` requires
/// effects to be enumerated: this is the one operation in this module that can take away
/// something the application did not create.
/// </para>
/// <para>
/// <b>What runs ends first, then the files go, then the registration.</b> The order is the
/// recovery design. A folder Windows will not move leaves the Project registered and its
/// settings in place, so the user closes what uses it and presses Remove again. A registration
/// that cannot be removed after the folder went is retried the same way, because a folder that
/// is already gone counts as removed.
/// </para>
/// <para>
/// Every outcome names what completed and what did not (Rule 13).
/// </para>
/// </remarks>
internal sealed class ProjectRemover
{
    /// <summary>Names this component in a <see cref="Problem"/>, per `07`.</summary>
    private const string Component = "ProjectManager";

    /// <summary>The stable code the approval carries for this operation.</summary>
    /// <remarks>
    /// A code, never a sentence: the presentation layer decides the wording (`14` §17.3
    /// rule 5), and a workflow that composed the message would decide it in a language.
    /// </remarks>
    private const string ApprovalOperationCode = "ProjectRemove";

    /// <summary>The step names the report uses. Stable codes, not sentences.</summary>
    private const string StopStep = "stop";

    private const string RegistrationStep = "registration";

    private const string ConfigurationStep = "configuration";

    private const string ProjectFilesStep = "project_files";

    private const string BelongingStep = "belonging";

    private readonly IProjectStore _store;
    private readonly IProjectConfigurationStore _configuration;
    private readonly IProjectFileRemover _files;
    private readonly IProjectProcesses _processes;
    private readonly IApprovalService _approval;
    private readonly Func<ProjectId, CancellationToken, Task<OperationResult>> _stop;
    private readonly Func<ProjectId, bool> _isMaking;
    private readonly ILogger _log;

    public ProjectRemover(
        IProjectStore store,
        IProjectConfigurationStore configuration,
        IProjectFileRemover files,
        IProjectProcesses processes,
        IApprovalService approval,
        Func<ProjectId, CancellationToken, Task<OperationResult>> stop,
        Func<ProjectId, bool> isMaking,
        ILogger log)
    {
        _store = store;
        _configuration = configuration;
        _files = files;
        _processes = processes;
        _approval = approval;
        _stop = stop;
        _isMaking = isMaking;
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
            // Nothing is removed. A removal of something that is not registered is not the
            // idempotent case the store handles: without the row this does not know which
            // directory the request was about, and guessing is the one thing it may never do.
            return new ProjectRemovalReport
            {
                ProjectId = request.ProjectId,
                Result = OperationResult.Failure(Carried(found.Problems)),
                Location = string.Empty,
                ProjectFilesDeleted = false,
            };
        }

        var (decision, takesBelonging) = request.AsksUser
            ? await AskAsync(project, request.Belonging, cancellationToken).ConfigureAwait(false)
            : new ApprovalAnswer(ApprovalDecision.Approved, TakesKept: false);

        if (decision is not (ApprovalDecision.Approved or ApprovalDecision.ApprovedWithOptional))
        {
            return Report(project, OperationResult.Cancelled());
        }

        // Asked after the user was, who may take minutes. Its programs would go on in a folder that is taken away. What
        // makes a Project removes it itself when it fails, and asks nobody.
        if (request.AsksUser && _isMaking(project.Id))
        {
            return Report(project, OperationResult.Failure(Problem.Error(ProblemCodes.ProjectBeingMade, project.Name)));
        }

        if (request.EndFirst is { } endFirst)
        {
            await endFirst(cancellationToken).ConfigureAwait(false);
        }

        var stopped = await _stop(project.Id, cancellationToken).ConfigureAwait(false);

        if (stopped.IsCancelled)
        {
            return Report(project, OperationResult.Cancelled());
        }

        var problems = new List<Problem>();
        var completed = new List<string>();
        var incomplete = new List<string>();

        // Something that will not stop is said, and does not hold the Project here: it could never be
        // removed once a Package it ran on is gone.
        if (!stopped.IsSuccess)
        {
            _log.LogWarning("Project {Project} is removed and could not be stopped", project.Id.Value);
            incomplete.Add(StopStep);
            problems.AddRange(stopped.Problems);
        }

        // While its folder and what it runs are still known, and before the folder goes: a command that
        // works in it holds it.
        await _processes.ForgetAsync(project.Id, cancellationToken).ConfigureAwait(false);

        var filesGone = false;

        if (decision == ApprovalDecision.ApprovedWithOptional)
        {
            var recycled = await _files.RecycleAsync(project.Location, cancellationToken).ConfigureAwait(false);

            if (!recycled.IsComplete)
            {
                _log.LogWarning("Project {Project} was kept because {Location} is still there", project.Id.Value, project.Location);

                return Report(project, OperationResult.Failure([.. recycled.Problems, .. problems]));
            }

            completed.Add(ProjectFilesStep);
            filesGone = true;

            // Not the caller's token any more: a Project without its files must not stay behind.
            cancellationToken = CancellationToken.None;
        }

        var removed = await _store.RemoveAsync(project.Id, cancellationToken).ConfigureAwait(false);

        if (!removed.IsSuccess)
        {
            return Report(project, OperationResult.Failure([.. Carried(removed.Problems), .. problems]), filesGone);
        }

        completed.Add(RegistrationStep);

        await RemoveConfigurationAsync(project, problems, completed, incomplete, cancellationToken)
            .ConfigureAwait(false);

        var belongingGone = false;

        // Last, so that whatever failed before this left it where it was.
        if (takesBelonging && request.Belonging is { DeleteAsync: { } delete } belonging)
        {
            var deleted = await delete(CancellationToken.None).ConfigureAwait(false);
            belongingGone = deleted.IsSuccess;

            if (belongingGone)
            {
                completed.Add(BelongingStep);
            }
            else
            {
                _log.LogWarning("Project {Project} was removed and {Belonging} is still there", project.Id.Value, belonging.Kept.Target);
                incomplete.Add(BelongingStep);

                // First: what the user asked for and did not get is what they have to hear.
                problems.InsertRange(0, [Problem.Error(ProblemCodes.ProjectDatabaseKept, belonging.Kept.Target), .. deleted.Problems]);
            }
        }

        // Partial the moment anything did not complete, and only then. Files that are still there
        // because nobody asked for them to go are not an unfinished step.
        return Report(
            project,
            incomplete.Count == 0 && problems.Count == 0
                ? OperationResult.Success()
                : OperationResult.Partial(completed, incomplete, [.. problems]),
            filesGone,
            belongingGone);
    }

    private static ProjectRemovalReport Report(
        Project project, OperationResult result, bool filesGone = false, bool belongingGone = false) => new()
    {
        ProjectId = project.Id,
        Result = result,
        Location = project.Location,
        ProjectFilesDeleted = filesGone,
        BelongingDeleted = belongingGone,
    };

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

    /// <summary>Asks the user, naming the Project, the directory that can go with it and what is kept.</summary>
    private Task<ApprovalAnswer> AskAsync(Project project, ProjectBelonging? belonging, CancellationToken cancellationToken) =>
        _approval.AskAsync(
            new ApprovalRequest
            {
                OperationCode = ApprovalOperationCode,
                Component = project.Name,
                Effects = [],
                Optional = [new ApprovalEffect { Kind = ApprovalEffectKind.Recycle, Target = project.Location }],
                Kept = belonging?.Kept,
                OffersKept = belonging?.DeleteAsync is not null,
            },
            cancellationToken);

    /// <summary>What the store reported, or a stand-in when it reported nothing.</summary>
    private static Problem[] Carried(IReadOnlyList<Problem> reported) =>
        reported.Count > 0
            ? [.. reported]
            : [Problem.Error(ProblemCodes.ProjectUnavailable, component: Component)];
}
