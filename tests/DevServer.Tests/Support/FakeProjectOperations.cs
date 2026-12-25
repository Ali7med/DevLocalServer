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
    public bool RemoveCancelled { get; set; }

    /// <summary>When set, every removal the user agreed to fails with it, and the Project stays.</summary>
    public Problem? RemoveRefusal { get; init; }

    /// <summary>When set, every removal removes the Project and reports this as well.</summary>
    public Problem? RemoveNotice { get; init; }

    /// <summary>When true, the user chose that what belongs to the Project goes too, where that is offered.</summary>
    public bool DeletesBelonging { get; init; }

    public List<RemoveProjectRequest> Removals { get; } = [];

    public Dictionary<ProjectId, ProjectRequirementReport> VerifyReports { get; } = [];

    /// <summary>What comes with a Project that is added, as its address.</summary>
    public Action<Project>? OnRegistered { get; set; }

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
        OnRegistered?.Invoke(project);

        return Task.FromResult(OperationResult<Project>.Success(project));
    }

    /// <summary>
    /// Refuses the way the real module does — carrying the same problem alongside
    /// <c>RequiresManualSelection</c>, per <c>ProjectTypeIdentifier.Unavailable</c>. A double
    /// that omitted it would let the presentation layer's "why" branch go untested against
    /// the one condition it exists for.
    /// </summary>
    public Task<OperationResult> ChangeAsync(ProjectId projectId, string name, ProjectType type, CancellationToken cancellationToken = default)
    {
        var at = _projects.FindIndex(project => project.Id == projectId);
        _projects[at] = _projects[at] with { Name = name, Type = type };

        return Task.FromResult(OperationResult.Success());
    }

    /// <summary>What <see cref="FindInsideAsync"/> finds, by the folder it is asked about.</summary>
    public Dictionary<string, string[]> Inside { get; } = [];

    public async Task<IReadOnlyList<ProjectTypeIdentification>> FindInsideAsync(string folder, CancellationToken cancellationToken = default) =>
        await Task.WhenAll((Inside.GetValueOrDefault(folder) ?? []).Select(found => IdentifyTypeAsync(found, cancellationToken)));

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

    /// <summary>The ones DevServer was closed on before they were finished.</summary>
    public HashSet<ProjectId> Unfinished { get; } = [];

    /// <summary>Those of them of which only the preparing was cut short.</summary>
    public HashSet<ProjectId> HalfPrepared { get; } = [];

    public Task<OperationResult<ProjectConfiguration>> GetConfigurationAsync(
        ProjectId projectId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(OperationResult<ProjectConfiguration>.Success(
            new ProjectConfiguration
            {
                ProjectId = projectId,
                IsUnfinished = Unfinished.Contains(projectId) || HalfPrepared.Contains(projectId),
                IsPreparing = HalfPrepared.Contains(projectId),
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

    public async Task<ProjectRemovalReport> RemoveAsync(
        RemoveProjectRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        Removals.Add(request);

        var found = _projects.Find(p => p.Id == request.ProjectId);

        if (found is null)
        {
            return new ProjectRemovalReport
            {
                ProjectId = request.ProjectId,
                Result = OperationResult.Failure(
                    Problem.Error(ProblemCodes.ProjectNotFound, detail: request.ProjectId.Value)),
                Location = string.Empty,
                ProjectFilesDeleted = false,
            };
        }

        if (request is { AsksUser: true, Belonging.DeleteAsync: { } delete } && DeletesBelonging)
        {
            await delete(cancellationToken);
            _projects.Remove(found);

            return new ProjectRemovalReport
            {
                ProjectId = request.ProjectId,
                Result = OperationResult.Success(),
                Location = found.Location,
                ProjectFilesDeleted = false,
                BelongingDeleted = true,
            };
        }

        if (RemoveCancelled)
        {
            return new ProjectRemovalReport
            {
                ProjectId = request.ProjectId,
                Result = OperationResult.Cancelled(),
                Location = found.Location,
                ProjectFilesDeleted = false,
            };
        }

        if (request.EndFirst is { } endFirst)
        {
            await endFirst(cancellationToken);
        }

        if (RemoveRefusal is { } refusal)
        {
            _running.Remove(request.ProjectId);

            return new ProjectRemovalReport
            {
                ProjectId = request.ProjectId,
                Result = OperationResult.Failure(refusal),
                Location = found.Location,
                ProjectFilesDeleted = false,
            };
        }

        _projects.Remove(found);
        _requirements.Remove(request.ProjectId);
        _assignedEnvironments.Remove(request.ProjectId);
        _configurations.Remove(request.ProjectId);

        return new ProjectRemovalReport
        {
            ProjectId = request.ProjectId,
            Result = RemoveNotice is { } notice ? OperationResult.Partial(["registration"], ["stop"], notice) : OperationResult.Success(),
            Location = found.Location,
            ProjectFilesDeleted = request.AsksUser && FilesGo,
        };
    }

    /// <summary>Whether the user answers that the files go too.</summary>
    public bool FilesGo { get; set; }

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

    /// <summary>The Environments that were asked to be deleted.</summary>
    public List<EnvironmentId> RemovedEnvironments { get; } = [];

    public Task<OperationResult> RemoveEnvironmentAsync(EnvironmentId environmentId, CancellationToken cancellationToken = default)
    {
        if (_assignedEnvironments.ContainsValue(environmentId))
        {
            return Task.FromResult(OperationResult.Failure(Problem.Error(ProblemCodes.EnvironmentInUse)));
        }

        RemovedEnvironments.Add(environmentId);
        return Task.FromResult(OperationResult.Success());
    }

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
    public Problem? StartRefusal { get; set; }

    /// <summary>What a start that succeeds reports all the same, such as a program that ended.</summary>
    public Problem? StartNotice { get; set; }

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

            if (StartNotice is { } notice)
            {
                return Task.FromResult(OperationResult.SuccessWithProblems(notice));
            }
        }

        return Task.FromResult(OperationResult.Success());
    }

    /// <summary>What another window or an AI tool does to it, which no screen is told of.</summary>
    public void Elsewhere(ProjectId projectId, bool running) => _ = running ? _running.Add(projectId) : _running.Remove(projectId);

    public void TakeAway(ProjectId projectId) => _projects.RemoveAll(project => project.Id == projectId);
}
