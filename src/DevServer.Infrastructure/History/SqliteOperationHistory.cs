using System.Globalization;
using System.Text;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Results;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;

namespace DevServer.Infrastructure.History;

/// <summary>
/// Operation History on the operational store (10-TECHNOLOGY_STACK.md: SQLite).
/// </summary>
/// <remarks>
/// <para>
/// The table lives in the same database as the rest of the operational data and is
/// created by the migration list, not by this type. A store that creates its own table
/// on first use has two schema authorities, and the one that runs second wins by
/// accident (14-SOLUTION_ARCHITECTURE.md §10.6).
/// </para>
/// <para>
/// Nothing here throws for an expected condition. CR-12 makes a failed history write an
/// operation failure, and a failure the caller is required to react to has to be a value
/// it can inspect rather than an exception it may not catch
/// (14-SOLUTION_ARCHITECTURE.md §17.3).
/// </para>
/// <para>
/// Like <see cref="Storage.SqliteOperationalStore"/> this type holds no open connection:
/// connections are pooled by the provider, so open-use-dispose per operation is correct,
/// and a long-lived connection would serialize every caller through one handle and hold
/// a write lock across idle time.
/// </para>
/// </remarks>
internal sealed class SqliteOperationHistory : IOperationHistory
{
    /// <summary>Names this store in a <see cref="Problem"/>; never a file path.</summary>
    /// <remarks>
    /// 11-NON_FUNCTIONAL_REQUIREMENTS.md forbids surfacing internals, and a component
    /// that reads as a location invites exactly that.
    /// </remarks>
    private const string Component = "OperationHistory";

    /// <summary>
    /// ISO-8601, always UTC, always seven fractional digits.
    /// </summary>
    /// <remarks>
    /// Fixed width matters: a format that drops trailing zeros would sort
    /// "…:00.1Z" after "…:00.05Z", and pruning oldest-first is an ordering over this
    /// text.
    /// </remarks>
    private const string TimestampFormat = "yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'";

    /// <summary>
    /// How many identifiers go into one <c>DELETE … IN (…)</c>.
    /// </summary>
    /// <remarks>
    /// Bounded because SQLite caps the parameters a single statement may carry, and a
    /// prune that has been deferred across several runs can exceed any single-statement
    /// limit.
    /// </remarks>
    private const int DeleteBatchSize = 128;

    private const string SelectColumns =
        """
        SELECT OperationId, StartedAt, CompletedAt, PackageId, Version, Operation,
               Outcome, ProblemCode, DeclarationRevision, RestorePointId,
               StepsCompleted, StepsTotal
        FROM OperationHistory
        """;

    private readonly IAppPaths _paths;
    private readonly IOperationalStore _store;
    private readonly ILogger<SqliteOperationHistory> _log;

    public SqliteOperationHistory(
        IAppPaths paths,
        IOperationalStore store,
        ILogger<SqliteOperationHistory> log)
    {
        _paths = paths;
        _store = store;
        _log = log;
    }

    public Task<OperationResult> RecordAsync(
        OperationHistoryEntry entry,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entry);

