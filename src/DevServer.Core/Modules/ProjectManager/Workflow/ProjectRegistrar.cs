using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Results;
using Microsoft.Extensions.Logging;

namespace DevServer.Core.Modules.ProjectManager.Workflow;

/// <summary>
/// Turns a registration request into a stored Project, or into a reported refusal.
/// </summary>
/// <remarks>
/// <para>
/// One workflow for both <see cref="IProjectOperations.RegisterAsync"/> and
/// <see cref="IProjectOperations.ImportAsync"/>, because `04` gives the two operations the
/// same inputs and defines no behavioural difference between them. Two copies of this would
/// be two places for the "never modify the project files" guarantee to hold, and one of them
/// would eventually stop holding it.
/// </para>
/// <para>
/// <b>It cannot write to the user's directory.</b> The only contract it holds over that path
/// is <see cref="IProjectInspector"/>, which has one member and that member reads. This is
/// `04`'s "importing a Project shall not modify the project files" expressed as a dependency
/// list rather than as a promise — the guarantee survives a refactor because there is
/// nothing here to refactor it into.
/// </para>
/// <para>
/// Everything is validated before anything is written (`14` §17.4 rule 2), cheapest refusal
/// first and the one that touches the disk last. A request that is wrong in three ways then
/// reports the thing the user would fix first, rather than whichever check happened to be
/// slowest.
/// </para>
/// </remarks>
internal sealed class ProjectRegistrar
{
    /// <summary>Names this module in a <see cref="Problem"/>, per `07`.</summary>
    private const string Component = "ProjectManager";

    private readonly IProjectStore _store;
    private readonly IProjectInspector _inspector;
    private readonly IClock _clock;
    private readonly ILogger _log;

    public ProjectRegistrar(
        IProjectStore store,
        IProjectInspector inspector,
        IClock clock,
        ILogger log)
    {
        _store = store;
        _inspector = inspector;
        _clock = clock;
        _log = log;
    }

    /// <summary>Records one Project, having checked that it can be one.</summary>
    /// <remarks>
    /// The <paramref name="origin"/> is the only thing that differs between registering and
    /// importing, and it is recorded rather than acted upon: nothing downstream branches on
    /// it, because `04` gives nothing to branch on.
    /// </remarks>
    public async Task<OperationResult<Project>> RegisterAsync(
        ProjectRegistrationRequest request,
        ProjectOrigin origin,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
        {
            return Refused(ProblemCodes.ProjectNameMissing, detail: null);
        }

        if (string.IsNullOrWhiteSpace(request.Location))
        {
            // Distinct from "the location is not there": nothing was entered at all, and a
            // message about a missing folder would send the user to look for one.
            return Refused(ProblemCodes.ProjectLocationMissing, detail: null);
        }

        if (string.IsNullOrEmpty(request.Type.Value))
        {
            // A default-constructed ProjectType, which carries no text. `04` requires every
            // Project to contain a Project Type, and this is the only thing about a type the
            // Core is able to check — whether the value names a type the application
            // supports cannot be asked here, because the Core holds no tool's name (Rule 3)
            // and no document defines the catalog.
            return Refused(ProblemCodes.ProjectTypeUnsupported, detail: null);
        }

        var located = await ResolveAsync(request.Location, cancellationToken).ConfigureAwait(false);

        if (located.Problem is { } problem)
        {
            return OperationResult<Project>.Failure(problem);
        }

        var project = new Project
        {
            Id = ProjectId.New(),
            Name = request.Name,

            // The resolved absolute path, not the text the caller passed. A relative path
            // stored here would resolve against the process's current directory the next
            // time anybody used it, which is a different directory once the application is
            // launched from a shortcut.
            Location = located.FullPath!,
            Type = request.Type,
            Origin = origin,

            // From the injected clock (Rule 12). Read from a static, two Projects registered
            // inside one test would carry times that differ by whatever the machine was
            // doing between the two calls.
            RegisteredAt = _clock.UtcNow,
        };

        var stored = await _store.AddAsync(project, cancellationToken).ConfigureAwait(false);

        if (!stored.IsSuccess)
        {
            _log.LogWarning("Registering project {Project} could not be recorded", project.Id.Value);

            // Reporting success here would hand back an identifier that resolves to nothing
            // the next time anybody asks for it — and the user would have a Project they can
            // see on one screen and not on the next.
            return OperationResult<Project>.Failure(Carried(stored.Problems));
        }

        _log.LogInformation("Project {Project} recorded from {Origin}", project.Id.Value, origin);

        return OperationResult<Project>.Success(project);
    }

    /// <summary>
    /// Resolves a location and decides whether a Project may sit there.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Shared with identification, which asks the same question of the same path and has to
    /// give the same answer: a folder registration refuses is one identification cannot
    /// examine either, and two copies of this check would disagree the first time one of
    /// them was corrected.
    /// </para>
    /// <para>
    /// Three refusals rather than one, because the user's next action differs for each: a
    /// path that could not be resolved at all was mistyped, one that is not there was moved
    /// or deleted, and one that is a file means they picked the application's entry point
    /// instead of the folder holding it.
    /// </para>
    /// </remarks>
    public async Task<(string? FullPath, Problem? Problem)> ResolveAsync(
        string location,
        CancellationToken cancellationToken)
    {
        var inspected = await _inspector.InspectAsync(location, cancellationToken).ConfigureAwait(false);

        if (inspected is not { IsSuccess: true, Value: { } found })
        {
            return (null, inspected.Problems.Count > 0
                ? inspected.Problems[0]
                : Problem.Error(ProblemCodes.ProjectLocationUnreadable, Component, location));
        }

        if (!found.Exists)
        {
            // The resolved path travels in the detail rather than the text the caller
            // passed. The two differ exactly when the difference matters — a relative path,
            // or one with a segment that resolved away.
            return (null, Problem.Error(ProblemCodes.ProjectLocationNotFound, Component, found.FullPath));
        }

        if (!found.IsDirectory)
        {
            return (null, Problem.Error(ProblemCodes.ProjectLocationNotADirectory, Component, found.FullPath));
        }

        return (found.FullPath, null);
    }

    /// <summary>A refusal that never reached the store.</summary>
    private static OperationResult<Project> Refused(string code, string? detail) =>
        OperationResult<Project>.Failure(Problem.Error(code, component: Component, detail: detail));

    /// <summary>What the store reported, or a stand-in when it reported nothing.</summary>
    /// <remarks>
    /// A refusal carrying no problem would reach the caller as a failure with nothing in it
    /// to show the user or write to the log — the one outcome a reported condition exists to
    /// prevent.
    /// </remarks>
    private static Problem[] Carried(IReadOnlyList<Problem> reported) =>
        reported.Count > 0
            ? [.. reported]
            : [Problem.Error(ProblemCodes.ProjectUnavailable, component: Component)];
}
