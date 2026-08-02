using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Results;
using DevServer.Infrastructure.History;
using DevServer.Infrastructure.Storage;
using DevServer.Tests.Support;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DevServer.Tests.History;

/// <summary>
/// Operation History against the real SQLite store (14-SOLUTION_ARCHITECTURE.md §21,
/// CR-12).
/// </summary>
/// <remarks>
/// Exercised through the migration list and a real database file rather than through a
/// double. The behaviour CR-12 fixes is mostly <em>storage</em> behaviour — ordering,
/// retention, what survives a round trip — and a double would simply agree with whatever
/// the implementation happened to do.
/// </remarks>
[Collection(OperationalStoreCollection.Name)]
public sealed class OperationHistoryTests
{
    /// <summary>The instant every entry in these tests is offset from.</summary>
    private static readonly DateTimeOffset Origin = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static PackageId Id(string value)
    {
        Assert.True(PackageId.TryCreate(value, out var id));
        return id.Value;
    }

    private static RestorePointId Point(string value)
    {
        Assert.True(RestorePointId.TryCreate(value, out var id));
        return id.Value;
    }

    /// <summary>A history on its own database file, torn down with the test.</summary>
    private sealed class Fixture : IDisposable
    {
        private readonly TemporaryDirectory _directory;

        private Fixture(TemporaryDirectory directory, IOperationHistory history)
        {
            _directory = directory;
            Store = history;
        }

        public IOperationHistory Store { get; }

        public static async Task<Fixture> OpenAsync()
        {
            var directory = new TemporaryDirectory();
            var paths = new TestAppPaths(directory);
            paths.EnsureDirectories();

            // The real bootstrap, so the table these tests use is the one the migration
            // list creates. A table created here instead would let the migration be
            // wrong and the tests still pass.
            var store = new SqliteOperationalStore(paths, NullLogger<SqliteOperationalStore>.Instance);
            Assert.True((await store.InitializeAsync()).IsSuccess);

            var history = new SqliteOperationHistory(
                paths,
                store,
                NullLogger<SqliteOperationHistory>.Instance);

            return new Fixture(directory, history);
        }

        public void Dispose()
        {
            // The provider pools connections, so the database file stays open after the
            // last one is disposed — and Windows will not delete an open file.
            SqliteConnection.ClearAllPools();
            _directory.Dispose();
        }
    }

    private static OperationHistoryEntry Entry(
        string packageId,
        int minute,
        OperationOutcome outcome = OperationOutcome.Succeeded,
        string? restorePointId = null) => new()
        {
            OperationId = Guid.NewGuid(),
            StartedAt = Origin.AddMinutes(minute),
            CompletedAt = Origin.AddMinutes(minute).AddSeconds(30),
            PackageId = Id(packageId),
            Operation = "install",
            Outcome = outcome,
            RestorePointId = restorePointId is null ? null : Point(restorePointId),
            StepsCompleted = 2,
            StepsTotal = 2,
        };

    private static async Task RecordAsync(Fixture fixture, OperationHistoryEntry entry)
    {
        var result = await fixture.Store.RecordAsync(entry);
        Assert.True(result.IsSuccess);
    }

    /// <summary>Records one entry per minute in <paramref name="minutes"/>.</summary>
    private static async Task SeedAsync(Fixture fixture, string packageId, IEnumerable<int> minutes)
    {
        foreach (var minute in minutes)
        {
            await RecordAsync(fixture, Entry(packageId, minute));
        }
    }

    private static async Task<IReadOnlyList<OperationHistoryEntry>> AllAsync(Fixture fixture)
    {
        var result = await fixture.Store.QueryAsync(new OperationHistoryQuery());
        Assert.True(result.IsSuccess);
        return result.Value!;
    }

    /// <summary>Which minute an entry was seeded at, so assertions can name it.</summary>
    private static int MinuteOf(OperationHistoryEntry entry) =>
        (int)(entry.StartedAt - Origin).TotalMinutes;

    private static async Task<int> CountAsync(Fixture fixture)
    {
        var result = await fixture.Store.CountAsync();
        Assert.True(result.IsSuccess);
        return result.Value;
    }

    // ---- What a row has to survive ----

