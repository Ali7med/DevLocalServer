using DevServer.Core.Domain;
using DevServer.Core.Results;

namespace DevServer.Core.Abstractions;

/// <summary>The kinds of Project this application recognises, as shipped data (CR-26).</summary>
/// <remarks>
/// Which file proves which kind is knowledge about tools, so it is not in the Core (Rule 3) and
/// adding a kind changes no code.
/// </remarks>
public interface IProjectTypeSource
{
    /// <summary>In the order they are tried. The first that fits is the answer.</summary>
    Task<OperationResult<IReadOnlyList<ProjectTypeMarks>>> ReadAsync(CancellationToken cancellationToken = default);
}

/// <summary>What a Project's folder contains when it is of one kind. Every condition given has to hold.</summary>
public sealed record ProjectTypeMarks
{
    public required ProjectType Type { get; init; }

    /// <summary>What people call it.</summary>
    public required string Name { get; init; }

    /// <summary>Files that must all be there, relative to the Project.</summary>
    public IReadOnlyList<string> All { get; init; } = [];

    /// <summary>Files of which one must be there. Empty asks for none.</summary>
    public IReadOnlyList<string> Any { get; init; } = [];

    /// <summary>A manifest that must name a package among the ones it requires, or null.</summary>
    public RequiredPackage? Requires { get; init; }

    /// <summary>
    /// What such a Project cannot run without (CR-57). Each entry is one need, met by any one of
    /// its Packages, the preferred first.
    /// </summary>
    public IReadOnlyList<IReadOnlyList<PackageId>> Needs { get; init; } = [];

    /// <summary>What it is given as well when installed. Each entry reads like one of <see cref="Needs"/>.</summary>
    public IReadOnlyList<IReadOnlyList<PackageId>> Uses { get; init; } = [];

    /// <summary>Where this kind keeps its address and its database, or null when it has no such file.</summary>
    public ProjectSettingsFile? Settings { get; init; }

    /// <summary>How a new one is made, or null when the application makes none of this kind.</summary>
    public ProjectRecipe? Create { get; init; }

    /// <summary>
    /// The commands that can run with it (CR-78). Of several with one identifier the first that fits is used.
    /// </summary>
    public IReadOnlyList<ProjectProcessMark> Processes { get; init; } = [];

    /// <summary>Whether a program of its own answers for it, and a web server only passes on (CR-79).</summary>
    public bool IsApp { get; init; }

    /// <summary>What its commands find in their environment. <c>{port}</c> is that of its own program.</summary>
    public IReadOnlyDictionary<string, string> Environment { get; init; } = new Dictionary<string, string>(StringComparer.Ordinal);
}

/// <summary>A JSON manifest and a package its <c>require</c> section has to name.</summary>
public sealed record RequiredPackage(string File, string Package);
