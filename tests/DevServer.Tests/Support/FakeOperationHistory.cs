using DevServer.Core.Abstractions;
using DevServer.Core.Results;

namespace DevServer.Tests.Support;

/// <summary>An in-memory Operation History.</summary>
/// <remarks>
/// <para>
/// Exists so that a test of something that <em>records</em> can assert what was recorded
/// without a database. It is deliberately faithful about the two things a caller can
/// observe: entries come back newest first, and a repeated operation identifier is
/// rejected.
/// </para>
/// <para>
/// <see cref="FailWrites"/> is the reason this fake is worth having at all. CR-12 makes a
/// failed history write an operation failure, and that path is unreachable in a test that
/// cannot make the write fail — so it would go unverified in every module that depends on
/// it.
/// </para>
/// </remarks>
internal sealed class FakeOperationHistory : IOperationHistory
{
    private readonly List<OperationHistoryEntry> _entries = [];

    /// <summary>Everything recorded, in the order it was recorded.</summary>
    public IReadOnlyList<OperationHistoryEntry> Entries => _entries;

    /// <summary>When true, every write is refused as CR-12 requires a real one to be.</summary>
    public bool FailWrites { get; set; }

    /// <summary>The retention settings the last <see cref="PruneAsync"/> was given.</summary>
    /// <remarks>
    /// Captured so a startup test can assert that pruning ran with the exemptions, rather
    /// than merely that it ran.
    /// </remarks>
    public OperationHistoryRetention? LastRetention { get; private set; }

    public Task<OperationResult> RecordAsync(
        OperationHistoryEntry entry,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entry);

        // The real one hands the write to another thread with this token, so a cancelled one throws
        // and records nothing.
        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled<OperationResult>(cancellationToken);
        }

        if (FailWrites)
        {
            return Task.FromResult(OperationResult.Failure(
                Problem.Error(ProblemCodes.HistoryWriteFailed, component: "OperationHistory")));
        }

        if (_entries.Any(e => e.OperationId == entry.OperationId))
        {
            return Task.FromResult(OperationResult.Failure(
                Problem.Error(ProblemCodes.HistoryWriteFailed, component: "OperationHistory")));
        }

        // Normalized on the way in, because the real store does: a test that passed
        // against this fake and then failed on a UTC assertion would have been misled by
        // its own double.
        _entries.Add(entry with
        {
            StartedAt = entry.StartedAt.ToUniversalTime(),
            CompletedAt = entry.CompletedAt.ToUniversalTime(),
        });

        return Task.FromResult(OperationResult.Success());
    }

    public Task<OperationResult<IReadOnlyList<OperationHistoryEntry>>> QueryAsync(
        OperationHistoryQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);

        IEnumerable<OperationHistoryEntry> matches = _entries;

        if (query.PackageId is { } packageId)
        {
            matches = matches.Where(e => e.PackageId == packageId);
        }

        if (query.Outcome is { } outcome)
        {
            matches = matches.Where(e => e.Outcome == outcome);
        }

        // Reversed before the sort so ties break on insertion order, newest first, the way
        // the real store's ORDER BY does. OrderByDescending is stable, so without this two
        // entries sharing an instant would come back in the wrong order.
        matches = matches.Reverse().OrderByDescending(e => e.StartedAt);

        if (query.Limit is { } limit && limit > 0)
        {
            matches = matches.Take(limit);
        }

        return Task.FromResult(
            OperationResult<IReadOnlyList<OperationHistoryEntry>>.Success([.. matches]));
    }

    public Task<OperationResult<int>> CountAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(OperationResult<int>.Success(_entries.Count));

    public Task<OperationResult<int>> PruneAsync(
        OperationHistoryRetention retention,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(retention);

        LastRetention = retention;

        var surplus = _entries.Count - Math.Max(0, retention.MaximumEntries);

        if (surplus <= 0)
        {
            return Task.FromResult(OperationResult<int>.Success(0));
        }

        var livePoints = retention.LiveRestorePointIds.ToHashSet();
        var installed = new HashSet<string>(
            retention.InstalledPackageIds.Select(id => id.Value),
            StringComparer.Ordinal);

        var oldestFirst = _entries.OrderBy(e => e.StartedAt).ToList();

        var newestPerInstalled = oldestFirst
            .Where(e => installed.Contains(e.PackageId.Value))
            .GroupBy(e => e.PackageId.Value, StringComparer.Ordinal)
            .Select(group => group.Last())
            .ToHashSet();

        var doomed = oldestFirst
            .Where(e => !newestPerInstalled.Contains(e))
            .Where(e => e.RestorePointId is null || !livePoints.Contains(e.RestorePointId.Value))
            .Take(surplus)
            .ToList();

        foreach (var entry in doomed)
        {
            _entries.Remove(entry);
        }

        return Task.FromResult(OperationResult<int>.Success(doomed.Count));
    }
}
