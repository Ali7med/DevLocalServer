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

    /// <summary>What a copy from a repository needs before it runs, or null when nothing is known about that.</summary>
    public ProjectRestore? Restore
    {
        get => field ?? Create?.Restore;
        init;
    }

    /// <summary>Whether it can be told from its folder what one of this kind still lacks.</summary>
    public bool SaysWhatItNeeds => !IsApp || Restore is not null;

    /// <summary>Whether there is a step that makes the tables of its database.</summary>
    public bool MakesTables => Restore?.Finish.Any(work => work.When == WorkTime.NewDatabase) == true;

    /// <summary>The logs its own code writes.</summary>
    public IReadOnlyList<ProjectLogMark> Logs { get; init; } = [];

    /// <summary>
    /// The commands that can run with it (CR-78). Of several with one identifier the first that fits is used.
    /// </summary>
    public IReadOnlyList<ProjectProcessMark> Processes { get; init; } = [];

    /// <summary>Whether a program of its own answers for it, and a web server only passes on (CR-79).</summary>
    public bool IsApp { get; init; }

    /// <summary>What its commands find in their environment. <c>{port}</c> is that of its own program.</summary>
    public IReadOnlyDictionary<string, string> Environment { get; init; } = new Dictionary<string, string>(StringComparer.Ordinal);
}

/// <param name="File">Where it is in the Project. The name may hold a <c>*</c>, for a set with one file for each day.</param>
/// <param name="Needs">
/// Settings that have to be on before anything is written, all in the Project's own settings file. Empty for one that
/// is always written.
/// </param>
/// <param name="Off">Settings that go with them, and are turned off where the file says nothing about them.</param>
public sealed record ProjectLogMark(string File, IReadOnlyList<string> Needs, IReadOnlyList<string> Off);

/// <summary>A JSON manifest and a package its <c>require</c> section has to name.</summary>
public sealed record RequiredPackage(string File, string Package);
