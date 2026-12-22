using DevServer.Core.Domain;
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
