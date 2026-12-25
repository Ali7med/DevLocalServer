using DevServer.Core.Domain;
using DevServer.Core.Modules.EnvironmentManager;
using DevServer.Core.Results;

namespace DevServer.Core.Abstractions;

/// <summary>Makes a new Project, ready to open: its files, its database and its settings (CR-65).</summary>
public interface IProjectCreator
{
    /// <summary>The kinds that can be made.</summary>
    Task<IReadOnlyList<ProjectTypeMarks>> KindsAsync(CancellationToken cancellationToken = default);

    /// <summary>What has to be installed before one of this kind can be made, and what could be.</summary>
    Task<NewProjectNeeds> NeedsAsync(ProjectType type, CancellationToken cancellationToken = default);

    /// <summary>
    /// Makes one. When it cannot be finished, everything it made is taken away again.
    /// </summary>
    Task<OperationResult<NewProject>> CreateAsync(
        NewProjectRequest request,
        IProgress<NewProjectProgress>? progress = null,
        CancellationToken cancellationToken = default);
}

/// <param name="Missing">What it cannot be made without: of several that would do, the one its kind names first.</param>
/// <param name="Database">
/// A database server, when it could use one and none is installed. It is made without one too, so the user chooses.
/// Null for a kind that has none, that has to have one, and where one is there.
/// </param>
public sealed record NewProjectNeeds(IReadOnlyList<WantedPackage> Missing, WantedPackage? Database = null)
{
    /// <summary>The database servers that are there and would do, the one that is used without a choice first.</summary>
    public IReadOnlyList<DatabaseChoice> Choices { get; init; } = [];
}

/// <summary>One server a new Project can keep its data in.</summary>
/// <param name="Module">A part of the runtime that it needs for that and that is not on yet, or null.</param>
public sealed record DatabaseChoice(SuppliedPackage Server, string Name, string? Module = null)
{
    /// <summary>What a screen reader says of it in a list.</summary>
    public override string ToString() => Name;
}

public sealed record NewProjectRequest
{
    public required string Name { get; init; }

    /// <summary>The folder that will hold the Project's own.</summary>
    public required string Parent { get; init; }

    public required ProjectType Type { get; init; }

    /// <summary>The server its database is made on, or null for the one its kind is best with.</summary>
    public SuppliedPackage? Database { get; init; }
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
