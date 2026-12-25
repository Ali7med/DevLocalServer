using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.EnvironmentManager;
using DevServer.Core.Results;
using DevServer.Infrastructure.Storage;
using DevServer.Tests.Support;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DevServer.Tests.Storage;

/// <summary>
/// Development Environments against the real SQLite store (`05`, CR-2, CR-24).
/// </summary>
/// <remarks>
/// Exercised through the migration list and a real database file rather than through a
/// double. What is being fixed here is <em>storage</em> behaviour — what survives a round
/// trip, what two Environments sharing a Package do to each other, what a duplicate does,
/// and above all what the schema does <b>not</b> hold — and a double would simply agree
/// with whatever the implementation happened to do.
/// </remarks>
[Collection(OperationalStoreCollection.Name)]
public sealed class EnvironmentStoreTests
{
    /// <summary>The instant every Environment in these tests is created at.</summary>
    private static readonly DateTimeOffset Origin = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static EnvironmentId Id(string value)
    {
        Assert.True(EnvironmentId.TryCreate(value, out var id));
        return id.Value;
    }

    private static PackageId Package(string value)
    {
        Assert.True(PackageId.TryCreate(value, out var id));
        return id.Value;
    }

    /// <summary>A store on its own database file, torn down with the test.</summary>
    private sealed class Fixture : IDisposable
    {
        private readonly TemporaryDirectory _directory;
        private readonly TestAppPaths _paths;

        private Fixture(TemporaryDirectory directory, TestAppPaths paths, IEnvironmentStore store)
        {
            _directory = directory;
            _paths = paths;
            Store = store;
        }

        public IEnvironmentStore Store { get; }

        /// <summary>The database the migration list created.</summary>
        /// <remarks>
        /// Obtained at run time. A literal drive letter in a test passes on the machine that
        /// wrote it and fails on every other one.
        /// </remarks>
        public string DatabaseFile => _paths.OperationalStoreFile;

        public static async Task<Fixture> OpenAsync()
        {
            var directory = new TemporaryDirectory();
            var paths = new TestAppPaths(directory);
            paths.EnsureDirectories();

            var store = await OpenStoreAsync(paths);

            return new Fixture(directory, paths, store);
        }

        /// <summary>A second store, freshly constructed over the same database file.</summary>
        /// <remarks>
        /// This is the application restarting. A store that answered from state held in
        /// memory would pass every other test here and lose every defined Environment the
        /// first time the process ended.
        /// </remarks>
        public Task<IEnvironmentStore> ReopenAsync() => OpenStoreAsync(_paths);

        private static async Task<IEnvironmentStore> OpenStoreAsync(TestAppPaths paths)
        {
            // The real bootstrap, so the tables these tests use are the ones the migration
            // list creates. Tables created here instead would let the migration be wrong and
            // the tests still pass — and the no-status assertion below would then be
            // asserting about a schema this file wrote.
            var operational = new SqliteOperationalStore(paths, NullLogger<SqliteOperationalStore>.Instance);
            Assert.True((await operational.InitializeAsync()).IsSuccess);

            return new SqliteEnvironmentStore(
                paths,
                operational,
                NullLogger<SqliteEnvironmentStore>.Instance);
        }

        public void Dispose()
        {
            // The provider pools connections, so the database file stays open after the last
            // one is disposed — and Windows will not delete an open file.
            SqliteConnection.ClearAllPools();
            _directory.Dispose();
        }
    }

    private static DevelopmentEnvironment Define(
        string environmentId,
        string name = "PHP stack",
        IReadOnlyList<SuppliedPackage>? supplies = null,
        DateTimeOffset? createdAt = null) => new()
        {
            Id = Id(environmentId),
            Name = name,
            Supplies = supplies ?? [Supplies("sample", "1.0.0")],
            CreatedAt = createdAt ?? Origin,
        };

