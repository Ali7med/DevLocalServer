using DevServer.Core.Abstractions;
using DevServer.Core.Modules.HealthManager;
using DevServer.Core.Results;
using DevServer.Infrastructure.History;
using DevServer.Infrastructure.Storage;
using DevServer.Tests.Support;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DevServer.Tests.History;

/// <summary>
/// Diagnostics History against the real SQLite store (`07`, `10`, T-502).
/// </summary>
/// <remarks>
/// <para>
/// Exercised through the migration list and a real database file rather than through a
/// double, for the reason <see cref="OperationHistoryTests"/> gives: what `07` asks of this
/// store is mostly <em>storage</em> behaviour — what survives a round trip, what order runs
/// come back in, what the cascade takes with it — and a double would simply agree with
/// whatever the implementation happened to do.
/// </para>
/// <para>
/// The property under nearly all of it is the one the interface states outright: a run is
/// stored whole. Findings without the categories that were not assessed would make every
/// historical run read as a complete examination, and the two runs a developer most needs
/// to compare are the one before a repair and the one after it.
/// </para>
/// </remarks>
[Collection(OperationalStoreCollection.Name)]
public sealed class DiagnosticsHistoryTests
{
    /// <summary>The instant every run in these tests is offset from.</summary>
    private static readonly DateTimeOffset Origin = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    /// <summary>A history on its own database file, torn down with the test.</summary>
    private sealed class Fixture : IDisposable
    {
        private readonly TemporaryDirectory _directory;
        private readonly TestAppPaths _paths;

        private Fixture(TemporaryDirectory directory, TestAppPaths paths, IDiagnosticsHistory history)
        {
            _directory = directory;
            _paths = paths;
            Store = history;
        }

        public IDiagnosticsHistory Store { get; }

        public static async Task<Fixture> OpenAsync()
        {
            var directory = new TemporaryDirectory();
            var paths = new TestAppPaths(directory);
            paths.EnsureDirectories();

            // The real bootstrap, so the tables these tests use are the ones the migration
            // list creates. Tables created here instead would let migration 4 be wrong and
            // the tests still pass — which is the failure `14` §10.6 names when it gives
            // the schema exactly one authority.
            var store = new SqliteOperationalStore(paths, NullLogger<SqliteOperationalStore>.Instance);
            Assert.True((await store.InitializeAsync()).IsSuccess);

            var history = new SqliteDiagnosticsHistory(
                paths,
                store,
                NullLogger<SqliteDiagnosticsHistory>.Instance);

            return new Fixture(directory, paths, history);
        }

        /// <summary>
        /// Opens the database directly, for the two facts the contract cannot express.
        /// </summary>
        /// <remarks>
        /// The schema and the cascade are both invisible from <see cref="IDiagnosticsHistory"/>
        /// — a store that created its own tables, or one whose child rows outlived their
        /// run, would answer every contract-level question correctly.
        /// </remarks>
        public SqliteConnection OpenDatabase()
        {
            var connection = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = _paths.OperationalStoreFile,
                Mode = SqliteOpenMode.ReadOnly,
            }.ToString());

