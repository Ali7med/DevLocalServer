using DevServer.Core.Domain;
using DevServer.Core.Results;

namespace DevServer.Core.Abstractions;

/// <summary>
/// One file in a Project's folder that says what it runs on, so that another computer can be set up
/// the same way (CR-69).
/// </summary>
public interface IProjectBlueprints
{
    /// <summary>Describes a Project as it runs now, and returns the path of the file.</summary>
    Task<OperationResult<string>> WriteAsync(ProjectId projectId, CancellationToken cancellationToken = default);

    /// <summary>What the file in this folder says, or null when there is none or it cannot be read.</summary>
    Task<ProjectBlueprint?> ReadAsync(string folder, CancellationToken cancellationToken = default);

    /// <summary>
    /// Whether a Project already runs on what its file says. A later version of the same release line
    /// counts: the file is not made out of date by an update.
    /// </summary>
    Task<bool> IsMetAsync(ProjectId projectId, ProjectBlueprint blueprint, CancellationToken cancellationToken = default);

    /// <summary>The Packages <see cref="BuildAsync"/> would install or finds there, for the question that is asked before it.</summary>
    Task<IReadOnlyList<WantedPackage>> PackagesAsync(ProjectId projectId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Installs what is missing, gives the Project its Environment, its database and its settings, and
    /// does the work a copy of such a Project needs. Doing it again changes nothing that is right.
    /// </summary>
    Task<OperationResult<BlueprintOutcome>> BuildAsync(
        ProjectId projectId,
        IProgress<BlueprintProgress>? progress = null,
        CancellationToken cancellationToken = default);
}

/// <summary>What the file says.</summary>
public sealed record ProjectBlueprint
{
    public string? Name { get; init; }

    public ProjectType? Type { get; init; }

    /// <summary>What the Project runs on, each with the version it was used with.</summary>
    public required IReadOnlyList<WantedPackage> Packages { get; init; }

    /// <summary>The modules that were on, by the Package they belong to.</summary>
    public IReadOnlyDictionary<PackageId, IReadOnlyList<string>> Modules { get; init; } =
        new Dictionary<PackageId, IReadOnlyList<string>>();

    /// <summary>The name of its database, when it has one.</summary>
    public string? Database { get; init; }

    /// <summary>The Project's own settings in this application, such as the folder that is served.</summary>
    public IReadOnlyDictionary<string, string> Settings { get; init; } =
        new Dictionary<string, string>(StringComparer.Ordinal);
}

public sealed record BlueprintOutcome
{
    /// <summary>The Environment it was given.</summary>
    public required string EnvironmentName { get; init; }

    /// <summary>What was installed for it.</summary>
    public IReadOnlyList<string> Installed { get; init; } = [];

    /// <summary>Versions that cannot be had any more, and what is used in their place.</summary>
    public IReadOnlyList<ReplacedVersion> Replaced { get; init; } = [];

    /// <summary>The database made for it, or null when it was there or it has none.</summary>
    public string? DatabaseMade { get; init; }
}

public sealed record ReplacedVersion(string Name, string Wanted, string Used);

/// <param name="Detail">What the program at work last said.</param>
public sealed record BlueprintProgress(BlueprintStage Stage, InstallProgress? Install = null, string? Detail = null);

public enum BlueprintStage
{
    Installing = 0,

    Files = 1,

    Database = 2,

    Finishing = 3,
}

/// <summary>Reads and writes the file (CR-69).</summary>
public interface IProjectBlueprintFile
{
    /// <summary>Its name, the same in every Project.</summary>
    string Name { get; }

    /// <returns>Null when there is no such file. A failure when there is one that says nothing usable.</returns>
    Task<OperationResult<ProjectBlueprint?>> ReadAsync(string folder, CancellationToken cancellationToken = default);

    Task<OperationResult<string>> WriteAsync(string folder, ProjectBlueprint blueprint, CancellationToken cancellationToken = default);
}