    [Fact]
    public async Task Another_version_and_name_are_written_over_the_ones_there_and_nothing_else_changes()
    {
        using var fixture = await Fixture.OpenAsync();
        await AddAsync(fixture, Define("one", "PHP 8.5.9", [Supplies("php", "8.5.9"), Supplies("nginx", "1.0")]));
        await AddAsync(fixture, Define("two", "Other", [Supplies("php", "8.5.9")]));

        var changed = Define("one", "PHP 8.5.14", [Supplies("php", "8.5.14"), Supplies("nginx", "1.0")]);
        Assert.True((await fixture.Store.ReplaceAsync(changed)).IsSuccess);

        var read = (await (await fixture.ReopenAsync()).GetAsync(Id("one"))).Value!;
        Assert.Equal("PHP 8.5.14", read.Name);
        Assert.Equal(changed.Supplies, read.Supplies);
        Assert.Equal(Origin, read.CreatedAt);
        Assert.Equal([Supplies("php", "8.5.9")], (await GetAsync(fixture, "two")).Supplies);

        var absent = await fixture.Store.ReplaceAsync(Define("three"));
        Assert.Equal(ProblemCodes.EnvironmentNotFound, Assert.Single(absent.Problems).Code);
        Assert.Equal(2, (await fixture.Store.GetAllAsync()).Count);
    }

    private static SuppliedPackage Supplies(string packageId, string version) =>
        new() { PackageId = Package(packageId), Version = version };

    private static async Task AddAsync(Fixture fixture, DevelopmentEnvironment environment)
    {
        var result = await fixture.Store.AddAsync(environment);
        Assert.True(result.IsSuccess);
    }

    private static async Task<DevelopmentEnvironment> GetAsync(Fixture fixture, string environmentId)
    {
        var result = await fixture.Store.GetAsync(Id(environmentId));

        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Value);

