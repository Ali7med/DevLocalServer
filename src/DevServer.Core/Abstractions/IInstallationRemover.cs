using DevServer.Core.Domain;
using DevServer.Core.Results;

namespace DevServer.Core.Abstractions;

/// <summary>
/// Deletes what an installation created, and reports what it deliberately did not.
/// </summary>
/// <remarks>
/// <para>
/// Deletion is derived, never declared. The six step kinds of `17` are a closed set and
/// none of them removes anything — deliberately, because a declaration that could name
/// a path to delete would be a delete-anything primitive expressed in JSON. Removal
/// instead acts on the <see cref="InstallationRecord"/>: what this application actually
/// created, on this machine, at the time it ran (§10.4).
/// </para>
/// <para>
/// Declared <c>remove</c> steps still exist and still run first — a vendor installer has
/// its own uninstaller, and running it is the only correct way to undo what it did. This
/// contract covers what is left afterwards.
/// </para>
/// <para>
/// It is a Core abstraction with no file system in its signature because L3 must stay
/// technology-independent (Rule 3). The containment rules below are behaviour the
/// realization owes, and the conformance tests assert them.
/// </para>
/// </remarks>
public interface IInstallationRemover
{
    /// <summary>
    /// Deletes the paths this installation created, retaining anything the removal
    /// policy protects.
    /// </summary>
    /// <remarks>
    /// The realization must never delete a path outside <see cref="InstallationRecord.InstallRoot"/>,
    /// and must never delete anything under <see cref="InstallationRecord.DataDirectory"/>
    /// — including when the data directory sits inside the root (`14` §21, CR-14 rule 3).
    /// A path that fails either test is retained and reported, not skipped in silence.
    /// </remarks>
    Task<RemovalOutcome> DeleteAsync(
        InstallationRecord record,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Whether there is a folder at the place this installation goes. Asked before its files are
    /// written: only a folder an unfinished installation made itself is taken away again.
    /// </summary>
    bool HasRoot(InstallationRecord record);
}

/// <summary>What a removal deleted, what it kept, and why.</summary>
/// <remarks>
/// Retention is part of the result rather than a footnote in the log, because the user
/// who removed a database server and found its data directory still on disk needs to be
/// told that this was a decision. Otherwise they delete it by hand without knowing what
/// it was.
/// </remarks>
public sealed record RemovalOutcome
{
    /// <summary>Paths that were deleted, resolved.</summary>
    public required IReadOnlyList<string> Deleted { get; init; }

    /// <summary>Paths that were kept, each with the reason it was kept.</summary>
    public required IReadOnlyList<RetainedPath> Retained { get; init; }

    /// <summary>Conditions encountered while deleting.</summary>
    public IReadOnlyList<Problem> Problems { get; init; } = [];

    /// <summary>
    /// True when everything in scope was deleted and nothing was left behind.
    /// </summary>
    /// <remarks>
    /// Retaining a data directory makes this false on purpose. Rule 13 requires a
    /// partial outcome to be reported as partial, and a removal that left work on disk
    /// is exactly that — reporting it as success would be the lie the rule forbids.
    /// </remarks>
    public bool IsComplete => Problems.Count == 0 && Retained.Count == 0;
}

/// <summary>One path a removal kept, and the reason.</summary>
public sealed record RetainedPath
{
    public required string Path { get; init; }

    /// <summary>
    /// A stable code, never a sentence — translated at the presentation boundary
    /// (§17.3 rule 5).
    /// </summary>
    public required RetentionReason Reason { get; init; }
}

/// <summary>Why a path survived a removal.</summary>
public enum RetentionReason
{
    /// <summary>
    /// It is, or is inside, the Package's data directory — user work the Package merely
    /// hosted (CR-14 rules 2 and 3).
    /// </summary>
    DataDirectory = 0,

    /// <summary>
    /// The record named a path outside the versioned root. Removal deletes one root and
    /// nothing else, so this is refused rather than honoured — a record that can reach
    /// outside its own root is the one case where trusting the record would be worse
    /// than ignoring it.
    /// </summary>
    OutsideInstallRoot = 1,

    /// <summary>
    /// A directory that still had contents after everything in scope was deleted.
    /// Something survived inside it, so the directory survives too.
    /// </summary>
    NotEmpty = 2,
}
