using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.PackageManager;
using DevServer.Core.Modules.ProjectManager;
using DevServer.Core.Results;

namespace DevServer.Tests.Support;

/// <summary>The Project Manager as a screen sees it: register, import, assign, verify, remove.</summary>
/// <remarks>
/// What each operation actually enforces — no write into the source tree, one requirement
/// per Package, a refused assignment leaves nothing stored — is <c>ProjectTests</c>'s job
/// against the real module. This double only has to answer the way that module would, so a
/// presentation-layer test can assert what the screen does with the answer.
/// </remarks>
internal sealed class FakeProjectOperations : IProjectOperations
{
    private readonly List<Project> _projects = [];
    private readonly Dictionary<ProjectId, IReadOnlyList<PackageRequirement>> _requirements = [];
    private readonly Dictionary<ProjectId, EnvironmentId?> _assignedEnvironments = [];
    private readonly Dictionary<ProjectId, IReadOnlyDictionary<string, string>> _configurations = [];
    private readonly HashSet<ProjectId> _running = [];

    public IReadOnlyList<Project> Registered => _projects;

    /// <summary>The folders with a known kind, each with its identifier and name.</summary>
    public Dictionary<string, (string Id, string Name)> Recognises { get; } = [];

    public Problem? RegisterRefusal { get; init; }

    public Problem? AssignRefusal { get; init; }

    /// <summary>When true, every removal reports a declined approval and removes nothing.</summary>
    public bool RemoveCancelled { get; init; }

    public Dictionary<ProjectId, ProjectRequirementReport> VerifyReports { get; } = [];

    public FakeProjectOperations With(Project project)
    {
        ArgumentNullException.ThrowIfNull(project);
        _projects.Add(project);
        return this;
    }

    public Task<OperationResult<Project>> RegisterAsync(
        ProjectRegistrationRequest request,
        CancellationToken cancellationToken = default) =>
        StoreAsync(request, ProjectOrigin.Registered);

    public Task<OperationResult<Project>> ImportAsync(
        ProjectRegistrationRequest request,
        CancellationToken cancellationToken = default) =>
        StoreAsync(request, ProjectOrigin.Imported);

    private Task<OperationResult<Project>> StoreAsync(ProjectRegistrationRequest request, ProjectOrigin origin)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (RegisterRefusal is { } refusal)
        {
            return Task.FromResult(OperationResult<Project>.Failure(refusal));
        }

        var project = new Project
        {
            Id = ProjectId.New(),
            Name = request.Name,
            Location = request.Location,
            Type = request.Type,
            Origin = origin,
            RegisteredAt = DateTimeOffset.UnixEpoch,
        };

        _projects.Add(project);

