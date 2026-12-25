using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.PackageManager;
using DevServer.Core.Results;
using DevServer.Infrastructure.Storage;

namespace DevServer.Tests.Support;

/// <summary>
/// An in-memory Project store that can be told to fail either half of its job.
/// </summary>
/// <remarks>
/// <para>
/// What the workflows using this double are about is <em>when</em> a Project is read and
/// written and what happens when it cannot be — not how rows reach a database. The case that
/// matters most, a read or a write that fails, is also the hardest one to arrange for real.
/// </para>
/// <para>
/// It refuses what <see cref="SqliteProjectStore"/> refuses and reports the same codes, taken
/// from the registry rather than copied as literals so the two cannot drift. A double that
/// accepts what the store refuses is worse than no double at all: every workflow test that
/// registers one identity twice passes, and the defect is found on a user's machine.
/// </para>
/// <para>
/// An unknown identifier is a reported absence here too, never an empty Project: a double
/// that answered with a blank one would let a caller that never registered anything read a
/// configuration, remove a Project and be told it worked.
/// </para>
/// <para>
/// <b>It holds no file system, exactly as the real store holds none.</b> That is the property
/// under test in half the removal suite — `04` requires that removing a Project not delete
/// the project files, and a double able to delete one would let a regression through that the
/// real store makes impossible.
/// </para>
/// <para>
/// Nothing here is static. Static state would let one test's Project leak into the next, and
/// that leak looks exactly like the persistence the real store provides — so the test that
/// was supposed to prove persistence would pass without it.
/// </para>
/// </remarks>
internal sealed class FakeProjectStore : IProjectStore, IStartedProjects
{
    private readonly HashSet<ProjectId> _started = [];

    public Task<IReadOnlySet<ProjectId>> StartedAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlySet<ProjectId>>(_started.ToHashSet());

    public Task<OperationResult> SetStartedAsync(ProjectId projectId, bool started, CancellationToken cancellationToken = default)
    {
        _ = started ? _started.Add(projectId) : _started.Remove(projectId);
        return Task.FromResult(OperationResult.Success());
    }

    /// <summary>Names this store in a <see cref="Problem"/>, as the real one does.</summary>
    private const string Component = "ProjectStore";

    private readonly List<Project> _projects = [];

    /// <summary>The requirements of each Project, as the real store's child table holds them.</summary>
    private readonly Dictionary<ProjectId, IReadOnlyList<PackageRequirement>> _requirements = [];

    /// <summary>The Environment each Project is assigned to, as the real store's column holds it.</summary>
    private readonly Dictionary<ProjectId, EnvironmentId?> _assignedEnvironments = [];

    /// <summary>When true, every read reports a failure and returns nothing.</summary>
    /// <remarks>
    /// Reported as unreadable rather than as absent, because the two lead somewhere
    /// different: a caller that treats them alike drops a registration because a file was
    /// locked, and that is the defect these tests look for.
    /// </remarks>
    public bool FailReads { get; init; }

    /// <summary>When true, every write reports a failure and stores nothing.</summary>
    public bool FailWrites { get; init; }

    /// <summary>How many Projects are stored right now.</summary>
    public int Count => _projects.Count;

    /// <summary>Stores a Project directly, for arranging a starting state.</summary>
    /// <remarks>
    /// Bypasses <see cref="FailWrites"/> deliberately: a store told to refuse writes refuses
    /// the arrangement too, and the one case worth arranging is a Project that exists in a
    /// store that will not let it be removed. Invalid arrangements throw rather than report —
    /// this is arrangement, and a starting state the real store could never have reached is a
    /// test that proves nothing about the real one.
    /// </remarks>
    public FakeProjectStore With(Project project)
    {
        ArgumentNullException.ThrowIfNull(project);

        if (string.IsNullOrEmpty(project.Type.Value))
        {
            throw new ArgumentException("A project must carry a type", nameof(project));
        }

        if (_projects.Exists(stored => stored.Id == project.Id))
        {
            throw new ArgumentException($"'{project.Id.Value}' is already registered", nameof(project));
        }

        _projects.Add(project);

        return this;
    }

