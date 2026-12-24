using DevServer.Core.Domain;
using DevServer.Core.Results;

namespace DevServer.Core.Abstractions;

/// <summary>Makes a new Project, ready to open: its files, its database and its settings (CR-65).</summary>
public interface IProjectCreator
{
    /// <summary>The kinds that can be made.</summary>
    Task<IReadOnlyList<ProjectTypeMarks>> KindsAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Makes one. When it cannot be finished, everything it made is taken away again.
    /// </summary>
    Task<OperationResult<NewProject>> CreateAsync(
        NewProjectRequest request,
        IProgress<NewProjectProgress>? progress = null,
        CancellationToken cancellationToken = default);
}

public sealed record NewProjectRequest
{
    public required string Name { get; init; }

    /// <summary>The folder that will hold the Project's own.</summary>
    public required string Parent { get; init; }

    public required ProjectType Type { get; init; }
}

public sealed record NewProject
{
    /// <summary>Null when something it needs is not installed. Nothing was made then.</summary>
    public Project? Project { get; init; }

    /// <summary>The database made for it.</summary>
    public string? Database { get; init; }

    /// <summary>What has to be installed first: one of each group, by product name.</summary>
    public IReadOnlyList<IReadOnlyList<string>> Missing { get; init; } = [];
}

/// <param name="Detail">What the program at work last said.</param>
/// <param name="Project">Given once, when the Project is on the list. What is still to do, it is shown on.</param>
public sealed record NewProjectProgress(NewProjectStage Stage, string? Detail = null, ProjectId? Project = null);

public enum NewProjectStage
{
    Preparing = 0,

    Files = 1,

    Database = 2,

    Finishing = 3,
}
