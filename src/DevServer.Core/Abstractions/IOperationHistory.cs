using DevServer.Core.Domain;
using DevServer.Core.Results;

namespace DevServer.Core.Abstractions;

/// <summary>
/// The record of every state transition this application performed on this machine.
/// </summary>
/// <remarks>
/// <para>
/// Distinct from the diagnostic log, and deliberately so (14-SOLUTION_ARCHITECTURE.md
/// §21, CR-12). The log is written for whoever is diagnosing a defect; this is written
/// for the user, and for the application itself on the next start. That difference
/// decides three things that a shared mechanism could not satisfy at once:
/// </para>
/// <list type="number">
///   <item>
///     A missing log line costs a clue; a missing entry here costs the answer to "what
///     did this application do to my machine, and did it finish". So a write that fails
///     is reported as an operation failure — which is why every member returns
///     <see cref="OperationResult"/> and why a caller must not ignore it. A log write
///     that fails is not a failure, and must never be.
///   </item>
///   <item>
///     The log may change format between builds. This is queried by the application, so
///     its shape is a contract.
///   </item>
///   <item>
///     Logging may be turned down to warnings without losing a capability. This may not
///     be turned down at all — it <em>is</em> the capability.
///   </item>
/// </list>
/// <para>
/// Declared in the Core so the modules that record into it stay free of storage
/// (Rule 3). Nothing here names a database, a file or a query language.
/// </para>
/// </remarks>
public interface IOperationHistory
{
    /// <summary>Records one completed operation attempt.</summary>
    /// <remarks>
    /// One entry per attempt, never per step. An <see cref="OperationHistoryEntry.OperationId"/>
    /// that has already been recorded is rejected rather than merged: two rows for one
    /// attempt would make "how many times did this run" unanswerable, which is the
    /// question the history exists to answer.
    /// </remarks>
    Task<OperationResult> RecordAsync(
        OperationHistoryEntry entry,
        CancellationToken cancellationToken = default);

    /// <summary>Reads entries matching a filter, newest first.</summary>
    Task<OperationResult<IReadOnlyList<OperationHistoryEntry>>> QueryAsync(
        OperationHistoryQuery query,
        CancellationToken cancellationToken = default);