        // SQLite's ADO.NET provider is synchronous underneath; the async signature exists
        // so callers stay uniform and the UI thread is never blocked by the caller.
        return Task.Run(() => Record(entry), cancellationToken);
    }

    public Task<OperationResult<IReadOnlyList<OperationHistoryEntry>>> QueryAsync(
        OperationHistoryQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);

        return Task.Run(() => Query(query), cancellationToken);
    }

    public Task<OperationResult<int>> CountAsync(CancellationToken cancellationToken = default) =>
        Task.Run(Count, cancellationToken);

    public Task<OperationResult<int>> PruneAsync(
        OperationHistoryRetention retention,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(retention);

        return Task.Run(() => Prune(retention), cancellationToken);
    }

    private OperationResult Record(OperationHistoryEntry entry)
    {
        if (!_store.IsInitialized)
        {
            return OperationResult.Failure(Unavailable(ProblemCodes.HistoryWriteFailed));
        }

        try
        {
            using var connection = Open();
            using var command = connection.CreateCommand();

            command.CommandText =
                """
                INSERT INTO OperationHistory (
                    OperationId, StartedAt, CompletedAt, PackageId, Version, Operation,
                    Outcome, ProblemCode, DeclarationRevision, RestorePointId,
                    StepsCompleted, StepsTotal)
                VALUES (
                    $OperationId, $StartedAt, $CompletedAt, $PackageId, $Version, $Operation,
                    $Outcome, $ProblemCode, $DeclarationRevision, $RestorePointId,
                    $StepsCompleted, $StepsTotal);
                """;

            command.Parameters.AddWithValue("$OperationId", entry.OperationId.ToString("D"));
            command.Parameters.AddWithValue("$StartedAt", ToStorage(entry.StartedAt));
            command.Parameters.AddWithValue("$CompletedAt", ToStorage(entry.CompletedAt));
            command.Parameters.AddWithValue("$PackageId", entry.PackageId.Value);
            command.Parameters.AddWithValue("$Version", OrNull(entry.Version));
            command.Parameters.AddWithValue("$Operation", entry.Operation);

            // The name, not the number: a stored ordinal would be reinterpreted the day
            // someone inserts a value into the middle of the enum.
            command.Parameters.AddWithValue("$Outcome", entry.Outcome.ToString());

            command.Parameters.AddWithValue("$ProblemCode", OrNull(entry.ProblemCode));
            command.Parameters.AddWithValue("$DeclarationRevision", OrNull(entry.DeclarationRevision));
            command.Parameters.AddWithValue("$RestorePointId", OrNull(entry.RestorePointId?.Value));
            command.Parameters.AddWithValue("$StepsCompleted", entry.StepsCompleted);
            command.Parameters.AddWithValue("$StepsTotal", entry.StepsTotal);

            command.ExecuteNonQuery();

            return OperationResult.Success();
        }
        catch (SqliteException ex)
        {
            // Logged as well as returned. The two records answer different questions and
            // CR-12 keeps them separate: the caller gets the failure, the log gets the
            // reason.
            _log.LogError(ex, "Operation history entry {OperationId} could not be recorded", entry.OperationId);

            return OperationResult.Failure(Problem.Error(
                ProblemCodes.HistoryWriteFailed,
                component: Component,
                detail: ex.Message));
        }
    }

    private OperationResult<IReadOnlyList<OperationHistoryEntry>> Query(OperationHistoryQuery query)
    {
        if (!_store.IsInitialized)
        {
            return OperationResult<IReadOnlyList<OperationHistoryEntry>>.Failure(
                Unavailable(ProblemCodes.HistoryReadFailed));
        }

        try
        {
            using var connection = Open();
            using var command = connection.CreateCommand();

            // "WHERE 1 = 1" so each optional clause appends without needing to know
            // whether it is the first one.
            var sql = new StringBuilder(SelectColumns).AppendLine().Append("WHERE 1 = 1");

            if (query.PackageId is { } packageId)
            {
                sql.Append(" AND PackageId = $PackageId");
                command.Parameters.AddWithValue("$PackageId", packageId.Value);
            }

            if (query.Outcome is { } outcome)
            {
                sql.Append(" AND Outcome = $Outcome");
                command.Parameters.AddWithValue("$Outcome", outcome.ToString());
            }

            // Newest first, then by insertion order, so two attempts recorded in the same
            // instant still come back in a stable order rather than whichever the engine
            // happened to reach first.
            sql.Append(" ORDER BY StartedAt DESC, Sequence DESC");

            if (query.Limit is { } limit && limit > 0)
            {
                sql.Append(" LIMIT $Limit");
                command.Parameters.AddWithValue("$Limit", limit);
            }

            command.CommandText = sql.ToString();

            var entries = new List<OperationHistoryEntry>();

            using (var reader = command.ExecuteReader())
            {
                while (reader.Read())
                {
                    entries.Add(ReadEntry(reader));
                }
            }

            return OperationResult<IReadOnlyList<OperationHistoryEntry>>.Success(entries);
        }
        catch (Exception ex) when (ex is SqliteException or FormatException)
        {
            _log.LogError(ex, "Operation history could not be read");

            return OperationResult<IReadOnlyList<OperationHistoryEntry>>.Failure(Problem.Error(
                ProblemCodes.HistoryReadFailed,
                component: Component,
                detail: ex.Message));
        }
    }

    private OperationResult<int> Count()
    {
        if (!_store.IsInitialized)
        {
            return OperationResult<int>.Failure(Unavailable(ProblemCodes.HistoryReadFailed));
        }

        try
        {
            using var connection = Open();
            using var command = connection.CreateCommand();

            command.CommandText = "SELECT COUNT(*) FROM OperationHistory;";

            var count = Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture);

            return OperationResult<int>.Success(count);
        }
        catch (SqliteException ex)
        {
            _log.LogError(ex, "Operation history could not be counted");

            return OperationResult<int>.Failure(Problem.Error(
                ProblemCodes.HistoryReadFailed,
                component: Component,
                detail: ex.Message));
        }
    }

    private OperationResult<int> Prune(OperationHistoryRetention retention)
    {
        if (!_store.IsInitialized)
        {
            return OperationResult<int>.Failure(Unavailable(ProblemCodes.HistoryPruneFailed));
        }

        try
        {
            using var connection = Open();

            var candidates = ReadPruneCandidates(connection);
            var surplus = candidates.Count - Math.Max(0, retention.MaximumEntries);

            if (surplus <= 0)
            {
                return OperationResult<int>.Success(0);
            }

            var doomed = SelectDoomed(candidates, retention, surplus);

            if (doomed.Count == 0)
            {
                return OperationResult<int>.Success(0);
            }

            Delete(connection, doomed);

            _log.LogInformation(
                "Operation history pruned: {Removed} of {Total} entries removed, bound is {Bound}",
                doomed.Count,
                candidates.Count,
                retention.MaximumEntries);

            return OperationResult<int>.Success(doomed.Count);
        }
        catch (SqliteException ex)
        {
            // Reported, not thrown, and not fatal: an over-long history is a bounded
            // waste of disk, whereas refusing to start over it would deny the user the
            // application for a housekeeping failure.
            _log.LogError(ex, "Operation history retention could not be enforced");

            return OperationResult<int>.Failure(Problem.Warning(
                ProblemCodes.HistoryPruneFailed,
                component: Component,
                detail: ex.Message));
        }
    }

    /// <summary>Everything pruning needs to decide, oldest first.</summary>
    /// <remarks>
    /// Read into memory rather than resolved in SQL because the exemptions are a join
    /// against data this store does not hold — which restore points are live, and which
    /// Packages are installed. The retention bound is what makes that affordable: the
    /// table is a few hundred small rows even when a prune has been missed.
    /// </remarks>
    private static List<PruneCandidate> ReadPruneCandidates(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();

        command.CommandText =
            """
            SELECT Sequence, PackageId, RestorePointId
            FROM OperationHistory
            ORDER BY StartedAt ASC, Sequence ASC;
            """;

        var candidates = new List<PruneCandidate>();

        using var reader = command.ExecuteReader();

        while (reader.Read())
        {
            candidates.Add(new PruneCandidate(
                reader.GetInt64(0),
                reader.GetString(1),
                reader.IsDBNull(2) ? null : reader.GetString(2)));
        }

        return candidates;
    }

    /// <summary>The oldest non-exempt entries, up to <paramref name="surplus"/> of them.</summary>
    /// <remarks>
    /// When the exemptions leave fewer than <paramref name="surplus"/> entries to remove,
    /// the history stays above its bound. That is the intended answer: CR-12 makes the
    /// exemptions unconditional, so the bound yields to them rather than the other way
    /// round.
    /// </remarks>
    private static List<long> SelectDoomed(
        List<PruneCandidate> candidates,
        OperationHistoryRetention retention,
        int surplus)
    {
        // Compared as text against what the row holds, so a stored identifier that no
        // longer parses still fails to match a live point instead of aborting the prune.
        var livePoints = new HashSet<string>(
            retention.LiveRestorePointIds.Select(id => id.Value),
            StringComparer.Ordinal);

        var installed = new HashSet<string>(
            retention.InstalledPackageIds.Select(id => id.Value),
            StringComparer.Ordinal);

        // Candidates are ordered oldest first, so the last one seen for a Package is its
        // most recent entry.
        var newestPerInstalled = new Dictionary<string, long>(StringComparer.Ordinal);

        foreach (var candidate in candidates)
        {
            if (installed.Contains(candidate.PackageId))
            {
                newestPerInstalled[candidate.PackageId] = candidate.Sequence;
            }
        }

        var exempt = new HashSet<long>(newestPerInstalled.Values);
        var doomed = new List<long>(surplus);

        foreach (var candidate in candidates)
        {
            if (doomed.Count == surplus)
            {
                break;
            }

            if (exempt.Contains(candidate.Sequence))
            {
                continue;
            }

            if (candidate.RestorePointId is { } point && livePoints.Contains(point))
            {
                continue;
            }

            doomed.Add(candidate.Sequence);
        }

        return doomed;
    }

    /// <summary>Removes the selected entries in one transaction.</summary>
    /// <remarks>
    /// One transaction, so a prune that fails part way leaves the history as it was
    /// rather than in a state that is neither the old bound nor the new one.
    /// </remarks>
    private static void Delete(SqliteConnection connection, List<long> sequences)
    {
        using var transaction = connection.BeginTransaction();

        for (var offset = 0; offset < sequences.Count; offset += DeleteBatchSize)
        {
            var batch = sequences.GetRange(offset, Math.Min(DeleteBatchSize, sequences.Count - offset));

            using var command = connection.CreateCommand();
            command.Transaction = transaction;

            var sql = new StringBuilder("DELETE FROM OperationHistory WHERE Sequence IN (");

            for (var i = 0; i < batch.Count; i++)
            {
                if (i > 0)
                {
                    sql.Append(", ");
                }

                var name = "$s" + i.ToString(CultureInfo.InvariantCulture);
                sql.Append(name);
                command.Parameters.AddWithValue(name, batch[i]);
            }

            sql.Append(");");
            command.CommandText = sql.ToString();
            command.ExecuteNonQuery();
        }

        transaction.Commit();
    }

    private static OperationHistoryEntry ReadEntry(SqliteDataReader reader)
    {
        var storedPackageId = reader.GetString(3);

        if (!PackageId.TryCreate(storedPackageId, out var packageId))
        {
            // Surfaced as a read failure rather than repaired. A row whose identity no
            // longer parses cannot be attributed to a Package, and inventing one would
            // put a fabricated entry in the record the user is meant to trust.
            throw new FormatException($"Stored package identifier is not valid: '{storedPackageId}'.");
        }

        RestorePointId? restorePointId = null;

        if (!reader.IsDBNull(9))
        {
            var storedPoint = reader.GetString(9);

            if (!RestorePointId.TryCreate(storedPoint, out restorePointId))
            {
                throw new FormatException($"Stored restore point identifier is not valid: '{storedPoint}'.");
            }
        }

        var storedOutcome = reader.GetString(6);

        if (!Enum.TryParse(storedOutcome, ignoreCase: false, out OperationOutcome outcome) ||
            !Enum.IsDefined(outcome))
        {
            // Enum.TryParse also accepts a number, which would turn an unknown value into
            // a valid-looking outcome. Both checks are needed.
            throw new FormatException($"Stored outcome is not a known value: '{storedOutcome}'.");
        }

        return new OperationHistoryEntry
        {
            OperationId = Guid.Parse(reader.GetString(0)),
            StartedAt = FromStorage(reader.GetString(1)),
            CompletedAt = FromStorage(reader.GetString(2)),
            PackageId = packageId.Value,
            Version = reader.IsDBNull(4) ? null : reader.GetString(4),
            Operation = reader.GetString(5),
            Outcome = outcome,
            ProblemCode = reader.IsDBNull(7) ? null : reader.GetString(7),
            DeclarationRevision = reader.IsDBNull(8) ? null : reader.GetString(8),
            RestorePointId = restorePointId,
            StepsCompleted = reader.GetInt32(10),
            StepsTotal = reader.GetInt32(11),
        };
    }

    private SqliteConnection Open()
    {
        // ReadWrite, not ReadWriteCreate: the schema is the migrator's to create. Opening
        // with Create would silently produce an empty database beside a store that failed
        // to open, and every subsequent write would report a missing table instead of the
        // real fault.
        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = _paths.OperationalStoreFile,
            Mode = SqliteOpenMode.ReadWrite,
            Cache = SqliteCacheMode.Default,
        }.ToString();

        var connection = new SqliteConnection(connectionString);
        connection.Open();

        // Foreign keys are OFF by default in SQLite and the setting is per connection,
        // so it has to be reapplied here rather than inherited from the bootstrap.
        using (var command = connection.CreateCommand())
        {
            command.CommandText = "PRAGMA foreign_keys = ON;";
            command.ExecuteNonQuery();
        }

        return connection;
    }

    private static Problem Unavailable(string code) =>
        Problem.Error(
            code,
            component: Component,
            detail: $"The operational store is not initialized ({ProblemCodes.HistoryUnavailable}).");

    /// <summary>An absent value reaches SQLite as NULL, never as an empty string.</summary>
    /// <remarks>
    /// The distinction is load-bearing: "no restore point was captured" and "a restore
    /// point named the empty string" are different facts, and only one of them is true.
    /// </remarks>
    private static object OrNull(string? value) => value ?? (object)DBNull.Value;

    /// <summary>Converts to the stored form: UTC, always.</summary>
    /// <remarks>
    /// The offset is discarded deliberately. Two entries written either side of a
    /// daylight-saving change must still order by when they happened, and an offset kept
    /// in the text would make the sort depend on where the machine was.
    /// </remarks>
    private static string ToStorage(DateTimeOffset value) =>
        value.ToUniversalTime().ToString(TimestampFormat, CultureInfo.InvariantCulture);

    private static DateTimeOffset FromStorage(string value)
    {
        var utc = DateTime.ParseExact(
            value,
            TimestampFormat,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);

        return new DateTimeOffset(utc, TimeSpan.Zero);
    }

    /// <summary>One entry, reduced to what the retention decision needs.</summary>
    private readonly record struct PruneCandidate(long Sequence, string PackageId, string? RestorePointId);
}
