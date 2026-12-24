using DevServer.Core.Results;

namespace DevServer.Core.Abstractions;

/// <summary>
/// Moves a Project's own files to the Recycle Bin, and only when the user has explicitly asked (`04`).
/// </summary>
/// <remarks>
/// <para>
/// <b>A contract of its own, separate from everything else the Project Manager holds.</b>
/// `04` says removing a Project shall not delete the project files "unless explicitly
/// requested by the user", and slice 3.10 requires approval before that. Both of those are
/// decisions the module makes; this is the one place that can carry them out, and it is
/// deliberately the only capability in the whole module that can take away anything the user
/// owns. Folding it into <see cref="IProjectStore"/> or <see cref="IProjectInspector"/> would
/// put that inside a contract every ordinary operation already holds.
/// </para>
/// <para>
/// It moves what it is given and decides nothing (`14` §5.7). What it <em>does</em> own is the
/// refusal of something no reasonable Project could be, a drive root or a path with no parent,
/// because that check has to sit next to the only code that could get it wrong.
/// </para>
/// </remarks>
public interface IProjectFileRemover
{
    /// <summary>Moves a folder and everything under it to the Recycle Bin, or leaves it where it is.</summary>
    /// <remarks>
    /// A folder that is already gone is a success: a removal that failed because something was
    /// already absent is a removal that cannot be retried (Rule 12).
    /// </remarks>
    Task<ProjectFileRemovalOutcome> RecycleAsync(string location, CancellationToken cancellationToken = default);
}

/// <summary>What became of the files.</summary>
public sealed record ProjectFileRemovalOutcome
{
    /// <summary>True only when nothing is left at the location.</summary>
    public required bool IsComplete { get; init; }

    /// <summary>What stopped it, when something did. Reported rather than thrown (`14` §17.2 class 1).</summary>
    public IReadOnlyList<Problem> Problems { get; init; } = [];
}
