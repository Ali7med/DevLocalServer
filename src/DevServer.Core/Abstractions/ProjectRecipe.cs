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
}

/// <summary>One piece of work: a program that runs in the folder, or an archive unpacked into it.</summary>
public sealed record ProjectWork
{
    /// <summary>The program's name, found among the Project's own tools. Null for a download.</summary>
    public string? Run { get; init; }

    /// <summary>
    /// Fixed text. Nothing the user typed is ever passed: a program that is a script would read
    /// some characters of it as commands.
    /// </summary>
    public IReadOnlyList<string> Arguments { get; init; } = [];

    public Uri? Download { get; init; }

    /// <summary>Where the provider publishes the SHA-1 of the archive, in hexadecimal.</summary>
    public Uri? Checksum { get; init; }

    /// <summary>How many leading folders of the archive to leave out.</summary>
    public int Strip { get; init; }
}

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
}

public sealed record PackageSettings(
    IReadOnlyList<PackageId> Packages,
    IReadOnlyDictionary<string, string> Values);

public enum ProjectSettingsFormat
{
    /// <summary><c>NAME=value</c>, one on each line.</summary>
    Env = 0,

    /// <summary><c>define('NAME', 'value');</c></summary>
    Defines = 1,
}