    /// <inheritdoc />
    public Task<OperationResult<Project>> GetAsync(
        ProjectId projectId,
        CancellationToken cancellationToken = default)
    {
        if (FailReads)
        {
            return Task.FromResult(OperationResult<Project>.Failure(Problem.Error(
                ProblemCodes.ProjectReadFailed,
                component: Component,
                detail: projectId.Value)));
        }

        var found = _projects.Find(project => project.Id == projectId);

        return Task.FromResult(found is null
            ? OperationResult<Project>.Failure(Problem.Error(
                ProblemCodes.ProjectNotFound,
                component: Component,
                detail: projectId.Value))
            : OperationResult<Project>.Success(found));
    }

    /// <inheritdoc />
    /// <remarks>
    /// A failed read is an empty list, as it is in the real store: the contract returns the
    /// list itself and has nowhere to report. Ordered by name and then by identity for the
    /// same reason the real store orders that way — two Projects may share a name, and an
    /// order the collection chose would differ between the double and the store.
    /// </remarks>
    public Task<IReadOnlyList<Project>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        if (FailReads)
        {
            return Task.FromResult<IReadOnlyList<Project>>([]);
        }

        return Task.FromResult<IReadOnlyList<Project>>(
        [
            .. _projects
                .OrderBy(project => project.Name, StringComparer.Ordinal)
                .ThenBy(project => project.Id.Value, StringComparer.Ordinal),
        ]);
    }

    /// <inheritdoc />
    public Task<OperationResult> AddAsync(Project project, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(project);

        if (string.IsNullOrEmpty(project.Type.Value))
        {
            // The real store refuses this before it opens a connection: `04` requires every
            // Project to contain a Project Type, and a row without one reads back as a
            // format failure for the rest of that Project's life.
            return Task.FromResult(OperationResult.Failure(Problem.Error(
                ProblemCodes.ProjectTypeUnsupported,
                component: Component,
                detail: project.Id.Value)));
        }

        if (_projects.Exists(stored => stored.Id == project.Id))
        {
            return Task.FromResult(OperationResult.Failure(Problem.Error(
                ProblemCodes.ProjectAlreadyRegistered,
                component: Component,
                detail: project.Id.Value)));
        }

        if (FailWrites)
        {
            return Task.FromResult(OperationResult.Failure(Problem.Error(
                ProblemCodes.ProjectWriteFailed,
                component: Component,
                detail: project.Id.Value)));
        }

        _projects.Add(project);

        return Task.FromResult(OperationResult.Success());
    }

    /// <inheritdoc />
    /// <remarks>
    /// Removing one that is not there succeeds, as it does in the real store (Rule 12). And,
    /// as in the real store, this removes a row and nothing else — there is no directory to
    /// reach from here.
    /// </remarks>
    public Task<OperationResult> ChangeAsync(ProjectId projectId, string name, ProjectType type, CancellationToken cancellationToken = default)
    {
        var at = _projects.FindIndex(project => project.Id == projectId);

        if (at < 0 || FailWrites)
        {
            return Task.FromResult(OperationResult.Failure(Problem.Error(
                at < 0 ? ProblemCodes.ProjectNotFound : ProblemCodes.ProjectWriteFailed, component: Component, detail: projectId.Value)));
        }

        _projects[at] = _projects[at] with { Name = name, Type = type };
        return Task.FromResult(OperationResult.Success());
    }

    public Task<OperationResult> RemoveAsync(
        ProjectId projectId,
        CancellationToken cancellationToken = default)
    {
        if (FailWrites)
        {
            return Task.FromResult(OperationResult.Failure(Problem.Error(
                ProblemCodes.ProjectWriteFailed,
                component: Component,
                detail: projectId.Value)));
        }

        _projects.RemoveAll(project => project.Id == projectId);

        // The real store's cascade, done by hand. A double that kept the requirements of a
        // removed Project would let a re-registration under the same identity inherit them,
        // and the real store cannot do that — so the difference would only ever show up as a
        // test passing over behaviour the store does not have.
        _requirements.Remove(projectId);
        _assignedEnvironments.Remove(projectId);

        return Task.FromResult(OperationResult.Success());
    }

    /// <inheritdoc />
    public Task<OperationResult<IReadOnlyList<PackageRequirement>>> GetRequirementsAsync(
        ProjectId projectId,
        CancellationToken cancellationToken = default)
    {
        if (FailReads)
        {
            return Task.FromResult(OperationResult<IReadOnlyList<PackageRequirement>>.Failure(
                Problem.Error(
                    ProblemCodes.ProjectReadFailed,
                    component: Component,
                    detail: projectId.Value)));
        }

        // The registration is checked first, exactly as the real store checks it: an unknown
        // identifier is reported rather than answered with an empty list, because a caller
        // that reads "requires nothing" from a Project that does not exist goes on to start
        // it.
        if (!_projects.Exists(project => project.Id == projectId))
        {
            return Task.FromResult(OperationResult<IReadOnlyList<PackageRequirement>>.Failure(
                Problem.Error(
                    ProblemCodes.ProjectNotFound,
                    component: Component,
                    detail: projectId.Value)));
        }

        return Task.FromResult(OperationResult<IReadOnlyList<PackageRequirement>>.Success(
            _requirements.TryGetValue(projectId, out var stored) ? stored : []));
    }

    /// <inheritdoc />
    /// <remarks>
    /// Replaces rather than merges, and stores nothing when the write is set to fail — so a
    /// caller that ignored the failure and read the set back sees the previous one, which is
    /// what the real store leaves behind when its transaction rolls back.
    /// </remarks>
    public Task<OperationResult> SetRequirementsAsync(
        ProjectId projectId,
        IReadOnlyList<PackageRequirement> requirements,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(requirements);

        if (!_projects.Exists(project => project.Id == projectId))
        {
            return Task.FromResult(OperationResult.Failure(Problem.Error(
                ProblemCodes.ProjectNotFound,
                component: Component,
                detail: projectId.Value)));
        }

        if (FailWrites)
        {
            return Task.FromResult(OperationResult.Failure(Problem.Error(
                ProblemCodes.ProjectWriteFailed,
                component: Component,
                detail: projectId.Value)));
        }

        _requirements[projectId] = [.. requirements];

        return Task.FromResult(OperationResult.Success());
    }

    /// <inheritdoc />
    public Task<OperationResult<EnvironmentId?>> GetAssignedEnvironmentAsync(
        ProjectId projectId,
        CancellationToken cancellationToken = default)
    {
        if (FailReads)
        {
            return Task.FromResult(OperationResult<EnvironmentId?>.Failure(Problem.Error(
                ProblemCodes.ProjectReadFailed,
                component: Component,
                detail: projectId.Value)));
        }

        if (!_projects.Exists(project => project.Id == projectId))
        {
            return Task.FromResult(OperationResult<EnvironmentId?>.Failure(Problem.Error(
                ProblemCodes.ProjectNotFound,
                component: Component,
                detail: projectId.Value)));
        }

        return Task.FromResult(OperationResult<EnvironmentId?>.Success(
            _assignedEnvironments.TryGetValue(projectId, out var assigned) ? assigned : null));
    }

    /// <inheritdoc />
    public Task<OperationResult> SetAssignedEnvironmentAsync(
        ProjectId projectId,
        EnvironmentId? environmentId,
        CancellationToken cancellationToken = default)
    {
        if (!_projects.Exists(project => project.Id == projectId))
        {
            return Task.FromResult(OperationResult.Failure(Problem.Error(
                ProblemCodes.ProjectNotFound,
                component: Component,
                detail: projectId.Value)));
        }

        if (FailWrites)
        {
            return Task.FromResult(OperationResult.Failure(Problem.Error(
                ProblemCodes.ProjectWriteFailed,
                component: Component,
                detail: projectId.Value)));
        }

        _assignedEnvironments[projectId] = environmentId;

        return Task.FromResult(OperationResult.Success());
    }
}