            connection.Open();
            return connection;
        }

        public void Dispose()
        {
            // The provider pools connections, so the database file stays open after the
            // last one is disposed — and Windows will not delete an open file.
            SqliteConnection.ClearAllPools();
            _directory.Dispose();
        }
    }

    private static DiagnosticFinding Finding(
        DiagnosticCategory category = DiagnosticCategory.MissingPackage,
        string code = ProblemCodes.DiagnosticInstallationFilesMissing,
        ProblemSeverity severity = ProblemSeverity.Error,
        string component = "alpha",
        string? detail = null,
        RecommendedRepair? repair = null) => new()
        {
            Category = category,
            Code = code,
            Severity = severity,
            Component = component,
            Detail = detail,
            Repair = repair,
        };

    private static DiagnosticRunRecord Run(
        int minute,
        IReadOnlyList<DiagnosticFinding>? findings = null,
        IReadOnlyList<UnassessedCategory>? notAssessed = null,
        Guid? runId = null) => new()
        {
            RunId = runId ?? Guid.NewGuid(),
            StartedAt = Origin.AddMinutes(minute),
            CompletedAt = Origin.AddMinutes(minute).AddSeconds(5),
            Findings = findings ?? [],
            NotAssessed = notAssessed ?? [],
        };

    private static async Task RecordAsync(Fixture fixture, DiagnosticRunRecord run)
    {
        var result = await fixture.Store.RecordAsync(run);
        Assert.True(result.IsSuccess);
    }

    /// <summary>Records one empty run per minute in <paramref name="minutes"/>.</summary>
    private static async Task SeedAsync(Fixture fixture, IEnumerable<int> minutes)
    {
        foreach (var minute in minutes)
        {
            await RecordAsync(fixture, Run(minute));
        }
    }

    private static async Task<IReadOnlyList<DiagnosticRunRecord>> AllAsync(Fixture fixture)
    {
        var result = await fixture.Store.QueryAsync(new DiagnosticsHistoryQuery());
        Assert.True(result.IsSuccess);
        return result.Value!;
    }

    /// <summary>Which minute a run was seeded at, so assertions can name it.</summary>
    private static int MinuteOf(DiagnosticRunRecord run) =>
        (int)(run.StartedAt - Origin).TotalMinutes;

    private static async Task<int> CountAsync(Fixture fixture)
    {
        var result = await fixture.Store.CountAsync();
        Assert.True(result.IsSuccess);
        return result.Value;
    }

    private static long ScalarOf(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return (long)command.ExecuteScalar()!;
    }

    // ---- What a run has to survive ----

    [Fact]
    public async Task A_recorded_run_reads_back_with_its_findings_and_their_order_intact()
    {
        using var fixture = await Fixture.OpenAsync();

        var run = Run(
            1,
            findings:
            [
                Finding(
                    detail: "3 recorded paths are absent",
                    repair: new RecommendedRepair
                    {
                        Action = RepairAction.RepairInstallation,
                        Target = "alpha",
                        Version = "1.0.0",
                    }),
                Finding(
                    category: DiagnosticCategory.PortConflict,
                    code: ProblemCodes.DiagnosticPortInUse,
                    severity: ProblemSeverity.Warning,
                    component: "3306"),
            ],
            notAssessed:
            [
                new UnassessedCategory
                {
                    Category = DiagnosticCategory.UnavailableService,
                    ReasonCode = ProblemCodes.DiagnosticServiceManagerUnavailable,
                },
            ]);

        await RecordAsync(fixture, run);

        var stored = Assert.Single(await AllAsync(fixture));

        Assert.Equal(run.RunId, stored.RunId);
        Assert.Equal(run.StartedAt, stored.StartedAt);
        Assert.Equal(run.CompletedAt, stored.CompletedAt);

        // Order, not merely membership. The findings are produced in category order and a
        // history that returned them shuffled would make two runs of the same environment
        // look like different environments to anyone comparing them line by line.
        Assert.Equal(run.Findings, stored.Findings);
        Assert.Equal(run.NotAssessed, stored.NotAssessed);

        // Named separately because these are what a month-old run is unreadable without:
        // the severity that decided how it was shown, and the action that was offered.
        var damaged = stored.Findings[0];
        var recommendation = Assert.IsType<RecommendedRepair>(damaged.Repair);

        Assert.Equal(ProblemSeverity.Error, damaged.Severity);
        Assert.Equal("3 recorded paths are absent", damaged.Detail);
        Assert.Equal(RepairAction.RepairInstallation, recommendation.Action);
        Assert.Equal("1.0.0", recommendation.Version);
    }

    [Fact]
    public async Task A_finding_with_no_recommended_repair_reads_back_without_one()
    {
        using var fixture = await Fixture.OpenAsync();

        // Most findings carry no action and that is the ordinary case, not a gap. A store
        // that returned an empty recommendation instead of none would let the presentation
        // layer offer a repair button for a port conflict `07` deliberately has no repair
        // for, and the button could not keep its promise.
        await RecordAsync(fixture, Run(1, findings:
        [
            Finding(
                category: DiagnosticCategory.PortConflict,
                code: ProblemCodes.DiagnosticPortInUse,
                severity: ProblemSeverity.Warning,
                component: "3306"),
        ]));

        var finding = Assert.Single(Assert.Single(await AllAsync(fixture)).Findings);

        Assert.Null(finding.Repair);
        Assert.Null(finding.Detail);
    }

    [Fact]
    public async Task A_run_that_assessed_everything_and_found_nothing_is_stored_as_such()
    {
        using var fixture = await Fixture.OpenAsync();

        await RecordAsync(fixture, Run(1));

        var stored = Assert.Single(await AllAsync(fixture));

        // "Found nothing" is a real answer and has to be distinguishable from "was never
        // recorded" — it is the run a developer points at to say the environment was
        // healthy at that moment. Empty lists rather than a missing row.
        Assert.Empty(stored.Findings);
        Assert.Empty(stored.NotAssessed);
    }

    [Fact]
    public async Task A_run_that_looked_at_nothing_keeps_the_categories_it_skipped()
    {
        using var fixture = await Fixture.OpenAsync();

        // The heart of the schema decision behind this store. A run whose unassessed
        // categories were dropped reads, forever after, as a complete examination — so the
        // "before" run a repair is compared against would be the wrong shape to compare
        // with (`14` §13.1 rule 3).
        await RecordAsync(fixture, Run(1, notAssessed:
        [
            new UnassessedCategory
            {
                Category = DiagnosticCategory.MissingProjectDependency,
                ReasonCode = ProblemCodes.DiagnosticProjectSystemUnavailable,
            },
            new UnassessedCategory
            {
                Category = DiagnosticCategory.UnavailableService,
                ReasonCode = ProblemCodes.DiagnosticServiceManagerUnavailable,
            },
        ]));

        var stored = Assert.Single(await AllAsync(fixture));

        Assert.Empty(stored.Findings);
        Assert.Equal(2, stored.NotAssessed.Count);
        Assert.Contains(stored.NotAssessed, c =>
            c.Category == DiagnosticCategory.UnavailableService &&
            c.ReasonCode == ProblemCodes.DiagnosticServiceManagerUnavailable);
    }

    [Fact]
    public async Task Times_are_returned_in_utc_whatever_offset_they_were_recorded_in()
    {
        using var fixture = await Fixture.OpenAsync();

        var started = new DateTimeOffset(2026, 3, 1, 15, 0, 0, TimeSpan.FromHours(3));

        await RecordAsync(fixture, Run(1) with
        {
            StartedAt = started,
            CompletedAt = started.AddMinutes(2),
        });

        var stored = Assert.Single(await AllAsync(fixture));

        // Not merely "the same instant": the offset itself has to be gone. Ordering in this
        // store is lexicographic over the stored text, so a run that kept the machine's
        // offset would sort by where the machine was rather than by when it ran — and a
        // laptop crossing a time zone would appear to have diagnosed itself backwards.
        Assert.Equal(TimeSpan.Zero, stored.StartedAt.Offset);
        Assert.Equal(TimeSpan.Zero, stored.CompletedAt.Offset);
        Assert.Equal(12, stored.StartedAt.Hour);
        Assert.Equal(started.UtcDateTime, stored.StartedAt.UtcDateTime);
    }

    [Fact]
    public async Task One_run_can_only_be_recorded_once()
    {
        using var fixture = await Fixture.OpenAsync();

        var run = Run(1, findings: [Finding()]);
        await RecordAsync(fixture, run);

        // The identifier is assigned by the caller so the log lines written while the run
        // executed and the row written when it ended can be brought back together. Two rows
        // under one identifier would make that correlation ambiguous exactly when it is
        // being used — while working out what happened.
        var second = await fixture.Store.RecordAsync(run);

        Assert.False(second.IsSuccess);
        Assert.Contains(second.Problems, p => p.Code == ProblemCodes.DiagnosticHistoryWriteFailed);
        Assert.Single(await AllAsync(fixture));
    }

    [Fact]
    public async Task A_run_is_written_whole_or_not_at_all()
    {
        using var fixture = await Fixture.OpenAsync();

        var runId = Guid.NewGuid();
        await RecordAsync(fixture, Run(1, findings: [Finding()], runId: runId));

        // The second attempt fails on the run row, before its findings are written. A
        // store that did not hold the whole run in one transaction would leave the second
        // attempt's findings attached to the first attempt's run — a run reporting twice
        // what it found.
        await fixture.Store.RecordAsync(Run(2, findings: [Finding(), Finding()], runId: runId));

        Assert.Single(Assert.Single(await AllAsync(fixture)).Findings);
    }

    // ---- What the schema and the store each own ----

    [Fact]
    public async Task The_migration_creates_the_tables_this_store_writes_into()
    {
        using var fixture = await Fixture.OpenAsync();
        using var connection = fixture.OpenDatabase();

        using var command = connection.CreateCommand();
        command.CommandText =
            "SELECT name FROM sqlite_master WHERE type IN ('table', 'index') ORDER BY name;";

        var names = new List<string>();
        using var reader = command.ExecuteReader();

        while (reader.Read())
        {
            names.Add(reader.GetString(0));
        }

        // Asserted against the bootstrap rather than against anything this file created.
        // `14` §10.6 gives the schema one authority; a store that created its own tables on
        // first use would give it two, and the one that ran second would win by accident.
        Assert.Contains("DiagnosticRun", names);
        Assert.Contains("DiagnosticRunFinding", names);
        Assert.Contains("DiagnosticRunUnassessed", names);
        Assert.Contains("IX_DiagnosticRun_StartedAt", names);
    }

    [Fact]
    public async Task A_write_that_cannot_reach_the_store_is_reported_as_a_failure()
    {
        using var directory = new TemporaryDirectory();
        var paths = new TestAppPaths(directory);
        paths.EnsureDirectories();

        // Never initialized, so there is no schema to write into. Reported rather than
        // thrown: `07` puts the findings in front of the user, and a history write that
        // failed must not take the run they are looking at with it.
        var store = new SqliteOperationalStore(paths, NullLogger<SqliteOperationalStore>.Instance);

        var history = new SqliteDiagnosticsHistory(
            paths,
            store,
            NullLogger<SqliteDiagnosticsHistory>.Instance);

        var result = await history.RecordAsync(Run(1));

        Assert.False(result.IsSuccess);
        Assert.Contains(result.Problems, p => p.Code == ProblemCodes.DiagnosticHistoryWriteFailed);
    }

    [Fact]
    public async Task The_store_never_creates_the_database_it_writes_into()
    {
        using var directory = new TemporaryDirectory();
        var paths = new TestAppPaths(directory);
        paths.EnsureDirectories();

        // Told the store is up, with no file behind it — the shape of a bootstrap that
        // reported success and a database that has since gone. Opening for create here
        // would leave an empty database beside the real fault, and every write afterwards
        // would report a missing table instead of the thing that actually broke.
        var history = new SqliteDiagnosticsHistory(
            paths,
            new InitializedStore(),
            NullLogger<SqliteDiagnosticsHistory>.Instance);

        var result = await history.RecordAsync(Run(1));

        SqliteConnection.ClearAllPools();

        Assert.False(result.IsSuccess);
        Assert.Contains(result.Problems, p => p.Code == ProblemCodes.DiagnosticHistoryWriteFailed);
        Assert.False(File.Exists(paths.OperationalStoreFile));
    }

    // ---- Reading ----

    [Fact]
    public async Task A_history_with_nothing_in_it_reads_back_empty_rather_than_failing()
    {
        using var fixture = await Fixture.OpenAsync();

        // A machine that has never run diagnostics is the ordinary first-launch state. A
        // failure here would be indistinguishable, to the caller, from a store that could
        // not be read — and only one of those is worth telling the user about.
        Assert.Empty(await AllAsync(fixture));
        Assert.Equal(0, await CountAsync(fixture));
    }

    [Fact]
    public async Task Runs_come_back_newest_first()
    {
        using var fixture = await Fixture.OpenAsync();

        // Written out of order deliberately: the ordering is the store's, not the caller's.
        await SeedAsync(fixture, [3, 1, 5, 2]);

        Assert.Equal(new[] { 5, 3, 2, 1 }, (await AllAsync(fixture)).Select(MinuteOf));
    }

    [Fact]
    public async Task Two_runs_sharing_an_instant_come_back_in_the_order_they_were_written()
    {
        using var fixture = await Fixture.OpenAsync();

        var first = Run(1, findings: [Finding(component: "first")]);
        var second = Run(1, findings: [Finding(component: "second")]);

        await RecordAsync(fixture, first);
        await RecordAsync(fixture, second);

        // Diagnostics can be re-run inside one timestamp tick, and "newest first" has to
        // stay a total order when it happens. Without the insertion-order tie break the two
        // runs would swap between reads, and the run a repair is compared against would not
        // reliably be the one taken before it.
        var stored = await AllAsync(fixture);

        Assert.Equal(new[] { second.RunId, first.RunId }, stored.Select(r => r.RunId));
    }

    [Fact]
    public async Task A_limit_takes_the_newest_runs_not_the_first_written()
    {
        using var fixture = await Fixture.OpenAsync();

        await SeedAsync(fixture, [1, 2, 3, 4, 5]);

        var result = await fixture.Store.QueryAsync(new DiagnosticsHistoryQuery { Take = 2 });

        Assert.Equal(new[] { 5, 4 }, result.Value!.Select(MinuteOf));
    }

    [Fact]
    public async Task Only_runs_from_the_requested_instant_onwards_come_back()
    {
        using var fixture = await Fixture.OpenAsync();

        await SeedAsync(fixture, [1, 2, 3, 4, 5]);

        var result = await fixture.Store.QueryAsync(
            new DiagnosticsHistoryQuery { Since = Origin.AddMinutes(3) });

        // Inclusive at the bound. "Since the repair started" is the question this filter
        // exists for, and excluding the boundary would drop the verification run whose
        // timestamp is the one the caller passed.
        Assert.Equal(new[] { 5, 4, 3 }, result.Value!.Select(MinuteOf));
    }

    [Fact]
    public async Task A_query_with_no_bounds_returns_every_run()
    {
        using var fixture = await Fixture.OpenAsync();

        await SeedAsync(fixture, Enumerable.Range(1, 7));

        // The absent limit is "no limit", not "the default page". A store that silently
        // capped an unbounded query would make the count and the listing disagree.
        Assert.Equal(7, (await AllAsync(fixture)).Count);
        Assert.Equal(7, await CountAsync(fixture));
    }

    // ---- Retention ----

    [Fact]
    public async Task An_unbounded_retention_removes_nothing()
    {
        using var fixture = await Fixture.OpenAsync();

        await SeedAsync(fixture, Enumerable.Range(1, 5));

        var removed = await fixture.Store.PruneAsync(DiagnosticsRetention.Unbounded);

        Assert.Equal(0, removed.Value);
        Assert.Equal(5, await CountAsync(fixture));
    }

    [Fact]
    public async Task Pruning_to_a_count_drops_the_oldest_first_and_stops_at_the_bound()
    {
        using var fixture = await Fixture.OpenAsync();

        await SeedAsync(fixture, Enumerable.Range(1, 15));

        var removed = await fixture.Store.PruneAsync(
            new DiagnosticsRetention { MaximumRuns = 10 });

        // History that grows without bound is a defect (`14` §16.3 rule 4). Stopping short
        // would leave it unbounded; going further would discard record the bound did not
        // ask for — and the discarded runs are the ones furthest back, which is the half a
        // developer chasing an intermittent problem is reading.
        Assert.Equal(5, removed.Value);
        Assert.Equal(Enumerable.Range(6, 10).Reverse(), (await AllAsync(fixture)).Select(MinuteOf));
    }

    [Fact]
    public async Task Pruning_by_age_measures_from_the_newest_run_not_the_wall_clock()
    {
        using var fixture = await Fixture.OpenAsync();

        await SeedAsync(fixture, [0, 60, 120]);

        var removed = await fixture.Store.PruneAsync(
            new DiagnosticsRetention { MaximumAge = TimeSpan.FromHours(1) });

        // Every one of these runs is years old by the wall clock, and a cut-off taken from
        // it would delete all three. A machine whose clock jumped forward would then lose
        // exactly the history its owner would have consulted to work out why.
        Assert.Equal(1, removed.Value);
        Assert.Equal(new[] { 120, 60 }, (await AllAsync(fixture)).Select(MinuteOf));
    }

    [Fact]
    public async Task Both_bounds_apply_and_whichever_removes_more_wins()
    {
        using var fixture = await Fixture.OpenAsync();

        await SeedAsync(fixture, [0, 30, 60, 90, 120]);

        var removed = await fixture.Store.PruneAsync(new DiagnosticsRetention
        {
            MaximumRuns = 4,
            MaximumAge = TimeSpan.FromMinutes(45),
        });

        // A count alone lets a machine diagnosed rarely keep runs from years ago; an age
        // alone lets a machine diagnosed hourly accumulate thousands inside the window.
        // Here the age is the stricter of the two and the count must not soften it.
        Assert.Equal(3, removed.Value);
        Assert.Equal(new[] { 120, 90 }, (await AllAsync(fixture)).Select(MinuteOf));
    }

    [Fact]
    public async Task Pruning_a_history_within_its_bounds_removes_nothing()
    {
        using var fixture = await Fixture.OpenAsync();

        await SeedAsync(fixture, Enumerable.Range(1, 4));

        var removed = await fixture.Store.PruneAsync(
            new DiagnosticsRetention { MaximumRuns = 10, MaximumAge = TimeSpan.FromDays(30) });

        Assert.Equal(0, removed.Value);
        Assert.Equal(4, await CountAsync(fixture));
    }

    [Fact]
    public async Task A_pruned_run_takes_its_findings_and_unassessed_categories_with_it()
    {
        using var fixture = await Fixture.OpenAsync();

        await RecordAsync(fixture, Run(
            1,
            findings: [Finding(), Finding(component: "beta")],
            notAssessed:
            [
                new UnassessedCategory
                {
                    Category = DiagnosticCategory.UnavailableService,
                    ReasonCode = ProblemCodes.DiagnosticServiceManagerUnavailable,
                },
            ]));

        await RecordAsync(fixture, Run(2, findings: [Finding(component: "gamma")]));

        var removed = await fixture.Store.PruneAsync(new DiagnosticsRetention { MaximumRuns = 1 });

        Assert.Equal(1, removed.Value);

        using var connection = fixture.OpenDatabase();

        // A finding row outliving the run that explains it is a finding with no time, no
        // context and no way to tell whether it was ever resolved. The cascade only fires
        // because every connection turns PRAGMA foreign_keys on — a setting that is per
        // connection and off by default, so nothing but an assertion keeps it turned on.
        Assert.Equal(1L, ScalarOf(connection, "SELECT COUNT(*) FROM DiagnosticRunFinding;"));
        Assert.Equal(0L, ScalarOf(connection, "SELECT COUNT(*) FROM DiagnosticRunUnassessed;"));
    }

    [Fact]
    public async Task Pruning_an_empty_history_by_age_removes_nothing_and_reports_success()
    {
        using var fixture = await Fixture.OpenAsync();

        // There is no newest run to measure the cut-off from. Reported as nothing removed
        // rather than as a failure: pruning runs at startup, and a first launch failing its
        // own housekeeping would be reported to a user who has done nothing yet.
        var removed = await fixture.Store.PruneAsync(
            new DiagnosticsRetention { MaximumAge = TimeSpan.FromDays(7) });

        Assert.True(removed.IsSuccess);
        Assert.Equal(0, removed.Value);
    }

    /// <summary>An operational store that claims to be up, over whatever is on disk.</summary>
    /// <remarks>
    /// Local to this file rather than added to the shared doubles: it is useful to exactly
    /// one behaviour, and a shared double that could claim initialization it never did
    /// invites tests to arrange a state the real bootstrap cannot produce.
    /// </remarks>
    private sealed class InitializedStore : IOperationalStore
    {
        public int SchemaVersion => 4;

        public bool IsInitialized => true;

        public Task<OperationResult> InitializeAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(OperationResult.Success());
    }
}
