using System.Globalization;
using DevServer.Core.Abstractions;
using DevServer.Core.Modules.HealthManager;
using DevServer.Core.Results;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;

namespace DevServer.Infrastructure.History;

/// <summary>
/// Diagnostics History on the operational store (10-TECHNOLOGY_STACK.md: SQLite).
/// </summary>
/// <remarks>
/// <para>
/// The same arrangement as <see cref="SqliteOperationHistory"/>, and deliberately a
/// separate type rather than a second responsibility added to it. The two records answer
/// different questions — one is "what did this application do", the other "what did it
/// find" — and CR-12 keeps them apart for that reason.
/// </para>
/// <para>
/// The tables are created by the migration list, never here. A store that creates its own
/// table on first use gives the schema two authorities, and the one that runs second wins
/// by accident (`14` §10.6).
/// </para>
/// <para>
/// A run is written in one transaction. A run whose findings were committed without their
/// unassessed categories would read, forever after, as a complete examination — which is
/// the one thing the whole design of the report exists to prevent.
/// </para>
/// </remarks>
internal sealed class SqliteDiagnosticsHistory : IDiagnosticsHistory
{
    /// <summary>Names this store in a <see cref="Problem"/>; never a file path.</summary>
    private const string Component = "DiagnosticsHistory";

    /// <summary>ISO-8601, always UTC, always seven fractional digits.</summary>
    /// <remarks>
    /// Fixed width, so lexicographic order and chronological order are the same thing.
    /// A format that dropped trailing zeros would sort "…:00.1Z" after "…:00.05Z", and
    /// pruning oldest-first is an ordering over this text.
    /// </remarks>
    private const string TimestampFormat = "yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'";

    private readonly IAppPaths _paths;
    private readonly IOperationalStore _store;
    private readonly ILogger<SqliteDiagnosticsHistory> _log;

    public SqliteDiagnosticsHistory(
        IAppPaths paths,
        IOperationalStore store,
        ILogger<SqliteDiagnosticsHistory> log)
    {
        _paths = paths;
        _store = store;
        _log = log;
    }

    /// <inheritdoc />
    public Task<OperationResult> RecordAsync(
        DiagnosticRunRecord run,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(run);

        if (!_store.IsInitialized)
        {
            return Task.FromResult(Unavailable());
        }

        return Task.Run(() => Record(run), cancellationToken);
    }

    /// <inheritdoc />
    public Task<OperationResult<IReadOnlyList<DiagnosticRunRecord>>> QueryAsync(
        DiagnosticsHistoryQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);

        if (!_store.IsInitialized)
        {
            return Task.FromResult(OperationResult<IReadOnlyList<DiagnosticRunRecord>>.Failure(
                UnavailableProblem()));
        }

