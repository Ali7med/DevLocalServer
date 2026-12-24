using DevServer.Core.Abstractions;
using DevServer.Core.Results;

namespace DevServer.Tests.Support;

/// <summary>An in-memory Diagnostics History.</summary>
/// <remarks>
/// <para>
/// Exists so a test of something that <em>records</em> a run can assert what was recorded
/// without a database — the same reason <see cref="FakeOperationHistory"/> exists. What a
/// caller can observe is kept faithful: runs come back newest first, and a repeated run
/// identifier is rejected the way the <c>UNIQUE</c> column rejects it.
/// </para>
/// <para>
/// <see cref="FailWrites"/> is what makes this double worth having. `07` requires the
/// verification run to be reviewable afterwards, and the Repair Manager deliberately
/// treats a lost history row as a logged condition rather than a failed repair — a
/// decision that is unreachable in a test that cannot make the write fail.
/// </para>
/// </remarks>
internal sealed class FakeDiagnosticsHistory : IDiagnosticsHistory
{
    /// <summary>Names this store in a <see cref="Problem"/>, as the real one does.</summary>
    private const string Component = "DiagnosticsHistory";

    private readonly List<DiagnosticRunRecord> _runs = [];

    /// <summary>Everything recorded, in the order it was recorded.</summary>
    public IReadOnlyList<DiagnosticRunRecord> Runs => _runs;

    /// <summary>When true, every write is refused as a real one can be.</summary>
    public bool FailWrites { get; set; }

    /// <summary>The retention the last <see cref="PruneAsync"/> was given.</summary>
    public DiagnosticsRetention? LastRetention { get; private set; }

    public Task<OperationResult> RecordAsync(
        DiagnosticRunRecord run,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(run);

        // As the real one: the write is handed over with this token.
        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled<OperationResult>(cancellationToken);
        }

        if (FailWrites || _runs.Any(r => r.RunId == run.RunId))
        {
            return Task.FromResult(OperationResult.Failure(Problem.Warning(
                ProblemCodes.DiagnosticHistoryWriteFailed,
                component: Component)));
        }

        // Normalized on the way in, because the real store stores UTC text: a test that
        // passed here and then failed on an offset assertion against SQLite would have
        // been misled by its own double.
        _runs.Add(run with
        {
            StartedAt = run.StartedAt.ToUniversalTime(),
            CompletedAt = run.CompletedAt.ToUniversalTime(),
        });

        return Task.FromResult(OperationResult.Success());
    }

    public Task<OperationResult<IReadOnlyList<DiagnosticRunRecord>>> QueryAsync(
        DiagnosticsHistoryQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);

        IEnumerable<DiagnosticRunRecord> matches = _runs;

        if (query.Since is { } since)
        {
            matches = matches.Where(r => r.StartedAt >= since);
        }

        // Reversed before the sort so ties break on insertion order, newest first, the way
        // the real store's ORDER BY does. OrderByDescending is stable, so without this two
        // runs sharing an instant would come back in the wrong order.
        matches = matches.Reverse().OrderByDescending(r => r.StartedAt);

        if (query.Take is { } take && take > 0)
        {
            matches = matches.Take(take);
        }

        return Task.FromResult(
            OperationResult<IReadOnlyList<DiagnosticRunRecord>>.Success([.. matches]));
    }

    public Task<OperationResult<int>> CountAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(OperationResult<int>.Success(_runs.Count));

    public Task<OperationResult<int>> PruneAsync(
        DiagnosticsRetention retention,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(retention);

        LastRetention = retention;

        var doomed = new List<DiagnosticRunRecord>();

        if (retention.MaximumAge is { } age && _runs.Count > 0)
        {
            // Measured from the newest recorded run, not from the wall clock, for the
            // reason the real store gives: a machine whose clock jumped forward would
            // otherwise delete the history the user needs to work out what happened.
            var oldest = _runs.Max(r => r.StartedAt) - age;
            doomed.AddRange(_runs.Where(r => r.StartedAt < oldest));
        }

        if (retention.MaximumRuns is { } maximum)
        {
            doomed.AddRange(_runs
                .OrderByDescending(r => r.StartedAt)
                .Skip(Math.Max(0, maximum))
                .Where(r => !doomed.Contains(r)));
        }

        foreach (var run in doomed)
        {
            _runs.Remove(run);
        }

        return Task.FromResult(OperationResult<int>.Success(doomed.Count));
    }
}
