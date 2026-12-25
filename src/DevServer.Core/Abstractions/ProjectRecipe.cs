using DevServer.Core.Domain;

namespace DevServer.Core.Abstractions;

/// <summary>How a new Project of one kind is made (CR-65).</summary>
public sealed record ProjectRecipe
{
    /// <summary>Packages the making needs and the Project itself does not. One of each group.</summary>
    public IReadOnlyList<IReadOnlyList<PackageId>> Needs { get; init; } = [];

    /// <summary>What fills the empty folder.</summary>
    public required IReadOnlyList<ProjectWork> Fetch { get; init; }

    /// <summary>What runs once the settings are written.</summary>
    public IReadOnlyList<ProjectWork> Finish { get; init; } = [];

    /// <summary>What a copy from a repository needs before it runs, or null when nothing (CR-69).</summary>
    public ProjectRestore? Restore { get; init; }
}

/// <param name="Files">What brings the files a repository leaves out.</param>
/// <param name="Finish">What runs once the settings are written.</param>
public sealed record ProjectRestore(IReadOnlyList<ProjectWork> Files, IReadOnlyList<ProjectWork> Finish)
{
    /// <summary>Programs such a Project runs with. The user's own will do as well.</summary>
    public IReadOnlyList<NeededProgram> Runs { get; init; } = [];
}

/// <param name="Program">Its plain name.</param>
/// <param name="By">The Package that brings it.</param>
public sealed record NeededProgram(string Program, PackageId By);

/// <summary>When a piece of work of a <see cref="ProjectRestore"/> is done.</summary>
public enum WorkTime
{
    Always = 0,

    /// <summary>Only when the settings file was made just now, or has no key yet.</summary>
    NoKey = 1,

    /// <summary>Only when the database was made just now, or never got what belongs in it.</summary>
    NewDatabase = 2,
}

/// <summary>
/// One piece of work: a program that runs in the folder, or an archive unpacked into it. In a
/// <see cref="ProjectRestore"/> it can be neither: then it only says what has to be there.
/// </summary>
public sealed record ProjectWork
{
    /// <summary>The program's name, found among the Project's own tools. Null for a download.</summary>
    public string? Run { get; init; }

    /// <summary>
    /// Fixed text. Nothing the user typed is ever passed: a program that is a script would read
    /// some characters of it as commands. Only <see cref="FolderPlaceholder"/> is filled in, with
    /// the letters and digits of the Project's folder.
    /// </summary>
    public IReadOnlyList<string> Arguments { get; init; } = [];

    public Uri? Download { get; init; }

    /// <summary>Where the provider publishes the SHA-1 of the archive, in hexadecimal.</summary>
    public Uri? Checksum { get; init; }

    public WorkTime When { get; init; }

    /// <summary>How many leading folders of the archive to leave out.</summary>
    public int Strip { get; init; }

    /// <summary>
    /// The folder the program insists on making itself. What is in it becomes the Project's.
    /// </summary>
    public string? Makes { get; init; }

    /// <summary>
    /// Done only for a Project whose database one of these keeps; empty for one that has none.
    /// Null is always.
    /// </summary>
    public IReadOnlyList<PackageId>? With { get; init; }

    /// <summary>How long it may say nothing before it counts as stuck. Null is the usual time.</summary>
    public TimeSpan? Patience { get; init; }

    /// <summary>The Projects it is for, or null for all of the kind.</summary>
    public ProjectWorkPlace? Where { get; init; }

    /// <summary>
    /// Files or folders of which one is there once it was done, relative to the Project. They are what appears
    /// last, so that work which was cut short does not look done. Several pieces that give the same folder are
    /// ways to the same thing, and the first that can be used is.
    /// </summary>
    public IReadOnlyList<string> Gives { get; init; } = [];

    /// <summary>The Package that brings the program, installed when it is not there.</summary>
    public PackageId? By { get; init; }

    /// <summary>Whether the user's own copy of the program will do, wherever it is.</summary>
    public bool Anywhere { get; init; }

    /// <summary>Where that copy may be besides the search path.</summary>
    public IReadOnlyList<UsualPlace> Places { get; init; } = [];

    /// <summary>The command that brings the program, for one that is in no Package.</summary>
    public string? Hint { get; init; }

    /// <summary>
    /// The command of the Project (CR-78) that makes this needless while it runs. The user may run it by hand as
    /// well, so without this work nothing is certainly missing.
    /// </summary>
    public string? Instead { get; init; }

