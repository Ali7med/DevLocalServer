using DevServer.Core.Domain;
using DevServer.Core.Results;

namespace DevServer.Core.Abstractions;

/// <summary>The logs a Project's own code writes, which no server knows of.</summary>
public interface IProjectLogs
{
    /// <summary>
    /// Its logs, the one written to last first. A kind that writes some is listed with them before there is any
    /// file. Of a set with a file for each day only the newest is.
    /// </summary>
    Task<IReadOnlyList<ProjectLog>> OfAsync(Project project, CancellationToken cancellationToken = default);

    /// <summary>
    /// Turns on what the Project's log waits for, in the Project's own settings file. Nothing else in it changes,
    /// and a file that does it in a way of its own is left as it is.
    /// </summary>
    Task<OperationResult> TurnOnAsync(Project project, CancellationToken cancellationToken = default);
}

public sealed record ProjectLog
{
    /// <summary>Where it is in the Project, as <c>storage/logs/laravel.log</c>. Only the folder while there is no file.</summary>
    public required string Name { get; init; }

    /// <summary>The same for every file of one set.</summary>
    public required string Set { get; init; }

    /// <summary>The whole path of the file, or of the folder it will be in.</summary>
    public required string Path { get; init; }

    public ProjectLogState State { get; init; }

    /// <summary>What has to be on before anything is written, and is not.</summary>
    public IReadOnlyList<string> Off { get; init; } = [];

    /// <summary>The file those are set in.</summary>
    public string? SetIn { get; init; }

    public bool IsThere => State == ProjectLogState.There;

    /// <summary>Compared by what is in it, so that a list that was read again is known to be the same.</summary>
    public bool Equals(ProjectLog? other) =>
        other is not null && (Name, Set, Path, State, SetIn) == (other.Name, other.Set, other.Path, other.State, other.SetIn) && Off.SequenceEqual(other.Off);

    public override int GetHashCode() => HashCode.Combine(Path, State);
}

public enum ProjectLogState
{
    There = 0,

    /// <summary>Nothing was written yet. The file comes with the first entry.</summary>
    NotYet = 1,

    /// <summary>The Project's settings keep it from being written.</summary>
    Off = 2,
}

/// <summary>Finds a Project's logs on disk, and the switches they wait for. Never leaves the Project's folder.</summary>
public interface IProjectLogFiles
{
    /// <summary>
    /// The newest file of each set, newest first. What a link leads to outside the folder is not there: the files
    /// of a Project may come from anybody.
    /// </summary>
    /// <param name="pattern">Relative to the folder. The name of the file may hold a <c>*</c>.</param>
    Task<IReadOnlyList<ProjectLogFile>> FindAsync(string folder, string pattern, CancellationToken cancellationToken = default);

    /// <summary>Which of these are on. Null when the file is not there or cannot be read.</summary>
    Task<IReadOnlyDictionary<string, bool>?> SwitchesAsync(
        string folder, string file, IReadOnlyList<string> names, CancellationToken cancellationToken = default);

    /// <param name="on">Turned on.</param>
    /// <param name="off">Turned off where the first of the others was off before and the file says nothing about them.</param>
    Task<OperationResult> SwitchAsync(
        string folder, string file, IReadOnlyList<string> on, IReadOnlyList<string> off, CancellationToken cancellationToken = default);
}

/// <param name="Name">Relative to the Project's folder, with <c>/</c>.</param>
/// <param name="Set">The name without its date.</param>
public sealed record ProjectLogFile(string Name, string Set, string Path);