        return Task.Run(() => Query(query), cancellationToken);
    }

    /// <inheritdoc />
    public Task<OperationResult<int>> CountAsync(CancellationToken cancellationToken = default)
    {
        if (!_store.IsInitialized)
        {
            return Task.FromResult(OperationResult<int>.Failure(UnavailableProblem()));
        }

        return Task.Run(Count, cancellationToken);
    }

    /// <inheritdoc />
    public Task<OperationResult<int>> PruneAsync(
        DiagnosticsRetention retention,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(retention);

        if (!_store.IsInitialized)
        {
            return Task.FromResult(OperationResult<int>.Failure(UnavailableProblem()));
        }

        return Task.Run(() => Prune(retention), cancellationToken);
    }

    private OperationResult Record(DiagnosticRunRecord run)
    {
        try
        {
            using var connection = Open();
            using var transaction = connection.BeginTransaction();

            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText =
                    """
                    INSERT INTO DiagnosticRun (RunId, StartedAt, CompletedAt)
                    VALUES ($runId, $startedAt, $completedAt);
                    """;

                command.Parameters.AddWithValue("$runId", run.RunId.ToString("D"));
                command.Parameters.AddWithValue("$startedAt", Stamp(run.StartedAt));
                command.Parameters.AddWithValue("$completedAt", Stamp(run.CompletedAt));
                command.ExecuteNonQuery();
            }

            for (var ordinal = 0; ordinal < run.Findings.Count; ordinal++)
            {
                var finding = run.Findings[ordinal];

                using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText =
                    """
                    INSERT INTO DiagnosticRunFinding (
                        RunId, Ordinal, Category, Code, Severity, Component, Detail,
                        RepairAction, RepairTarget, RepairVersion)
                    VALUES (
                        $runId, $ordinal, $category, $code, $severity, $component, $detail,
                        $repairAction, $repairTarget, $repairVersion);
                    """;

                command.Parameters.AddWithValue("$runId", run.RunId.ToString("D"));
                command.Parameters.AddWithValue("$ordinal", ordinal);
                command.Parameters.AddWithValue("$category", finding.Category.ToString());
                command.Parameters.AddWithValue("$code", finding.Code);
                command.Parameters.AddWithValue("$severity", finding.Severity.ToString());
                command.Parameters.AddWithValue("$component", finding.Component);
                command.Parameters.AddWithValue("$detail", (object?)finding.Detail ?? DBNull.Value);
                command.Parameters.AddWithValue(
                    "$repairAction", (object?)finding.Repair?.Action.ToString() ?? DBNull.Value);
                command.Parameters.AddWithValue(
                    "$repairTarget", (object?)finding.Repair?.Target ?? DBNull.Value);
                command.Parameters.AddWithValue(
                    "$repairVersion", (object?)finding.Repair?.Version ?? DBNull.Value);

                command.ExecuteNonQuery();
            }

            foreach (var unassessed in run.NotAssessed)
            {
                using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText =
                    """
                    INSERT INTO DiagnosticRunUnassessed (RunId, Category, ReasonCode)
                    VALUES ($runId, $category, $reasonCode);
                    """;

                command.Parameters.AddWithValue("$runId", run.RunId.ToString("D"));
                command.Parameters.AddWithValue("$category", unassessed.Category.ToString());
                command.Parameters.AddWithValue("$reasonCode", unassessed.ReasonCode);
                command.ExecuteNonQuery();
            }

            transaction.Commit();

            _log.LogDebug(
                "Recorded diagnostic run {RunId} with {FindingCount} finding(s)",
                run.RunId,
                run.Findings.Count);

            return OperationResult.Success();
        }
        catch (SqliteException ex)
        {
            _log.LogWarning(ex, "Diagnostic run {RunId} could not be recorded", run.RunId);

            return OperationResult.Failure(Problem.Warning(
                ProblemCodes.DiagnosticHistoryWriteFailed,
                component: Component,
                detail: ex.Message));
        }
    }

    private OperationResult<IReadOnlyList<DiagnosticRunRecord>> Query(DiagnosticsHistoryQuery query)
    {
        try
        {
            using var connection = Open();

            var runs = new List<(Guid RunId, DateTimeOffset StartedAt, DateTimeOffset CompletedAt)>();

            using (var command = connection.CreateCommand())
            {
                command.CommandText =
                    """
                    SELECT RunId, StartedAt, CompletedAt
                    FROM DiagnosticRun
                    WHERE ($since IS NULL OR StartedAt >= $since)
                    ORDER BY StartedAt DESC, Sequence DESC
                    LIMIT $take;
                    """;

                command.Parameters.AddWithValue(
                    "$since", query.Since is { } since ? Stamp(since) : DBNull.Value);

                // -1 is SQLite's "no limit". Expressed here rather than by composing a
                // different statement, so there is one query shape to be wrong about.
                command.Parameters.AddWithValue("$take", query.Take ?? -1);

                using var reader = command.ExecuteReader();

                while (reader.Read())
                {
                    runs.Add((
                        Guid.Parse(reader.GetString(0), CultureInfo.InvariantCulture),
                        Parse(reader.GetString(1)),
                        Parse(reader.GetString(2))));
                }
            }

            var records = new List<DiagnosticRunRecord>(runs.Count);

            foreach (var (runId, startedAt, completedAt) in runs)
            {
                records.Add(new DiagnosticRunRecord
                {
                    RunId = runId,
                    StartedAt = startedAt,
                    CompletedAt = completedAt,
                    Findings = ReadFindings(connection, runId),
                    NotAssessed = ReadUnassessed(connection, runId),
                });
            }

            return OperationResult<IReadOnlyList<DiagnosticRunRecord>>.Success(records);
        }
        catch (SqliteException ex)
        {
            _log.LogWarning(ex, "Diagnostics history could not be read");

            return OperationResult<IReadOnlyList<DiagnosticRunRecord>>.Failure(Problem.Warning(
                ProblemCodes.DiagnosticHistoryWriteFailed,
                component: Component,
                detail: ex.Message));
        }
    }

    private static List<DiagnosticFinding> ReadFindings(SqliteConnection connection, Guid runId)
    {
        using var command = connection.CreateCommand();
        command.CommandText =
            """
            SELECT Category, Code, Severity, Component, Detail,
                   RepairAction, RepairTarget, RepairVersion
            FROM DiagnosticRunFinding
            WHERE RunId = $runId
            ORDER BY Ordinal;
            """;

        command.Parameters.AddWithValue("$runId", runId.ToString("D"));

        var findings = new List<DiagnosticFinding>();

        using var reader = command.ExecuteReader();

        while (reader.Read())
        {
            // Stored as names, so an enumeration renumbered since cannot reinterpret a
            // row. A name that no longer parses is a row written by a build that knew
            // something this one does not — reported by being skipped rather than by
            // throwing, because one unreadable historical row must not cost the rest.
            if (!Enum.TryParse<DiagnosticCategory>(reader.GetString(0), out var category) ||
                !Enum.TryParse<ProblemSeverity>(reader.GetString(2), out var severity))
            {
                continue;
            }

            RecommendedRepair? repair = null;

            if (!reader.IsDBNull(5) &&
                !reader.IsDBNull(6) &&
                Enum.TryParse<RepairAction>(reader.GetString(5), out var action))
            {
                repair = new RecommendedRepair
                {
                    Action = action,
                    Target = reader.GetString(6),
                    Version = reader.IsDBNull(7) ? null : reader.GetString(7),
                };
            }

            findings.Add(new DiagnosticFinding
            {
                Category = category,
                Code = reader.GetString(1),
                Severity = severity,
                Component = reader.GetString(3),
                Detail = reader.IsDBNull(4) ? null : reader.GetString(4),
                Repair = repair,
            });
        }

        return findings;
    }

    private static List<UnassessedCategory> ReadUnassessed(SqliteConnection connection, Guid runId)
    {
        using var command = connection.CreateCommand();
        command.CommandText =
            """
            SELECT Category, ReasonCode
            FROM DiagnosticRunUnassessed
            WHERE RunId = $runId
            ORDER BY Category;
            """;

        command.Parameters.AddWithValue("$runId", runId.ToString("D"));

        var unassessed = new List<UnassessedCategory>();

        using var reader = command.ExecuteReader();

        while (reader.Read())
        {
            if (!Enum.TryParse<DiagnosticCategory>(reader.GetString(0), out var category))
            {
                continue;
            }

            unassessed.Add(new UnassessedCategory
            {
                Category = category,
                ReasonCode = reader.GetString(1),
            });
        }

        return unassessed;
    }

    private OperationResult<int> Count()
    {
        try
        {
            using var connection = Open();
            using var command = connection.CreateCommand();

            command.CommandText = "SELECT COUNT(*) FROM DiagnosticRun;";

            return OperationResult<int>.Success(
                Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture));
        }
        catch (SqliteException ex)
        {
            return OperationResult<int>.Failure(Problem.Warning(
                ProblemCodes.DiagnosticHistoryWriteFailed,
                component: Component,
                detail: ex.Message));
        }
    }

    /// <summary>
    /// Removes runs beyond either bound, oldest first.
    /// </summary>
    /// <remarks>
    /// Both bounds are applied in one statement each, inside one transaction: a prune that
    /// committed the age bound and then failed the count bound would leave the store in a
    /// state neither bound describes, and the next run would prune from there.
    /// The child rows go with the run through the cascade, which is why nothing here
    /// deletes them.
    /// </remarks>
    private OperationResult<int> Prune(DiagnosticsRetention retention)
    {
        if (retention.MaximumRuns is null && retention.MaximumAge is null)
        {
            return OperationResult<int>.Success(0);
        }

        try
        {
            using var connection = Open();
            using var transaction = connection.BeginTransaction();

            var removed = 0;

            if (retention.MaximumAge is { } age)
            {
                using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = "DELETE FROM DiagnosticRun WHERE StartedAt < $oldest;";

                // The cut-off is computed from the newest recorded run rather than from the
                // wall clock: a machine whose clock jumped forward would otherwise delete
                // every run it had, and the history is what the user would have consulted
                // to work out what happened.
                using var newest = connection.CreateCommand();
                newest.Transaction = transaction;
                newest.CommandText = "SELECT MAX(StartedAt) FROM DiagnosticRun;";

                if (newest.ExecuteScalar() is not string latest)
                {
                    transaction.Commit();
                    return OperationResult<int>.Success(0);
                }

                command.Parameters.AddWithValue("$oldest", Stamp(Parse(latest) - age));
                removed += command.ExecuteNonQuery();
            }

            if (retention.MaximumRuns is { } maximum)
            {
                using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText =
                    """
                    DELETE FROM DiagnosticRun
                    WHERE Sequence NOT IN (
                        SELECT Sequence FROM DiagnosticRun
                        ORDER BY StartedAt DESC, Sequence DESC
                        LIMIT $maximum);
                    """;

                command.Parameters.AddWithValue("$maximum", Math.Max(0, maximum));
                removed += command.ExecuteNonQuery();
            }

            transaction.Commit();

            if (removed > 0)
            {
                _log.LogInformation("Pruned {Count} diagnostic run(s) from history", removed);
            }

            return OperationResult<int>.Success(removed);
        }
        catch (SqliteException ex)
        {
            _log.LogWarning(ex, "Diagnostics history could not be pruned");

            return OperationResult<int>.Failure(Problem.Warning(
                ProblemCodes.DiagnosticHistoryWriteFailed,
                component: Component,
                detail: ex.Message));
        }
    }

    private static string Stamp(DateTimeOffset instant) =>
        instant.ToUniversalTime().ToString(TimestampFormat, CultureInfo.InvariantCulture);

    private static DateTimeOffset Parse(string text) =>
        DateTimeOffset.ParseExact(
            text,
            TimestampFormat,
            CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.AssumeUniversal |
            System.Globalization.DateTimeStyles.AdjustToUniversal);

    private static OperationResult Unavailable() => OperationResult.Failure(UnavailableProblem());

    private static Problem UnavailableProblem() => Problem.Warning(
        ProblemCodes.DiagnosticHistoryWriteFailed,
        component: Component,
        detail: "the operational store is not initialized");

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

        // Foreign keys are OFF by default in SQLite and the setting is per connection, so
        // it is reapplied here. The child rows depend on it: without it the cascade does
        // not fire and pruning leaves findings behind with no run to explain them.
        using (var command = connection.CreateCommand())
        {
            command.CommandText = "PRAGMA foreign_keys = ON;";
            command.ExecuteNonQuery();
        }

        return connection;
    }
}