    /// <summary>Whether there is nothing here that DevServer could do itself.</summary>
    public bool IsOnlySaid => Run is null && Download is null;

    /// <summary>The folder it gives, as people would call it: <c>vendor</c>. Null for work that leaves none.</summary>
    public string? Folder => Gives.Count == 0 ? null
        : Gives[0].LastIndexOf('/') is > 0 and var end ? Gives[0][..end] : Gives[0];

    /// <summary>Whether this piece belongs to a Project with this database, or with none.</summary>
    public bool IsFor(PackageId? database) =>
        With is null || (database is { } package ? With.Contains(package) : With.Count == 0);

    /// <summary>Stands for the Project's folder in <see cref="Arguments"/> and <see cref="Makes"/>.</summary>
    public const string FolderPlaceholder = "{folder}";
}

/// <summary>Tells the Projects one piece of work is for from their files.</summary>
public sealed record ProjectWorkPlace
{
    /// <summary>Files of which one is there. Empty asks for none.</summary>
    public IReadOnlyList<string> Any { get; init; } = [];

    /// <summary>A JSON file, which has to have something in one of <see cref="Lists"/>.</summary>
    public string? File { get; init; }

    public IReadOnlyList<string> Lists { get; init; } = [];

    /// <summary>What one of the lists has to name, or null when anything in them is enough.</summary>
    public string? Named { get; init; }
}

/// <param name="Folder">A folder of Windows by its name, such as <c>ApplicationData</c>.</param>
/// <param name="Relative">The folder in it.</param>
public sealed record UsualPlace(string Folder, string Relative);

/// <summary>The file in which a kind of Project keeps its address and its database.</summary>
public sealed record ProjectSettingsFile
{
    public required string File { get; init; }

    /// <summary>What it is copied from when it is not there yet.</summary>
    public string? From { get; init; }

    public required ProjectSettingsFormat Format { get; init; }

    /// <summary>
    /// Names and what to write. May hold <c>{name}</c>, <c>{address}</c>, <c>{database}</c>,
    /// <c>{user}</c>, and inside <see cref="With"/> any value of that Package.
    /// </summary>
    public IReadOnlyDictionary<string, string> Values { get; init; } =
        new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>Written instead of <see cref="Values"/> for a Project that was used elsewhere (CR-67).</summary>
    public IReadOnlyDictionary<string, string> Moved { get; init; } =
        new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>Names that get a random text of their own.</summary>
    public IReadOnlyList<string> Secrets { get; init; } = [];

    /// <summary>Written only when the Project uses one of the named Packages.</summary>
    public IReadOnlyList<PackageSettings> With { get; init; } = [];

    /// <summary>Written into a new Project that has no database server (CR-80).</summary>
    public IReadOnlyDictionary<string, string> Without { get; init; } =
        new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>The name of the key it cannot run without and a program of its own makes, or null.</summary>
    public string? Key { get; init; }

    /// <summary>Databases that are a file in the Project, and the settings that say so.</summary>
    public IReadOnlyList<ProjectFileDatabase> FileDatabases { get; init; } = [];
}

public sealed record PackageSettings(
    IReadOnlyList<PackageId> Packages,
    IReadOnlyDictionary<string, string> Values)
{
    /// <summary>Other values that lead to the same server, by the name they are written under.</summary>
    public IReadOnlyDictionary<string, string> Same { get; init; } =
        new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>The port the Project takes when its settings name none.</summary>
    public int? UsualPort { get; init; }

    /// <summary>The part of a runtime the Project needs to use it, or null when every runtime has it from the start (CR-107).</summary>
    public NeededModule? Module { get; init; }
}

/// <param name="Package">The runtime.</param>
/// <param name="Name">What the part is called there.</param>
public sealed record NeededModule(PackageId Package, string Name);

/// <param name="Values">What the settings say when this is the one in use.</param>
/// <param name="Unless">Names that put it somewhere else when they say anything.</param>
/// <param name="File">Where it is, relative to the Project.</param>
public sealed record ProjectFileDatabase(IReadOnlyDictionary<string, string> Values, IReadOnlyList<string> Unless, string File);

public enum ProjectSettingsFormat
{
    /// <summary><c>NAME=value</c>, one on each line.</summary>
    Env = 0,

    /// <summary><c>define('NAME', 'value');</c></summary>
    Defines = 1,
}
