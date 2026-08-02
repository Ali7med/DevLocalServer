using DevServer.Core.Modules.HealthManager;
using DevServer.Core.Results;

namespace DevServer.Core.Abstractions;

/// <summary>
/// Diagnostics History: what each run found, reviewable after the fact.
/// </summary>
/// <remarks>
/// <para>
/// `10-TECHNOLOGY_STACK.md` assigns Diagnostics History to SQLite. It is queryable
/// operational data, kept apart from the log for the reason CR-12 settles for Operation
/// History: the log is diagnostic output for a developer reading a file, and this is a
/// record the application answers questions about.
/// </para>
/// <para>
/// A run is stored whole — findings <em>and</em> the categories that were not assessed.
/// Storing only the findings would make every historical run read as a complete
/// examination, and the two runs a developer most needs to compare are the one before a
/// repair and the one after it.
/// </para>
/// </remarks>
public interface IDiagnosticsHistory
{
    /// <summary>Records one completed run.</summary>
    /// <remarks>
    /// Never throws for an expected condition. A history write that failed must not lose
    /// the run the user is looking at, so the failure is a value the caller reports
    /// alongside the findings rather than an exception that replaces them.
    /// </remarks>
    Task<OperationResult> RecordAsync(
        DiagnosticRunRecord run,
        CancellationToken cancellationToken = default);

    /// <summary>Reads recorded runs, newest first.</summary>
    Task<OperationResult<IReadOnlyList<DiagnosticRunRecord>>> QueryAsync(
        DiagnosticsHistoryQuery query,
        CancellationToken cancellationToken = default);

    /// <summary>How many runs are recorded.</summary>
    Task<OperationResult<int>> CountAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Removes runs beyond the retention, oldest first.
    /// </summary>
    /// <remarks>
    /// <para>
    /// History that grows without bound is a defect (`14` §16.3 rule 4). Pruning happens
    /// at startup, away from any write: a write path that also deletes can fail while
    /// deleting, and the run reported as unrecorded would then be the one the user just
    /// asked for, for a reason that had nothing to do with it.
    /// </para>
    /// <para>
    /// The startup caller passes <see cref="DiagnosticsRetention.Default"/>. Any other
    /// retention is a caller asking for something narrower on purpose, and the bound this
    /// application actually applies is the one named there — not one composed here.
    /// </para>
    /// </remarks>
    Task<OperationResult<int>> PruneAsync(
        DiagnosticsRetention retention,
        CancellationToken cancellationToken = default);
}

/// <summary>One completed diagnostic run, as it is stored.</summary>
public sealed record DiagnosticRunRecord
{
    /// <summary>The run's identity, assigned by the caller.</summary>
    /// <remarks>
    /// Assigned rather than generated on write so the log lines produced while the run
    /// executed and the single row written when it ended can be brought back together.
    /// </remarks>
    public required Guid RunId { get; init; }

    public required DateTimeOffset StartedAt { get; init; }

    public required DateTimeOffset CompletedAt { get; init; }

    public required IReadOnlyList<DiagnosticFinding> Findings { get; init; }

    /// <summary>Categories that did not run, and why.</summary>
    public required IReadOnlyList<UnassessedCategory> NotAssessed { get; init; }

    /// <summary>Builds a record from a report the Health Manager produced.</summary>
    public static DiagnosticRunRecord From(Guid runId, DiagnosticReport report)
    {
        ArgumentNullException.ThrowIfNull(report);

        return new DiagnosticRunRecord
        {
            RunId = runId,
            StartedAt = report.StartedAt,
            CompletedAt = report.CompletedAt,
            Findings = report.Findings,
            NotAssessed = report.NotAssessed,
        };
    }
}

/// <summary>Which recorded runs to read.</summary>
public sealed record DiagnosticsHistoryQuery
{
    /// <summary>Only runs that started at or after this instant.</summary>
    public DateTimeOffset? Since { get; init; }

    /// <summary>At most this many, newest first.</summary>
    public int? Take { get; init; }
}

/// <summary>How much history is kept.</summary>
/// <remarks>
/// Both bounds apply, and whichever removes more wins. A count alone lets a machine that
/// is diagnosed rarely keep runs from years ago; an age alone lets a machine diagnosed
/// hourly accumulate thousands inside the window.
/// </remarks>
public sealed record DiagnosticsRetention
{
    /// <summary>
    /// The bound startup applies: 1000 runs — the number CR-12 already fixed for history.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Taken from the answered request rather than chosen afresh, and that is the whole
    /// justification. `14` §16.5 raises CR-12 over "what retention applies to the history
    /// data" in a paragraph that names Diagnostics History alongside Operation History,
    /// and `14` §21 answers it: bounded <em>by count</em>, at most 1000 records
    /// application-wide, pruned oldest-first at startup. Inventing a second number here
    /// would answer an answered question twice, and the two answers would drift the first
    /// time either was revisited (Rule 10 — nothing is assumed that a document settles).
    /// </para>
    /// <para>
    /// <b>What the bound costs.</b> `07` makes this record the thing a user reads to
    /// compare a machine before a repair with the same machine after it, so the run that
    /// matters most is often an old one. At 1000 runs a "before" run survives a thousand
    /// later runs — beyond the reach of any hand-run diagnosis, but not beyond a machine
    /// that diagnoses itself on a timer, where the oldest comparison point is what goes.
    /// That is the price, and it is paid in the direction `14` §16.3 rule 4 requires: the
    /// alternative to a bound is not "keep everything" but "grow until the disk decides",
    /// which loses the same record later and without saying so.
    /// </para>
    /// </remarks>
    public const int DefaultMaximumRuns = 1000;

    /// <summary>The most runs to keep. Null leaves the count unbounded.</summary>
    public int? MaximumRuns { get; init; }

    /// <summary>The oldest run to keep. Null leaves the age unbounded.</summary>
    public TimeSpan? MaximumAge { get; init; }

    /// <summary>
    /// The retention startup enforces, and the only bound this application applies to the
    /// diagnostics record.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A named shape rather than a number written at the call site, so the bound lives
    /// with the record it bounds. A composition root carrying its own copy would be a
    /// second place for it to be wrong, and the second place is the one nobody reads.
    /// </para>
    /// <para>
    /// <see cref="MaximumAge"/> is deliberately left null. CR-12 rejects age for history
    /// outright — a machine used twice a year would lose its whole history under a
    /// ninety-day rule — and diagnostics makes that argument stronger rather than weaker.
    /// The run a user needs is the one taken before a repair; a user who came back to
    /// that repair a month later would find an age rule had already deleted it while the
    /// count bound was nowhere near reached. A prune that removes more than the bound
    /// requires is worse than no prune at all, because the record it removed is exactly
    /// the one the record exists to keep.
    /// </para>
    /// </remarks>
    public static DiagnosticsRetention Default => new() { MaximumRuns = DefaultMaximumRuns };

    /// <summary>Nothing is removed. The shape a caller passes to keep everything.</summary>
    public static DiagnosticsRetention Unbounded => new();
}