        return result.Value;
    }

    /// <summary>Compares two Environments field by field.</summary>
    /// <remarks>
    /// Not <c>Assert.Equal(expected, actual)</c>: <see cref="DevelopmentEnvironment"/> is a
    /// record, and its synthesized equality compares <c>Supplies</c> by reference, so a
    /// whole-record comparison would fail for two identical lists and pass for none. The
    /// supplied Packages are compared as a sequence, which is what makes order part of the
    /// assertion rather than an accident.
    /// </remarks>
    private static void AssertSame(DevelopmentEnvironment expected, DevelopmentEnvironment actual)
    {
        Assert.Equal(expected.Id, actual.Id);
        Assert.Equal(expected.Name, actual.Name);
        Assert.Equal(expected.CreatedAt, actual.CreatedAt);
        Assert.Equal(
            expected.Supplies.Select(s => $"{s.PackageId.Value} {s.Version}"),
            actual.Supplies.Select(s => $"{s.PackageId.Value} {s.Version}"));
    }

    /// <summary>The columns a table actually has, read from the database itself.</summary>
    /// <remarks>
    /// Read through <c>PRAGMA table_info</c> rather than compared against the migration's
    /// text, so this describes the schema a machine ends up with rather than the string this
    /// build happens to ship. The table name is a literal from this file and never input —
    /// a pragma cannot take a parameter, so anything else here would be a place a value
    /// could reach the statement.
    /// </remarks>
    private static IReadOnlyList<string> ColumnsOf(Fixture fixture, string table)
    {
        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = fixture.DatabaseFile,
            Mode = SqliteOpenMode.ReadOnly,
        }.ToString();

        using var connection = new SqliteConnection(connectionString);
        connection.Open();

        using var command = connection.CreateCommand();
        command.CommandText = $"PRAGMA table_info({table});";

        using var reader = command.ExecuteReader();

        var columns = new List<string>();

        while (reader.Read())
        {
            columns.Add(reader.GetString(1));
        }

        return columns;
    }

    // ---- What a definition has to survive ----

    [Fact]
    public async Task An_environment_reads_back_with_its_identity_name_creation_time_and_every_supplied_package()
    {
        using var fixture = await Fixture.OpenAsync();

        var environment = Define(
            "a1b2c3d4",
            name: "PHP 8.3 stack",
            supplies:
            [
                Supplies("sample", "8.3.14"),
                Supplies("other", "11.4.2"),
                Supplies("third", "7.2.4"),
            ]);

        await AddAsync(fixture, environment);

        AssertSame(environment, await GetAsync(fixture, "a1b2c3d4"));
    }

    [Fact]
    public async Task Supplied_packages_come_back_in_the_order_the_definition_named_them()
    {
        using var fixture = await Fixture.OpenAsync();

        // Deliberately not alphabetical. An Environment whose Packages reordered themselves
        // between two screens reads as an Environment somebody changed, and the user would
        // go looking for the change.
        IReadOnlyList<SuppliedPackage> supplies =
        [
            Supplies("zebra", "1.0.0"),
            Supplies("alpha", "2.0.0"),
            Supplies("middle", "3.0.0"),
        ];

        await AddAsync(fixture, Define("a1b2c3d4", supplies: supplies));

        Assert.Equal(
            new[] { "zebra", "alpha", "middle" },
            (await GetAsync(fixture, "a1b2c3d4")).Supplies.Select(s => s.PackageId.Value));
    }

    [Fact]
    public async Task A_non_ascii_version_and_a_name_with_a_space_and_a_quote_survive_the_round_trip()
    {
        using var fixture = await Fixture.OpenAsync();

        // The name is the user's, and `05` puts no constraint on it at all — it is not an
        // identifier, so an apostrophe and a space are ordinary content. The apostrophe is
        // what a value pasted into SQL rather than passed as a parameter breaks on, and the
        // Arabic version string is what a column that assumed ASCII loses silently. A
        // version that came back altered would be compared against an installed version and
        // never match, so the Environment would report Incomplete for a Package that is
        // installed exactly as asked.
        var environment = Define(
            "a1b2c3d4",
            name: "O'Brien's stack, v2 — الإصدار \"الأول\"",
            supplies: [Supplies("sample", "8.3.14-تجريبي"), Supplies("other", "1.0.0-α+build")]);

        await AddAsync(fixture, environment);

        AssertSame(environment, await GetAsync(fixture, "a1b2c3d4"));
    }

    [Fact]
    public async Task An_environment_that_supplies_nothing_reads_back_with_an_empty_list()
    {
        using var fixture = await Fixture.OpenAsync();

        // `05` admits an incomplete Environment on purpose, so this is an ordinary state and
        // not an anomaly: refusing it would make the order of work the user's problem. The
        // Environment still has to come back — dropping it because it supplies nothing would
        // hide a definition the user can see they created.
        await AddAsync(fixture, Define("a1b2c3d4", supplies: []));

        Assert.Empty((await GetAsync(fixture, "a1b2c3d4")).Supplies);
    }

    [Fact]
    public async Task The_creation_time_comes_back_in_utc_whatever_offset_it_was_recorded_in()
    {
        using var fixture = await Fixture.OpenAsync();

        var createdAt = new DateTimeOffset(2026, 3, 1, 15, 0, 0, TimeSpan.FromHours(3));

        await AddAsync(fixture, Define("a1b2c3d4", createdAt: createdAt));

        var stored = await GetAsync(fixture, "a1b2c3d4");

        // Not merely "the same instant": the offset itself has to be gone, because the
        // stored text is what orders every table in this database. A laptop carried across a
        // daylight-saving boundary would otherwise appear to have created things backwards.
        Assert.Equal(TimeSpan.Zero, stored.CreatedAt.Offset);
        Assert.Equal(12, stored.CreatedAt.Hour);
        Assert.Equal(createdAt.UtcDateTime, stored.CreatedAt.UtcDateTime);
    }

    // ---- The schema, asserted structurally ----

    [Fact]
    public async Task No_column_records_a_status_or_a_project()
    {
        using var fixture = await Fixture.OpenAsync();

        var environment = ColumnsOf(fixture, "DevelopmentEnvironment");
        var supplied = ColumnsOf(fixture, "EnvironmentSuppliedPackage");

        // Asserted against the whole column list rather than by searching it for a name, so
        // a column added for any reason fails here rather than passing review. Status is
        // derived, never stored (§21, CR-24): a stored status is correct until someone
        // removes a Package, and is thereafter a record asserting Ready about an Environment
        // that is not — wrong in a way nothing corrects and nobody sees, because the row
        // looks exactly as it did when it was true.
        Assert.Equal(new[] { "EnvironmentId", "Name", "CreatedAt", "IsAutomatic" }, environment);
        Assert.Equal(new[] { "EnvironmentId", "PackageId", "Version", "Ordinal" }, supplied);

        // And the same rule stated the way it would be broken, so the failure names the rule
        // rather than only the difference: no column is named for a status, a state, or a
        // Project. CR-24 makes the reference run Project → Environment and only that way; a
        // stored back-reference would have to be maintained and would be wrong from the
        // first time a Project was removed.
        foreach (var column in environment.Concat(supplied))
        {
            foreach (var forbidden in new[] { "status", "state", "project" })
            {
                Assert.DoesNotContain(forbidden, column, StringComparison.OrdinalIgnoreCase);
            }
        }
    }

    // ---- Two Environments sharing one Package (CR-24) ----

    [Fact]
    public async Task Two_environments_supplying_the_same_package_do_not_interfere()
    {
        using var fixture = await Fixture.OpenAsync();

        await AddAsync(fixture, Define(
            "a1b2c3d4",
            name: "First",
            supplies: [Supplies("sample", "8.3.14")]));

        await AddAsync(fixture, Define(
            "e5f6a7b8",
            name: "Second",
            supplies: [Supplies("sample", "8.4.1"), Supplies("other", "11.4.2")]));

        // Sharing a Package between Environments is the ordinary case — it is what CR-24
        // assumes when it says several Projects may share one Environment. A key on the
        // Package alone would have made the second definition either fail or overwrite the
        // first, and one of the two Environments would then supply a version nobody chose.
        Assert.Equal("8.3.14", Assert.Single((await GetAsync(fixture, "a1b2c3d4")).Supplies).Version);

        var second = await GetAsync(fixture, "e5f6a7b8");

        Assert.Equal(new[] { "8.4.1", "11.4.2" }, second.Supplies.Select(s => s.Version));
    }

    [Fact]
    public async Task Removing_one_environment_leaves_the_other_and_its_rows_intact()
    {
        using var fixture = await Fixture.OpenAsync();

        var kept = Define(
            "e5f6a7b8",
            name: "Second",
            supplies: [Supplies("sample", "8.4.1"), Supplies("other", "11.4.2")]);

        await AddAsync(fixture, Define("a1b2c3d4", supplies: [Supplies("sample", "8.3.14")]));
        await AddAsync(fixture, kept);

        Assert.True((await fixture.Store.RemoveAsync(Id("a1b2c3d4"))).IsSuccess);

        // The supplied Packages are asserted as well as the Environment, because a cascade
        // keyed on the Package rather than on the Environment would take the survivor's rows
        // with it — leaving an Environment that validates as Ready while supplying nothing.
        AssertSame(kept, await GetAsync(fixture, "e5f6a7b8"));

        var gone = await fixture.Store.GetAsync(Id("a1b2c3d4"));

        Assert.False(gone.IsSuccess);
        Assert.Contains(gone.Problems, p => p.Code == ProblemCodes.EnvironmentNotFound);
    }

    // ---- Writing ----

    [Fact]
    public async Task Supplying_the_same_package_twice_is_reported_and_stores_nothing()
    {
        using var fixture = await Fixture.OpenAsync();

        var result = await fixture.Store.AddAsync(Define(
            "a1b2c3d4",
            supplies: [Supplies("sample", "8.3.14"), Supplies("sample", "8.4.1")]));

        // Reported rather than deduplicated: the caller needs to know their edit did not
        // take. Keeping one of the two versions would answer a question the user asked badly
        // by choosing for them, and the Environment would then supply a version nobody
        // selected — while looking, on every screen afterwards, exactly as intended. It is
        // also precisely EnvironmentStatus.Invalid, which is fixed by editing a definition
        // the user was never shown was wrong.
        Assert.False(result.IsSuccess);
        Assert.Contains(result.Problems, p => p.Code == ProblemCodes.EnvironmentDuplicateSuppliedPackage);

        // And nothing is written: a half-stored definition would be an Environment supplying
        // one of the two Packages, which is neither what was asked for nor a state the user
        // can recognize.
        Assert.Empty(await fixture.Store.GetAllAsync());
    }

    [Fact]
    public async Task Defining_the_same_identity_twice_is_reported_and_leaves_the_first_definition()
    {
        using var fixture = await Fixture.OpenAsync();

        var first = Define("a1b2c3d4", name: "First", supplies: [Supplies("sample", "8.3.14")]);
        await AddAsync(fixture, first);

        var again = Define("a1b2c3d4", name: "Second", supplies: [Supplies("other", "11.4.2")]);

        var second = await fixture.Store.AddAsync(again);

        // Never overwritten. Overwriting would replace the supplied Packages of an
        // Environment several Projects may be resolving against right now, from a call that
        // believed it was creating a new one — and nothing would say which Projects had just
        // changed.
        Assert.False(second.IsSuccess);
        Assert.Contains(second.Problems, p => p.Code == ProblemCodes.EnvironmentAlreadyDefined);

        AssertSame(first, await GetAsync(fixture, "a1b2c3d4"));
    }

    [Fact]
    public async Task The_double_reports_a_duplicate_supplied_package_exactly_as_the_real_store_does()
    {
        using var fixture = await Fixture.OpenAsync();

        var environment = Define(
            "a1b2c3d4",
            supplies: [Supplies("sample", "8.3.14"), Supplies("sample", "8.4.1")]);

        var fake = new FakeEnvironmentStore();

        var real = await fixture.Store.AddAsync(environment);
        var doubled = await fake.AddAsync(environment);

        // Asserted against each other rather than against a literal, so the two cannot drift
        // apart without this failing. A double that accepts what the store refuses lets every
        // workflow test that supplies one Package twice pass, and the defect is found on a
        // user's machine — where the Environment is Invalid and the edit that caused it was
        // never reported.
        Assert.Equal(real.IsSuccess, doubled.IsSuccess);
        Assert.False(doubled.IsSuccess);
        Assert.Equal(
            real.Problems.Select(p => p.Code),
            doubled.Problems.Select(p => p.Code));

        Assert.Empty(await fake.GetAllAsync());
    }

    [Fact]
    public async Task Removing_an_environment_that_is_not_there_succeeds()
    {
        using var fixture = await Fixture.OpenAsync();

        await AddAsync(fixture, Define("a1b2c3d4"));

        // Rule 12: the same operation under the same conditions produces the same result. A
        // deletion resumed after an interrupted run reaches this call with the row already
        // gone, and reporting that as a failure would turn finished work into work the user
        // is told to investigate.
        Assert.True((await fixture.Store.RemoveAsync(Id("e5f6a7b8"))).IsSuccess);

        Assert.Single(await fixture.Store.GetAllAsync());
    }

    [Fact]
    public async Task A_write_that_cannot_reach_the_store_is_reported_as_a_failure()
    {
        using var directory = new TemporaryDirectory();
        var paths = new TestAppPaths(directory);
        paths.EnsureDirectories();

        // Never initialized, so there is no schema to write into. Swallowing this would let
        // an Environment be reported as created while nothing recorded it, and the Project
        // assigned to it would point at nothing.
        var operational = new SqliteOperationalStore(paths, NullLogger<SqliteOperationalStore>.Instance);

        var store = new SqliteEnvironmentStore(
            paths,
            operational,
            NullLogger<SqliteEnvironmentStore>.Instance);

        var result = await store.AddAsync(new DevelopmentEnvironment
        {
            Id = Id("a1b2c3d4"),
            Name = "PHP stack",
            Supplies = [],
            CreatedAt = Origin,
        });

        Assert.False(result.IsSuccess);
        Assert.Contains(result.Problems, p => p.Code == ProblemCodes.EnvironmentWriteFailed);
    }

    // ---- Reading ----

    [Fact]
    public async Task An_unknown_identifier_is_a_reported_absence()
    {
        using var fixture = await Fixture.OpenAsync();

        await AddAsync(fixture, Define("a1b2c3d4"));

        var result = await fixture.Store.GetAsync(Id("e5f6a7b8"));

        // Not an exception, and not an Environment that supplies nothing. Supplying nothing
        // is Incomplete and is fixed by installing a Package; an identifier nothing answers
        // to means a Project points at something that no longer exists — and only one of
        // those two is fixed by editing an Environment.
        Assert.False(result.IsSuccess);
        Assert.Null(result.Value);
        Assert.Contains(result.Problems, p => p.Code == ProblemCodes.EnvironmentNotFound);
    }

    [Fact]
    public async Task Every_environment_is_returned_together_by_name()
    {
        using var fixture = await Fixture.OpenAsync();

        await AddAsync(fixture, Define("a1b2c3d4", name: "Node stack"));
        await AddAsync(fixture, Define("e5f6a7b8", name: "Legacy stack"));
        await AddAsync(fixture, Define("c9d0e1f2", name: "Legacy stack"));

        var all = await fixture.Store.GetAllAsync();

        // By name, with the identifier breaking the tie. `05` lets two Environments share a
        // name, and rows the engine considers equal may arrive interleaved — which would
        // split one Environment's supplied Packages across two results (Rule 12).
        Assert.Equal(3, all.Count);
        Assert.Equal(
            new[] { "Legacy stack", "Legacy stack", "Node stack" },
            all.Select(e => e.Name));
        Assert.Equal(
            new[] { "a1b2c3d4", "c9d0e1f2", "e5f6a7b8" },
            all.Select(e => e.Id.Value).Order());
    }

    [Fact]
    public async Task What_one_store_wrote_a_newly_constructed_one_reads()
    {
        using var fixture = await Fixture.OpenAsync();

        var environment = Define(
            "a1b2c3d4",
            name: "PHP 8.3 stack",
            supplies: [Supplies("sample", "8.3.14"), Supplies("other", "11.4.2")]);

        await AddAsync(fixture, environment);

        // The application restarting. A store that answered from memory would pass every
        // other test here and lose every defined Environment the first time the process
        // ended — after which every Project assigned to one points at nothing.
        var reopened = await fixture.ReopenAsync();

        var read = await reopened.GetAsync(Id("a1b2c3d4"));

        Assert.True(read.IsSuccess);
        AssertSame(environment, read.Value!);
    }

    [Fact]
    public async Task A_store_that_was_never_initialized_reads_back_as_empty_and_reports_a_lookup()
    {
        using var directory = new TemporaryDirectory();
        var paths = new TestAppPaths(directory);
        paths.EnsureDirectories();

        var operational = new SqliteOperationalStore(paths, NullLogger<SqliteOperationalStore>.Instance);

        var store = new SqliteEnvironmentStore(
            paths,
            operational,
            NullLogger<SqliteEnvironmentStore>.Instance);

        // The listing has nowhere to report, so it answers empty and logs — the same
        // weakness the installed-package store carries, and the reason anything that has to
        // tell "none defined" from "could not be read" asks about a specific Environment
        // instead, which reports both.
        Assert.Empty(await store.GetAllAsync());

        var result = await store.GetAsync(Id("a1b2c3d4"));

        Assert.False(result.IsSuccess);
        Assert.Contains(result.Problems, p => p.Code == ProblemCodes.EnvironmentReadFailed);
    }

    // ---- Who made it ----

    [Fact]
    public async Task Who_made_an_environment_is_kept_and_told_by_its_name_for_one_from_an_earlier_version()
    {
        using var fixture = await Fixture.OpenAsync();
        SuppliedPackage[] parts = [new() { PackageId = Package("php"), Version = "8.6.1" }, new() { PackageId = Package("nginx"), Version = "1.31.3" }];
        await AddAsync("made", "PHP 8.6.1, nginx 1.31.3", true);
        await AddAsync("own", "PHP 8.6.1, nginx 1.31.3", false);
        await AddAsync("old", "PHP 8.6.1, nginx 1.31.3", false);
        await AddAsync("old-own", "My own", false);

        using (var connection = new SqliteConnection($"Data Source={fixture.DatabaseFile}"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "UPDATE DevelopmentEnvironment SET IsAutomatic = NULL WHERE EnvironmentId LIKE 'old%';";
            command.ExecuteNonQuery();
        }

        var store = await fixture.ReopenAsync();
        Assert.Equal(["made", "old"], (await store.GetAllAsync()).Where(environment => environment.IsAutomatic).Select(environment => environment.Id.Value).Order());

        // Whoever gives it a name wants to keep it.
        var old = (await store.GetAsync(Id("old"))).Value!;
        await store.ReplaceAsync(old with { IsAutomatic = false });
        Assert.False((await store.GetAsync(Id("old"))).Value!.IsAutomatic);

        async Task AddAsync(string id, string name, bool isAutomatic) => Assert.True((await fixture.Store.AddAsync(
            new DevelopmentEnvironment { Id = Id(id), Name = name, Supplies = parts, CreatedAt = Origin, IsAutomatic = isAutomatic })).IsSuccess);
    }

    // ---- The identity itself ----

    [Theory]
    [InlineData("..")]
    [InlineData("../../windows")]
    [InlineData("..\\..\\windows")]
    [InlineData("a/b")]
    [InlineData("a\\b")]
    [InlineData("a.b")]
    [InlineData("C:")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("-leading")]
    [InlineData("trailing-")]
    [InlineData("Upper")]
    public void An_identifier_that_could_traverse_a_path_is_refused(string candidate)
    {
        // Refused at the boundary rather than defended against at every use. This value is
        // written to the store, appears in a reported problem, and is the kind of value that
        // later becomes part of a path — an export folder, a log file per Environment. A dot
        // is refused outright, unlike PackageId which has to admit one: an Environment
        // identifier is minted by this application and never authored, so without dots '..'
        // is not expressible at all rather than merely checked for.
        Assert.False(EnvironmentId.TryCreate(candidate, out var id));
        Assert.Null(id);
    }

    [Theory]
    [InlineData("a1b2c3d4")]
    [InlineData("php-83-stack")]
    [InlineData("0")]
    public void An_ordinary_identifier_is_accepted(string candidate)
    {
        Assert.True(EnvironmentId.TryCreate(candidate, out var id));
        Assert.Equal(candidate, id.Value.Value);
    }

    [Fact]
    public void A_minted_identifier_is_one_this_type_accepts()
    {
        // The factory and the validator have to agree. A factory that could emit a value its
        // own validator rejects would fail at the store, long after the call that produced
        // it — and the Environment the user just created would be the one that vanished.
        var minted = EnvironmentId.New();

        Assert.True(EnvironmentId.TryCreate(minted.Value, out var reparsed));
        Assert.Equal(minted, reparsed.Value);
        Assert.NotEqual(minted, EnvironmentId.New());
    }
}
