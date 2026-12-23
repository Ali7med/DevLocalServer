using DevServer.Core.Domain;
using DevServer.Core.Modules.EnvironmentManager;
using DevServer.Core.Results;

namespace DevServer.Core.Abstractions;

/// <summary>Gives a Project the Environment its kind needs, from what is installed (CR-57).</summary>
public interface IProjectEnvironmentSetup
{
    /// <summary>
    /// Reuses an Environment that fits or creates one, and assigns it. A Project that already has
    /// one keeps it. Nothing is installed, and nothing is assigned while something is missing.
    /// </summary>
    Task<OperationResult<ProjectEnvironmentOutcome>> SetUpAsync(
        ProjectId projectId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// The same, with this Package where any of its kind would do. For a Project whose data is already
    /// on one of the installed servers (CR-67).
    /// </summary>
    Task<OperationResult<ProjectEnvironmentOutcome>> SetUpAsync(
        ProjectId projectId,
        SuppliedPackage chosen,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// The same for a Project whose Environment names something that is not installed any more (CR-68).
    /// Nothing changes while something is missing.
    /// </summary>
    Task<OperationResult<ProjectEnvironmentOutcome>> ChooseAgainAsync(ProjectId projectId, CancellationToken cancellationToken = default);

    /// <summary>
    /// What the Project's code can run on, with the versions installed: what its Environment has, and
    /// what its kind uses and this one does not have yet (CR-60, CR-77).
    /// </summary>
    Task<IReadOnlyList<ProjectRuntime>> RuntimesAsync(ProjectId projectId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Gives the Project another version of one of them. Everything else it uses stays, and no other
    /// Project is affected.
    /// </summary>
    Task<OperationResult<ProjectEnvironmentOutcome>> UseRuntimeAsync(
        ProjectId projectId,
        PackageId packageId,
        string version,
        CancellationToken cancellationToken = default);
}

/// <summary>What a Project's code runs on.</summary>
public sealed record ProjectRuntime
{
    public required PackageId PackageId { get; init; }

    public required string Name { get; init; }

    /// <remarks>Null when the Project does not have it yet.</remarks>
    public required string? Version { get; init; }

    /// <summary>Newest first. Without <see cref="Version"/> when that one is no longer installed.</summary>
    public required IReadOnlyList<string> Installed { get; init; }
}

/// <summary>What the Project was given, or what it still lacks. Both empty for a kind that needs nothing.</summary>
public sealed record ProjectEnvironmentOutcome
{
    /// <summary>The name of the assigned Environment, or null.</summary>
    public string? EnvironmentName { get; init; }

    /// <summary>
    /// What has to be installed first: for each need, the names of the Packages of which any one
    /// is enough.
    /// </summary>
    public IReadOnlyList<IReadOnlyList<string>> Missing { get; init; } = [];
}
