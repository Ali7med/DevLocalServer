using DevServer.Core.Results;

namespace DevServer.Core.Abstractions;

/// <summary>
/// Deletes a Project's own files, and only when the user has explicitly asked (`04`).
/// </summary>
/// <remarks>
/// <para>
/// <b>A contract of its own, separate from everything else the Project Manager holds.</b>
/// `04` says removing a Project shall not delete the project files "unless explicitly
/// requested by the user", and slice 3.10 requires approval before any deletion. Both of
/// those are decisions the module makes; this is the one place that can carry them out, and
/// it is deliberately the only capability in the whole module that can destroy anything the
/// user owns. Folding it into <see cref="IProjectStore"/> or
/// <see cref="IProjectInspector"/> would put a delete inside a contract every ordinary
/// operation already holds — after which "removal deletes no user file" would depend on
/// nobody calling the wrong method.
/// </para>
/// <para>
/// It deletes what it is given and decides nothing. Whether deletion was requested, whether
/// it was approved, and which directory is the Project's are the module's business
/// (`14` §5.7: L1 contains no business decisions). What this <em>does</em> own is the
/// refusal to delete something no reasonable Project could be — a drive root, or a path
/// with no parent — because that check has to sit where the deletion happens, next to the
/// only code that could get it wrong.
/// </para>
/// <para>
/// The report distinguishes what went and what did not, per Rule 13: a deletion that
/// removed most of a tree and hit a locked file has to say so, because "removed" and
/// "mostly removed" send the user to two different places.
/// </para>
/// </remarks>
public interface IProjectFileRemover
{
    /// <summary>Deletes a directory and everything under it.</summary>
    /// <remarks>
    /// A directory that is already gone is a success: the postcondition the caller asked for
    /// holds, and a removal that failed because something was already absent is a removal
    /// that cannot be retried (Rule 12).
    /// </remarks>
    Task<ProjectFileRemovalOutcome> DeleteAsync(
        string location,
        CancellationToken cancellationToken = default);
}

/// <summary>What a deletion managed to remove, and what it did not.</summary>
public sealed record ProjectFileRemovalOutcome
{
    /// <summary>True only when nothing is left at the location.</summary>
    public required bool IsComplete { get; init; }

    /// <summary>
    /// What stopped it, when something did.
    /// </summary>
    /// <remarks>
    /// Reported rather than thrown, because a locked file is an environment condition and
    /// not a defect (`14` §17.2 class 1) — the user has an editor open, and the answer is to
    /// close it and try again rather than to see a stack trace.
    /// </remarks>
    public IReadOnlyList<Problem> Problems { get; init; } = [];
}