        return Task.FromResult(OperationResult<Project>.Success(project));
    }

    /// <summary>
    /// Refuses the way the real module does — carrying the same problem alongside
    /// <c>RequiresManualSelection</c>, per <c>ProjectTypeIdentifier.Unavailable</c>. A double
    /// that omitted it would let the presentation layer's "why" branch go untested against
    /// the one condition it exists for.
    /// </summary>
    public Task<ProjectTypeIdentification> IdentifyTypeAsync(
        string location,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(Recognises.TryGetValue(location, out var known)
            ? new ProjectTypeIdentification
            {
                Location = location,
                Type = ProjectType.TryCreate(known.Id, out var type) ? type : null,
                TypeName = known.Name,
                RequiresManualSelection = false,
            }
            : new ProjectTypeIdentification
            {
                Location = location,
                RequiresManualSelection = true,
                Problems = [Problem.Warning(ProblemCodes.ProjectTypeIdentificationUnavailable, detail: location)],
            });

    public Task<IReadOnlyList<Project>> ListAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<Project>>([.. _projects]);

    public Task<OperationResult<Project>> GetAsync(
        ProjectId projectId,
        CancellationToken cancellationToken = default)
    {
        var found = _projects.Find(p => p.Id == projectId);

        return Task.FromResult(found is null
            ? OperationResult<Project>.Failure(
                Problem.Error(ProblemCodes.ProjectNotFound, detail: projectId.Value))
            : OperationResult<Project>.Success(found));
    }

    public Task<OperationResult<ProjectReport>> StatusAsync(
        ProjectId projectId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(OperationResult<ProjectReport>.Success(new ProjectReport
        {
            ProjectId = projectId,
            Status = _running.Contains(projectId) ? ProjectStatus.Running : ProjectStatus.Registered,
        }));

    public Task<OperationResult<ProjectConfiguration>> GetConfigurationAsync(
        ProjectId projectId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(OperationResult<ProjectConfiguration>.Success(
            new ProjectConfiguration
            {
                ProjectId = projectId,
                Values = _configurations.TryGetValue(projectId, out var values)
                    ? values
                    : new Dictionary<string, string>(StringComparer.Ordinal),
            }));

    public Task<OperationResult<ProjectConfiguration>> ConfigureAsync(
        ConfigureProjectRequest request,
        CancellationToken cancellationToken = default)
    {
        _configurations[request.ProjectId] = request.Values;

        return Task.FromResult(OperationResult<ProjectConfiguration>.Success(
            new ProjectConfiguration { ProjectId = request.ProjectId, Values = request.Values }));
    }

    public Task<ProjectRemovalReport> RemoveAsync(
        RemoveProjectRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var found = _projects.Find(p => p.Id == request.ProjectId);

        if (found is null)
        {
            return Task.FromResult(new ProjectRemovalReport
            {
                ProjectId = request.ProjectId,
                Result = OperationResult.Failure(
                    Problem.Error(ProblemCodes.ProjectNotFound, detail: request.ProjectId.Value)),
                Location = string.Empty,
                ProjectFilesDeleted = false,
            });
        }

        if (RemoveCancelled)
        {
            return Task.FromResult(new ProjectRemovalReport
            {
                ProjectId = request.ProjectId,
                Result = OperationResult.Cancelled(),
                Location = found.Location,
                ProjectFilesDeleted = false,
            });
        }

        _projects.Remove(found);
        _requirements.Remove(request.ProjectId);
        _assignedEnvironments.Remove(request.ProjectId);
        _configurations.Remove(request.ProjectId);

        return Task.FromResult(new ProjectRemovalReport
        {
            ProjectId = request.ProjectId,
            Result = OperationResult.Success(),
            Location = found.Location,
            ProjectFilesDeleted = request.DeleteProjectFiles,
        });
    }

    public Task<OperationResult<IReadOnlyList<PackageRequirement>>> RequirementsAsync(
        ProjectId projectId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(OperationResult<IReadOnlyList<PackageRequirement>>.Success(
            _requirements.TryGetValue(projectId, out var requirements) ? requirements : []));

    public Task<OperationResult<IReadOnlyList<PackageRequirement>>> SetRequirementsAsync(
        SetProjectRequirementsRequest request,
        CancellationToken cancellationToken = default)
    {
        _requirements[request.ProjectId] = [.. request.Requires];

        return Task.FromResult(OperationResult<IReadOnlyList<PackageRequirement>>.Success(request.Requires));
    }

    public Task<OperationResult<ProjectRequirementReport>> VerifyRequirementsAsync(
        ProjectId projectId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(OperationResult<ProjectRequirementReport>.Success(
            VerifyReports.TryGetValue(projectId, out var report)
                ? report
                : new ProjectRequirementReport { ProjectId = projectId, Unmet = [], Checked = 0 }));

    public Task<OperationResult<EnvironmentId?>> AssignedEnvironmentAsync(
        ProjectId projectId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(OperationResult<EnvironmentId?>.Success(
            _assignedEnvironments.TryGetValue(projectId, out var environmentId) ? environmentId : null));

    public Task<OperationResult> AssignEnvironmentAsync(
        ProjectId projectId,
        EnvironmentId environmentId,
        CancellationToken cancellationToken = default)
    {
        if (AssignRefusal is { } refusal)
        {
            return Task.FromResult(OperationResult.Failure(refusal));
        }

        _assignedEnvironments[projectId] = environmentId;

        return Task.FromResult(OperationResult.Success());
    }

    /// <summary>
    /// Every start, stop and restart asked for, in order, as <c>"start:&lt;id&gt;"</c>.
    /// </summary>
    /// <remarks>
    /// The verb and the identifier, because a screen's Restart button calling Stop then Start
    /// and a screen's Restart button calling Restart are two different things and only one of
    /// them is what the module was given.
    /// </remarks>
    public List<string> Operations { get; } = [];

    /// <summary>When set, every start and restart refuses with it and nothing changes.</summary>
    public Problem? StartRefusal { get; init; }

    public Task<OperationResult> StartAsync(
        ProjectId projectId,
        CancellationToken cancellationToken = default) =>
        Record("start", projectId, running: true);

    /// <summary>When set, every stop refuses with it and the Project stays running.</summary>
    /// <remarks>
    /// Separate from <see cref="StartRefusal"/> rather than one field for both, because a stop
    /// that will not stop is the case that leaves the machine in a state the user has to
    /// resolve — the one refusal a screen most needs to report, and the one it would be
    /// easiest to arrange away by reusing the start's.
    /// </remarks>
    public Problem? StopRefusal { get; init; }

    /// <summary>When set, every stop succeeds and reports it, as when services are left running.</summary>
    public Problem? StopNotice { get; init; }

    public Task<OperationResult> StopAsync(
        ProjectId projectId,
        CancellationToken cancellationToken = default)
    {
        Operations.Add($"stop:{projectId.Value}");

        if (StopRefusal is { } refusal)
        {
            return Task.FromResult(OperationResult.Failure(refusal));
        }

        _running.Remove(projectId);

        return Task.FromResult(StopNotice is { } notice
            ? OperationResult.SuccessWithProblems(notice)
            : OperationResult.Success());
    }

    public Task<OperationResult> RestartAsync(
        ProjectId projectId,
        CancellationToken cancellationToken = default) =>
        Record("restart", projectId, running: true);

    private Task<OperationResult> Record(string verb, ProjectId projectId, bool running)
    {
        Operations.Add($"{verb}:{projectId.Value}");

        if (StartRefusal is { } refusal)
        {
            return Task.FromResult(OperationResult.Failure(refusal));
        }

        if (running)
        {
            _running.Add(projectId);
        }

        return Task.FromResult(OperationResult.Success());
    }
}