    [Fact]
    public async Task A_recorded_operation_reads_back_with_every_field_intact()
    {
        using var fixture = await Fixture.OpenAsync();

        var entry = new OperationHistoryEntry
        {
            OperationId = Guid.NewGuid(),
            StartedAt = Origin,
            CompletedAt = Origin.AddMinutes(3),
            PackageId = Id("sample"),
            Version = "8.3.14",
            Operation = "update",
            Outcome = OperationOutcome.PartiallyCompleted,
            ProblemCode = "operation.step_failed",
            DeclarationRevision = "7",
            RestorePointId = Point("restore-42"),
            StepsCompleted = 4,
            StepsTotal = 9,
        };

        await RecordAsync(fixture, entry);

        var stored = Assert.Single(await AllAsync(fixture));

        Assert.Equal(entry, stored);

        // Named separately because these two are the ones CR-12 keeps for Rule 13: the
        // partial-completion report has to outlive the process that produced it, and a
        // round trip that silently dropped them would leave "4 of 9" unanswerable.
        Assert.Equal(4, stored.StepsCompleted);
        Assert.Equal(9, stored.StepsTotal);
    }

    [Fact]
    public async Task An_absent_field_reads_back_absent_rather_than_empty()
    {
        using var fixture = await Fixture.OpenAsync();

        // Install captures no restore point (CR-23) and a success reports no problem.
        // Storing those as empty strings would make "nothing was captured" and "something
        // was captured and it had no name" the same row.
        await RecordAsync(fixture, Entry("sample", 1));

        var stored = Assert.Single(await AllAsync(fixture));

        Assert.Null(stored.Version);
        Assert.Null(stored.ProblemCode);
        Assert.Null(stored.DeclarationRevision);
        Assert.Null(stored.RestorePointId);
    }

    [Fact]
    public async Task Declined_and_refused_are_kept_apart()
    {
        using var fixture = await Fixture.OpenAsync();

        // CR-12: declined is the user answering no; refused is the application declining
        // to run. The second needs no investigation while the first does, so a filter for
        // one must never return the other.
        await RecordAsync(fixture, Entry("sample", 1, OperationOutcome.Declined));
        await RecordAsync(fixture, Entry("sample", 2, OperationOutcome.Refused));

        var declined = await fixture.Store.QueryAsync(
            new OperationHistoryQuery { Outcome = OperationOutcome.Declined });

        var refused = await fixture.Store.QueryAsync(
            new OperationHistoryQuery { Outcome = OperationOutcome.Refused });

        Assert.Equal(OperationOutcome.Declined, Assert.Single(declined.Value!).Outcome);
        Assert.Equal(OperationOutcome.Refused, Assert.Single(refused.Value!).Outcome);
    }

    [Fact]
    public async Task Times_are_returned_in_utc_whatever_offset_they_were_recorded_in()
    {
        using var fixture = await Fixture.OpenAsync();

        var started = new DateTimeOffset(2026, 3, 1, 15, 0, 0, TimeSpan.FromHours(3));

        await RecordAsync(fixture, Entry("sample", 1) with
        {
            StartedAt = started,
            CompletedAt = started.AddMinutes(5),
        });

        var stored = Assert.Single(await AllAsync(fixture));

        // Not merely "the same instant": the offset itself has to be gone. A history that
        // kept the machine's offset would order entries by where the machine was rather
        // than by when they happened, and a laptop crossing a daylight-saving boundary
        // would appear to run operations backwards.
        Assert.Equal(TimeSpan.Zero, stored.StartedAt.Offset);
        Assert.Equal(TimeSpan.Zero, stored.CompletedAt.Offset);
        Assert.Equal(12, stored.StartedAt.Hour);
        Assert.Equal(started.UtcDateTime, stored.StartedAt.UtcDateTime);
    }

    [Fact]
    public async Task One_attempt_can_only_be_recorded_once()
    {
        using var fixture = await Fixture.OpenAsync();

        var entry = Entry("sample", 1);
        await RecordAsync(fixture, entry);

        // A second row for the same attempt would make "how many times did this run"
        // unanswerable, which is the question the history exists to answer.
        var second = await fixture.Store.RecordAsync(entry);

        Assert.False(second.IsSuccess);
        Assert.Contains(second.Problems, p => p.Code == ProblemCodes.HistoryWriteFailed);
        Assert.Single(await AllAsync(fixture));
    }

    [Fact]
    public async Task A_write_that_cannot_reach_the_store_is_reported_as_a_failure()
    {
        using var directory = new TemporaryDirectory();
        var paths = new TestAppPaths(directory);
        paths.EnsureDirectories();

        // Never initialized, so there is no schema to write into. CR-12 makes this an
        // operation failure rather than something to swallow the way a lost log line is:
        // an operation whose history was not written is one the user cannot be told
        // about afterwards.
        var store = new SqliteOperationalStore(paths, NullLogger<SqliteOperationalStore>.Instance);

        var history = new SqliteOperationHistory(
            paths,
            store,
            NullLogger<SqliteOperationHistory>.Instance);

        var result = await history.RecordAsync(Entry("sample", 1));

        Assert.False(result.IsSuccess);
        Assert.Contains(result.Problems, p => p.Code == ProblemCodes.HistoryWriteFailed);
    }

