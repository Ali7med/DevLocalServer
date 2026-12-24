using DevServer.Core.Domain;
using DevServer.Core.Results;

namespace DevServer.Core.Abstractions;

/// <summary>Brings sites and databases over from another tool (CR-67).</summary>
public interface IProjectImporter
{
    Task<IReadOnlyList<ImportSource>> FindAsync(CancellationToken cancellationToken = default);

    /// <summary>The tool in a folder the user chose, or null.</summary>
    Task<ImportSource?> LookAsync(string folder, CancellationToken cancellationToken = default);

    /// <summary>
    /// Copies what was chosen. One that fails is reported and the others go on; nothing of the other
    /// tool is changed.
    /// </summary>
    Task<OperationResult<ImportReport>> ImportAsync(
        ImportRequest request,
        IProgress<ImportProgress>? progress = null,
        CancellationToken cancellationToken = default);
}

public sealed record ImportSource
{
    public required FoundTool Tool { get; init; }

    public required IReadOnlyList<ImportSite> Sites { get; init; }

    /// <summary>The databases, by name. Those of the first server with the name, when two have it.</summary>
    public required IReadOnlyList<string> Databases { get; init; }
}

/// <param name="Type">Null when no kind of Project fits. It cannot be brought over then.</param>
/// <param name="Database">The database its own settings name.</param>
public sealed record ImportSite(string Name, string Folder, ProjectTypeMarks? Type, string? Database);

public sealed record ImportRequest
{
    public required ImportSource Source { get; init; }

    public required IReadOnlyList<ImportSite> Sites { get; init; }

    public required IReadOnlyList<string> Databases { get; init; }

    /// <summary>The folder that will hold the copies.</summary>
    public required string Parent { get; init; }
}

public sealed record ImportReport
{
    public IReadOnlyList<ImportedSite> Sites { get; init; } = [];

    public IReadOnlyList<ImportedDatabase> Databases { get; init; } = [];

    public IReadOnlyList<ImportFailure> Failures { get; init; } = [];

    /// <summary>What is missing from the things that did come over.</summary>
    public IReadOnlyList<ImportOmission> LeftOut { get; init; } = [];

    /// <summary>The database server they went to, by product name.</summary>
    public string? Server { get; init; }

    /// <summary>What has to be installed before databases can be taken over.</summary>
    public IReadOnlyList<string> MissingServer { get; init; } = [];
}

/// <param name="KnowsDatabase">Its settings were changed to the new database.</param>
public sealed record ImportedSite(Project Project, bool KnowsDatabase);

/// <param name="Name">What it is called now.</param>
public sealed record ImportedDatabase(string Original, string Name);

public sealed record ImportFailure(string Name, IReadOnlyList<Problem> Problems);

/// <param name="Name">The site or the database it is missing from.</param>
/// <param name="Items">Each one by its name. Empty where there is nothing to name.</param>
public sealed record ImportOmission(string Name, ImportOmissionKind Kind, IReadOnlyList<string> Items);

public enum ImportOmissionKind
{
    /// <summary>Folders of the site that Windows refused to open.</summary>
    Folders = 0,

    /// <summary>Links in the site's folder.</summary>
    Links = 1,

    /// <summary>Scheduled events of the database.</summary>
    Events = 2,

    /// <summary>The old server did not say whether the database has scheduled events.</summary>
    EventsUnknown = 3,

    /// <summary>The database's own character set and sort order, which could not be set on the new server.</summary>
    Options = 4,
}

/// <param name="Name">The site or the database being copied.</param>
public sealed record ImportProgress(ImportStage Stage, string? Name = null, string? Detail = null);

public enum ImportStage
{
    ReadingDatabases = 0,

    Database = 1,

    Site = 2,
}
