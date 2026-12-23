using DevServer.Core.Domain;

namespace DevServer.Core.Abstractions;

/// <summary>Reads which modules a Package has out of the catalog (CR-62).</summary>
public interface IDeclaredModuleSource
{
    /// <summary>Null for a Package that has none.</summary>
    DeclaredModules? Modules(InstallationRecord record);
}

/// <summary>Where the modules of one installation are, and how to recognise them.</summary>
public sealed record DeclaredModules
{
    /// <summary>The configuration value that holds the names that are on.</summary>
    public required string Value { get; init; }

    public required string Folder { get; init; }

    public required string Prefix { get; init; }

    public required string Suffix { get; init; }

    /// <summary>The settings that turn one on, as the settings file spells them.</summary>
    public required IReadOnlyList<string> Settings { get; init; }

    public string? SettingsFile { get; init; }

    public IReadOnlyList<string> Hidden { get; init; } = [];

    public IReadOnlyList<DeclaredAddition> Additions { get; init; } = [];
}

/// <summary>A module this application can download.</summary>
/// <param name="Name">Its name among the modules.</param>
/// <param name="Title">What it is called.</param>
/// <param name="Version">The newest one for this installation, or null when there is none for it.</param>
public sealed record DeclaredAddition(string Name, string Title, string? Version, bool IsPersonal = false);

/// <summary>Reads the modules an installation really has (CR-62).</summary>
public interface IPackageModules
{
    /// <summary>Null for a Package that has none.</summary>
    Task<PackageModules?> ReadAsync(InstallationRecord record, CancellationToken cancellationToken = default);
}

/// <summary>The modules of one installation.</summary>
/// <param name="Value">The configuration value that holds the names that are on.</param>
/// <param name="Modules">In alphabetical order.</param>
public sealed record PackageModules(string Value, IReadOnlyList<PackageModule> Modules);

/// <summary>One module of one installation.</summary>
public sealed record PackageModule
{
    public required string Name { get; init; }

    /// <summary>Whether its file is there.</summary>
    public required bool IsPresent { get; init; }

    /// <summary>
    /// Whether the user turned it on in their own part of the settings file, which no switch
    /// here may contradict.
    /// </summary>
    public bool IsSetByUser { get; init; }

    /// <summary>Set for one that is downloaded and did not come with the Package.</summary>
    public DeclaredAddition? Addition { get; init; }

    /// <summary>The version that is there, for one that was downloaded.</summary>
    public string? Version { get; init; }
}

/// <summary>A list of module names, as a configuration value holds it.</summary>
public static class ModuleList
{
    /// <summary>Written when every one is off. An empty value would read as "not decided".</summary>
    public const string None = "none";

    public static IReadOnlyList<string> Parse(string? value) =>
        [.. (value ?? string.Empty)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(name => name != None && IsName(name))
            .Distinct(StringComparer.OrdinalIgnoreCase)];

    public static string Format(IEnumerable<string> names) =>
        string.Join(',', names) is { Length: > 0 } text ? text : None;

    /// <summary>A name becomes a line in a settings file, so it is a word and nothing else.</summary>
    public static bool IsName(string name) =>
        name.Length > 0 && name.All(character => char.IsAsciiLetterOrDigit(character) || character == '_');
}