    // ---- Reading ----

    [Fact]
    public async Task Entries_come_back_newest_first_and_filtered_to_one_package()
    {
        using var fixture = await Fixture.OpenAsync();

        await SeedAsync(fixture, "alpha", [1, 3, 5]);
        await SeedAsync(fixture, "beta", [2, 4]);

        var result = await fixture.Store.QueryAsync(
            new OperationHistoryQuery { PackageId = Id("alpha") });

        Assert.True(result.IsSuccess);
        Assert.Equal(new[] { 5, 3, 1 }, result.Value!.Select(MinuteOf));
    }

    [Fact]
    public async Task A_limit_takes_the_newest_entries_not_the_first_written()
    {
        using var fixture = await Fixture.OpenAsync();

        await SeedAsync(fixture, "alpha", [1, 2, 3, 4, 5]);

        var result = await fixture.Store.QueryAsync(new OperationHistoryQuery { Limit = 2 });

        Assert.Equal(new[] { 5, 4 }, result.Value!.Select(MinuteOf));
    }

    // ---- Retention (CR-12) ----

    [Fact]
    public void The_retention_bound_is_a_thousand_entries()
    {
        // Pinned because the number is a decision, not an implementation detail: CR-12
        // chose a count over an age precisely so the bound tracks use rather than
        // calendar time, and changing it silently changes how much of the record a
        // machine keeps.
        Assert.Equal(1000, OperationHistoryRetention.DefaultMaximumEntries);
        Assert.Equal(1000, new OperationHistoryRetention().MaximumEntries);
    }

    [Fact]
    public async Task Writing_past_the_bound_does_not_prune()
    {
        using var fixture = await Fixture.OpenAsync();

        await SeedAsync(fixture, "alpha", Enumerable.Range(1, 12));

        // CR-12: pruning runs at startup, never on the write path. A write that also
        // deleted could fail while deleting, and the operation reported as failed would
        // be the one the user just asked for, for a reason that had nothing to do with it.
        Assert.Equal(12, await CountAsync(fixture));

        var removed = await fixture.Store.PruneAsync(
            new OperationHistoryRetention { MaximumEntries = 10 });

        Assert.Equal(2, removed.Value);
        Assert.Equal(10, await CountAsync(fixture));
    }

    [Fact]
    public async Task Pruning_drops_the_oldest_first_and_stops_at_the_bound()
    {
        using var fixture = await Fixture.OpenAsync();

        await SeedAsync(fixture, "alpha", Enumerable.Range(1, 15));

        var removed = await fixture.Store.PruneAsync(
            new OperationHistoryRetention { MaximumEntries = 10 });

        Assert.Equal(5, removed.Value);

        var remaining = (await AllAsync(fixture)).Select(MinuteOf).ToArray();

        // Exactly the bound, and exactly the newest ten. Stopping short would leave the
        // history unbounded; going further would discard record the bound did not ask for.
        Assert.Equal(10, remaining.Length);
        Assert.Equal(Enumerable.Range(6, 10).Reverse(), remaining);
    }

    [Fact]
    public async Task Pruning_a_history_within_its_bound_removes_nothing()
    {
        using var fixture = await Fixture.OpenAsync();

        await SeedAsync(fixture, "alpha", Enumerable.Range(1, 4));

        var removed = await fixture.Store.PruneAsync(
            new OperationHistoryRetention { MaximumEntries = 10 });

        Assert.Equal(0, removed.Value);
        Assert.Equal(4, await CountAsync(fixture));
    }

    [Fact]
    public async Task An_entry_a_live_restore_point_references_survives_pruning()
    {
        using var fixture = await Fixture.OpenAsync();

        // The oldest entry is the one that would go first, and it is the one that must not.
        await RecordAsync(fixture, Entry("alpha", 1, restorePointId: "restore-1"));
        await SeedAsync(fixture, "alpha", Enumerable.Range(2, 11));

        var removed = await fixture.Store.PruneAsync(new OperationHistoryRetention
        {
            MaximumEntries = 10,
            LiveRestorePointIds = [Point("restore-1")],
        });

        var remaining = (await AllAsync(fixture)).Select(MinuteOf).ToArray();

        // Pruning a referenced entry would leave a restore point the user can be offered
        // but that nothing can explain — no operation, no Package, no time. So the next
        // two oldest go instead.
        Assert.Equal(2, removed.Value);
        Assert.Contains(1, remaining);
        Assert.DoesNotContain(2, remaining);
        Assert.DoesNotContain(3, remaining);
        Assert.Equal(10, remaining.Length);
    }