    /// <summary>How many entries the history currently holds, across all Packages.</summary>
    /// <remarks>
    /// Exposed because the retention bound is application-wide (CR-12), so the only
    /// number that can decide whether pruning is due is the total.
    /// </remarks>
    Task<OperationResult<int>> CountAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Enforces the retention bound, dropping the oldest entries first.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Called at startup, never from a write. A write path that also deletes is a write
    /// path that can fail while deleting — and the operation reported as failed would
    /// then be the one the user just asked for, for a reason that had nothing to do with
    /// it (CR-12).
    /// </para>
    /// <para>
    /// The exemptions travel in <paramref name="retention"/> rather than being looked up
    /// here, because this contract cannot ask what a restore point is or what is
    /// installed without depending on the modules that own those answers.
    /// </para>
    /// </remarks>
    /// <returns>How many entries were removed.</returns>
    Task<OperationResult<int>> PruneAsync(
        OperationHistoryRetention retention,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// One operation attempt: what was asked for, what came of it, and how far it got.
/// </summary>
/// <remarks>
/// The field set is the one CR-12 fixes. It is one row per <em>attempt</em>, not per
/// step: a per-step history would grow without bound in proportion to declaration size
/// rather than to use, and the retention bound would then mean something different for
/// every Package.
/// </remarks>
public sealed record OperationHistoryEntry
{
    /// <summary>The attempt's identity, assigned by whoever started it.</summary>
    /// <remarks>
    /// Carried rather than generated here so the same identifier can appear in the log,
    /// which is what lets a history entry and the diagnostic lines behind it be brought
    /// together after the fact — the one thing the two records must share.
    /// </remarks>
    public required Guid OperationId { get; init; }

    /// <summary>When the attempt began. Stored and returned in UTC.</summary>
    /// <remarks>
    /// UTC because a history read in one time zone and written in another must still
    /// order correctly, and because a machine that moves across a daylight-saving
    /// boundary would otherwise produce entries that appear to run backwards.
    /// </remarks>
    public required DateTimeOffset StartedAt { get; init; }

    /// <summary>When the attempt ended, however it ended. Stored and returned in UTC.</summary>
    /// <remarks>
    /// Always known, because an entry is written once, when the attempt is over. An
    /// attempt that is still running has no entry — a partly written row would be
    /// indistinguishable from an attempt that ended without saying so.
    /// </remarks>
    public required DateTimeOffset CompletedAt { get; init; }

    /// <summary>The Package the attempt concerned.</summary>
    public required PackageId PackageId { get; init; }

    /// <summary>The version the attempt concerned, when it concerned one.</summary>
    public string? Version { get; init; }

    /// <summary>The declared operation: install, update, repair or remove.</summary>
    /// <remarks>
    /// A string, not an enum, for the same reason
    /// <see cref="Modules.PackageManager.PackageOperationRequest.Operation"/> is one:
    /// the set of operations is declared data, and turning it into code would make
    /// adding one a code change (14-SOLUTION_ARCHITECTURE.md §2.2).
    /// </remarks>
    public required string Operation { get; init; }

    /// <summary>What came of the attempt.</summary>
    public required OperationOutcome Outcome { get; init; }

    /// <summary>
    /// The stable code for the condition that decided the outcome, or null when nothing
    /// was reported.
    /// </summary>
    /// <remarks>
    /// A code and never a sentence (14-SOLUTION_ARCHITECTURE.md §17.3 rule 5). That is
    /// what lets an entry written while the application was in one language be read
    /// after the user switches to the other — a sentence stored here would freeze the
    /// history in whichever language happened to be active.
    /// </remarks>
    public string? ProblemCode { get; init; }

    /// <summary>The revision of the declaration in force when the attempt ran.</summary>
    /// <remarks>
    /// Kept so a later reader can tell that the declaration has changed since, and
    /// report that rather than assume the entry describes today's layout — the same
    /// reason <see cref="Domain.InstallationRecord.DeclarationRevision"/> exists.
    /// Null when the attempt never got as far as reading a declaration.
    /// </remarks>
    public string? DeclarationRevision { get; init; }

    /// <summary>The restore point this attempt captured, when it captured one.</summary>
    /// <remarks>
    /// Null for install, which captures none (CR-23). While the referenced point is
    /// still live this entry is exempt from pruning, because a point whose entry has
    /// been pruned is a point nobody can explain.
    /// </remarks>
    public RestorePointId? RestorePointId { get; init; }

    /// <summary>How many steps completed.</summary>
    /// <remarks>
    /// Stored because Rule 13's partial-completion report has to outlive the process
    /// that produced it. A partial state the user only learns about in a dialog they
    /// have already dismissed is not a report.
    /// </remarks>
    public required int StepsCompleted { get; init; }

    /// <summary>How many steps the attempt set out to run.</summary>
    public required int StepsTotal { get; init; }
}

/// <summary>
/// What came of an operation attempt.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="Declined"/> and <see cref="Refused"/> are deliberately separate (CR-12).
/// Declined is the user answering no; refused is the application declining to run at
/// all. Conflating them would make an application that protected the user
/// indistinguishable from a user who changed their mind — and the second needs no
/// investigation while the first does.
/// </para>
/// <para>
/// This is not <see cref="OperationStatus"/> and must not be replaced by it. That type
/// describes a result travelling between layers, and carries <c>Cancelled</c>, which is
/// not an outcome the history records; this one describes an attempt that has already
/// finished and carries the two refusal cases, which a return value has no reason to
/// distinguish.
/// </para>
/// </remarks>
public enum OperationOutcome
{
    /// <summary>Everything the attempt set out to do was done.</summary>
    Succeeded = 0,

    /// <summary>Some steps completed and some did not. Rule 13: never silent.</summary>
    PartiallyCompleted = 1,

    /// <summary>The attempt did not complete. Nothing was left half-applied.</summary>
    Failed = 2,

    /// <summary>The user answered no, or stopped it before it had changed anything.</summary>
    Declined = 3,

    /// <summary>The application declined to run the attempt at all.</summary>
    Refused = 4,
}

/// <summary>
/// A filter over the history. Every property left null matches everything.
/// </summary>
/// <remarks>
/// A type rather than a parameter list, so that adding a dimension later does not change
/// the contract's signature and break every caller that had no opinion about it.
/// </remarks>
public sealed record OperationHistoryQuery
{
    /// <summary>Restrict to one Package.</summary>
    public PackageId? PackageId { get; init; }

    /// <summary>Restrict to one outcome — "show me what failed" is the common read.</summary>
    public OperationOutcome? Outcome { get; init; }

    /// <summary>At most this many entries, newest first. Null means all of them.</summary>
    public int? Limit { get; init; }
}

/// <summary>
/// The retention bound and the entries exempt from it.
/// </summary>
/// <remarks>
/// <para>
/// Retention is <em>by count, not by age</em> (CR-12). A machine used twice a year would
/// lose its whole history under a ninety-day rule while a machine used daily would keep
/// a week of it. The bound has to track the thing that actually grows, and what grows is
/// entries.
/// </para>
/// <para>
/// The two exemptions are not general policy; each one exists because pruning it breaks
/// something specific, named on the property.
/// </para>
/// </remarks>
public sealed record OperationHistoryRetention
{
    /// <summary>The bound CR-12 fixes: 1000 entries, application-wide.</summary>
    public const int DefaultMaximumEntries = 1000;

    /// <summary>How many entries may remain once pruning has run.</summary>
    public int MaximumEntries { get; init; } = DefaultMaximumEntries;

    /// <summary>
    /// Restore points that still exist. An entry naming one of these is never pruned.
    /// </summary>
    /// <remarks>
    /// Pruning it would leave a restore point the user can be offered but that nothing
    /// can explain: no operation, no Package, no time.
    /// </remarks>
    public IReadOnlyCollection<RestorePointId> LiveRestorePointIds { get; init; } = [];

    /// <summary>
    /// Packages still installed. The most recent entry for each is never pruned.
    /// </summary>
    /// <remarks>
    /// That entry is the record of how the thing currently on disk got there. Pruning it
    /// leaves an installed Package whose arrival the application cannot account for.
    /// </remarks>
    public IReadOnlyCollection<PackageId> InstalledPackageIds { get; init; } = [];
}
