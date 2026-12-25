using DevServer.Core.Results;

namespace DevServer.Core.Abstractions;

/// <summary>
/// Looks at a Project's directory without touching it (`14` §6.1: project inspection is L1).
/// </summary>
/// <remarks>
/// <para>
/// <b>Read-only by capability, not by convention.</b> `04` requires that importing a Project
/// not modify the project files, and this contract is how that requirement is made
/// structural: it is the only contract the Project Manager holds over the user's directory
/// on the registration and identification paths, and there is no member here that could
/// write, create, move or delete anything. A guarantee enforced by the absence of a method
/// survives a refactor; one enforced by everybody remembering does not.
/// </para>
/// <para>
/// Declared in L3 and realized in L1 because <c>DevServer.Core</c> references nothing and
/// has no file system (Rule 3, `14` §3.2). The realization is also what makes the location
/// <em>absolute</em>: resolution happens once, here, so a relative path never reaches the
/// store to be resolved later against whatever the process's current directory happens to
/// be.
/// </para>
/// <para>
/// Failures travel as results (`14` §17.3). A directory that is not there is an ordinary
/// reported condition — the user picked the wrong folder — and not an exception.
/// </para>
/// </remarks>
public interface IProjectInspector
{
    /// <summary>
    /// The folders directly in this one that could be projects, by name. Not those that are hidden, that lead
    /// elsewhere, or that every project has inside it.
    /// </summary>
    Task<IReadOnlyList<string>> FoldersAsync(string fullPath, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<string>>([]);

    /// <summary>The declared commands that fit what is in this folder, one for each identifier (CR-78).</summary>
    Task<IReadOnlyList<ProjectProcessMark>> ProcessesAsync(
        string location,
        ProjectTypeMarks type,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// The first line of the first of these files that the Project has, or null (CR-77). Short files
    /// that hold one word, such as the version it wants.
    /// </summary>
    Task<string?> ReadWordAsync(
        string location,
        IReadOnlyList<string> files,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Resolves a location and reports what is there.
    /// </summary>
    /// <remarks>
    /// Success carries the facts whether or not the directory exists: "it is not there" is
    /// an answer, and the caller decides what to do about it. Failure is reserved for a
    /// location that could not be examined at all — a path the operating system refuses, or
    /// one it will not resolve — because a caller cannot tell the user to pick a different
    /// folder if it cannot tell "this folder is missing" from "this path is not a path".
    /// </remarks>
    Task<OperationResult<ProjectLocation>> InspectAsync(
        string location,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// The first of these kinds the folder has the marks of, or null. A file that cannot be read
    /// is a mark that is not there. Nothing in the folder is run or changed.
    /// </summary>
    Task<ProjectTypeMarks?> RecogniseAsync(
        string fullPath,
        IReadOnlyList<ProjectTypeMarks> types,
        CancellationToken cancellationToken = default);
}

/// <summary>What was found at a location, without altering it.</summary>
public sealed record ProjectLocation
{
    /// <summary>The location, resolved to an absolute normalized path.</summary>
    /// <remarks>
    /// Resolved even when nothing is there, so a reported problem can name the path the
    /// application actually looked at rather than the text the caller typed. The two differ
    /// exactly when the difference matters.
    /// </remarks>
    public required string FullPath { get; init; }

    /// <summary>Whether anything exists at that path.</summary>
    public required bool Exists { get; init; }

    /// <summary>Whether what exists is a directory.</summary>
    /// <remarks>
    /// Kept apart from <see cref="Exists"/> because the two send the user somewhere
    /// different: a path that is not there is mistyped or moved, while a path that is a file
    /// means they picked the application's entry point instead of the folder holding it.
    /// One code for both would describe neither.
    /// </remarks>
    public required bool IsDirectory { get; init; }
}