    [Fact]
    public async Task An_entry_whose_restore_point_is_gone_is_pruned_like_any_other()
    {
        using var fixture = await Fixture.OpenAsync();

        await RecordAsync(fixture, Entry("alpha", 1, restorePointId: "restore-released"));
        await SeedAsync(fixture, "alpha", Enumerable.Range(2, 11));

        // A point released on success (CR-23) protects nothing. The exemption is about
        // points that still exist, not about entries that once had one — otherwise the
        // history would fill with permanently exempt rows and the bound would decay.
        var removed = await fixture.Store.PruneAsync(new OperationHistoryRetention
        {
            MaximumEntries = 10,
            LiveRestorePointIds = [Point("restore-something-else")],
        });

        var remaining = (await AllAsync(fixture)).Select(MinuteOf).ToArray();

        Assert.Equal(2, removed.Value);
        Assert.DoesNotContain(1, remaining);
    }

    [Fact]
    public async Task The_most_recent_entry_for_a_still_installed_package_survives_pruning()
    {
        using var fixture = await Fixture.OpenAsync();

        // Everything for "alpha" is old enough to be pruned; "beta" fills the newest half.
        await SeedAsync(fixture, "alpha", Enumerable.Range(1, 5));
        await SeedAsync(fixture, "beta", Enumerable.Range(6, 15));

        var result = await fixture.Store.PruneAsync(new OperationHistoryRetention
        {
            MaximumEntries = 10,
            InstalledPackageIds = [Id("alpha")],
        });

        var remaining = await AllAsync(fixture);
        var minutes = remaining.Select(MinuteOf).ToArray();

        // Minute 5 is the record of how the copy of "alpha" now on disk got there.
        // Pruning it leaves an installed Package whose arrival nothing can account for.
        Assert.Equal(10, result.Value);
        Assert.Contains(5, minutes);
        Assert.Equal(Id("alpha"), remaining.Single(e => MinuteOf(e) == 5).PackageId);

        // Only the most recent one is exempt — the older "alpha" entries go first, and the
        // shortfall is made up from the oldest "beta" entries rather than left unpruned.
        Assert.DoesNotContain(1, minutes);
        Assert.DoesNotContain(4, minutes);
        Assert.DoesNotContain(6, minutes);
        Assert.Equal(10, minutes.Length);
    }

    [Fact]
    public async Task A_package_that_is_no_longer_installed_keeps_no_entry_back()
    {
        using var fixture = await Fixture.OpenAsync();

        await SeedAsync(fixture, "alpha", Enumerable.Range(1, 5));
        await SeedAsync(fixture, "beta", Enumerable.Range(6, 15));

        // Nothing is installed, so nothing is exempt. The exemption belongs to the
        // Package on disk, not to the Package that was once mentioned.
        var result = await fixture.Store.PruneAsync(
            new OperationHistoryRetention { MaximumEntries = 10 });

        var minutes = (await AllAsync(fixture)).Select(MinuteOf).ToArray();

        Assert.Equal(10, result.Value);
        Assert.Equal(Enumerable.Range(11, 10).Reverse(), minutes);
    }

    [Fact]
    public async Task Exemptions_win_over_the_bound_when_they_cannot_both_be_met()
    {
        using var fixture = await Fixture.OpenAsync();

        await RecordAsync(fixture, Entry("alpha", 1, restorePointId: "restore-1"));
        await RecordAsync(fixture, Entry("alpha", 2, restorePointId: "restore-2"));
        await RecordAsync(fixture, Entry("alpha", 3, restorePointId: "restore-3"));

        // CR-12 states the exemptions unconditionally. When honouring them means staying
        // above the bound, the history stays above the bound: dropping an entry that
        // explains a live restore point to satisfy a housekeeping number would trade a
        // fact the user needs for disk space they are not short of.
        var removed = await fixture.Store.PruneAsync(new OperationHistoryRetention
        {
            MaximumEntries = 1,
            LiveRestorePointIds = [Point("restore-1"), Point("restore-2"), Point("restore-3")],
        });

        Assert.Equal(0, removed.Value);
        Assert.Equal(3, await CountAsync(fixture));
    }
}
