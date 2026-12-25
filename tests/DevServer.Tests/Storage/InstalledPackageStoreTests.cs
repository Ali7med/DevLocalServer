using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Results;
using DevServer.Infrastructure.Storage;
using DevServer.Tests.Support;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DevServer.Tests.Storage;

/// <summary>
/// The installed-package record against the real SQLite store
/// (14-SOLUTION_ARCHITECTURE.md §10.4).
/// </summary>
/// <remarks>
/// Exercised through the migration list and a real database file rather than through a
/// double. What §10.4 fixes is <em>storage</em> behaviour — what survives a round trip,
/// what two versions of one Package do to each other, what a duplicate does — and a
/// double would simply agree with whatever the implementation happened to do.
/// </remarks>
[Collection(OperationalStoreCollection.Name)]
public sealed class InstalledPackageStoreTests
{
    /// <summary>The instant every record in these tests is offset from.</summary>
    private static readonly DateTimeOffset Origin = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static PackageId Id(string value)
    {
        Assert.True(PackageId.TryCreate(value, out var id));
        return id.Value;
    }

    /// <summary>A store on its own database file, torn down with the test.</summary>
    private sealed class Fixture : IDisposable
    {
        private readonly TemporaryDirectory _directory;
        private readonly TestAppPaths _paths;

        private Fixture(TemporaryDirectory directory, TestAppPaths paths, IInstalledPackageStore store)
        {
            _directory = directory;
            _paths = paths;
            Store = store;
        }

        public IInstalledPackageStore Store { get; }

        /// <summary>The temporary root every path in these tests is built under.</summary>
        /// <remarks>
        /// Obtained at run time. A literal drive letter in a test passes on the machine
        /// that wrote it and fails on every other one.
        /// </remarks>
        public string Root => _directory.Path;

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
        /// memory would pass every other test here and lose the whole inventory the first
        /// time the process ended.
        /// </remarks>
        public Task<IInstalledPackageStore> ReopenAsync() => OpenStoreAsync(_paths);

        private static async Task<IInstalledPackageStore> OpenStoreAsync(TestAppPaths paths)
        {
            // The real bootstrap, so the tables these tests use are the ones the migration
            // list creates. Tables created here instead would let the migration be wrong
            // and the tests still pass.
            var operational = new SqliteOperationalStore(paths, NullLogger<SqliteOperationalStore>.Instance);
            Assert.True((await operational.InitializeAsync()).IsSuccess);

            return new SqliteInstalledPackageStore(
                paths,
                operational,
                NullLogger<SqliteInstalledPackageStore>.Instance);
        }

        public void Dispose()
        {
            // The provider pools connections, so the database file stays open after the
            // last one is disposed — and Windows will not delete an open file.
            SqliteConnection.ClearAllPools();
            _directory.Dispose();
        }
    }

    private static InstallationRecord Record(
        Fixture fixture,
        string packageId,
        string version,
        string? dataDirectory = null,
        IReadOnlyList<string>? createdPaths = null,
        DateTimeOffset? installedAt = null)
    {
        var root = Path.Combine(fixture.Root, "packages", packageId, version);

        return new InstallationRecord
        {
            PackageId = Id(packageId),
            Version = version,
            InstallRoot = root,
            DataDirectory = dataDirectory,
            DeclarationRevision = "3",
            InstalledAt = installedAt ?? Origin,
            CreatedPaths = createdPaths ?? [Path.Combine(root, "bin"), Path.Combine(root, "bin", "tool.exe")],
        };
    }

    private static async Task AddAsync(Fixture fixture, InstallationRecord record)
    {
        var result = await fixture.Store.AddAsync(record);
        Assert.True(result.IsSuccess);
    }

    private static async Task<IReadOnlyList<InstallationRecord>> GetAsync(Fixture fixture, string packageId) =>
        await fixture.Store.GetAsync(Id(packageId));

    /// <summary>Compares two records field by field.</summary>
    /// <remarks>
    /// Not <c>Assert.Equal(expected, actual)</c>: <see cref="InstallationRecord"/> is a
    /// record, and its synthesized equality compares <c>CreatedPaths</c> by reference, so
    /// a whole-record comparison would fail for two identical lists and pass for none.
    /// The path list is compared as a sequence, which is what makes order part of the
    /// assertion rather than an accident.
    /// </remarks>
    private static void AssertSame(InstallationRecord expected, InstallationRecord actual)
    {
        Assert.Equal(expected.PackageId, actual.PackageId);
        Assert.Equal(expected.Version, actual.Version);
        Assert.Equal(expected.InstallRoot, actual.InstallRoot);
        Assert.Equal(expected.DataDirectory, actual.DataDirectory);
        Assert.Equal(expected.DeclarationRevision, actual.DeclarationRevision);
        Assert.Equal(expected.InstalledAt, actual.InstalledAt);
        Assert.Equal(expected.CreatedPaths, actual.CreatedPaths);
    }

    // ---- What a record has to survive ----

    [Fact]
    public async Task A_record_reads_back_with_every_field_intact()
    {
        using var fixture = await Fixture.OpenAsync();

        var root = Path.Combine(fixture.Root, "packages", "sample", "8.3.14");

        var record = Record(
            fixture,
            "sample",
            "8.3.14",
            dataDirectory: Path.Combine(fixture.Root, "data", "sample"),
            createdPaths:
            [
                root,
                Path.Combine(root, "bin"),
                Path.Combine(root, "bin", "sample.exe"),
                Path.Combine(root, "conf", "sample.ini"),
            ]);

        await AddAsync(fixture, record);

        AssertSame(record, Assert.Single(await GetAsync(fixture, "sample")));
    }

    [Fact]
    public async Task Created_paths_come_back_in_the_order_the_installation_wrote_them()
    {
        using var fixture = await Fixture.OpenAsync();

        var root = Path.Combine(fixture.Root, "packages", "sample", "1.0.0");

        // Deliberately not alphabetical: removal undoes this list, and a directory has to
        // be deleted after the files inside it. An order the engine chose would delete the
        // parent first and leave the rest behind (C26).
        IReadOnlyList<string> created =
        [
            Path.Combine(root, "zebra.txt"),
            Path.Combine(root, "alpha.txt"),
            Path.Combine(root, "nested", "middle.txt"),
            root,
        ];

        await AddAsync(fixture, Record(fixture, "sample", "1.0.0", createdPaths: created));

        var stored = Assert.Single(await GetAsync(fixture, "sample"));

        Assert.Equal(created, stored.CreatedPaths);
    }

    [Fact]
    public async Task A_path_with_a_space_a_comma_and_a_non_ascii_name_survives_the_round_trip()
    {
        using var fixture = await Fixture.OpenAsync();

        // Every character here is legal in a Windows path. Joining the list into one
        // column on any separator would split or merge these on the first machine whose
        // user has a comma in a folder name — and removal would then delete a path that
        // was never created, or leave one that was. The apostrophe is here for a second
        // reason: it is what a value pasted into SQL rather than passed as a parameter
        // breaks on.
        IReadOnlyList<string> created =
        [
            Path.Combine(fixture.Root, "Program Files (x86)", "dev, tools", "run me.exe"),
            Path.Combine(fixture.Root, "أدوات المطوّر", "ملف, جديد.txt"),
            Path.Combine(fixture.Root, "O'Brien's data; v2", "naïve value.cfg"),
        ];

        await AddAsync(fixture, Record(fixture, "sample", "1.0.0", createdPaths: created));

        var stored = Assert.Single(await GetAsync(fixture, "sample"));

        Assert.Equal(created, stored.CreatedPaths);
    }

    [Fact]
    public async Task An_installation_that_created_nothing_reads_back_with_an_empty_list()
    {
        using var fixture = await Fixture.OpenAsync();

        await AddAsync(fixture, Record(fixture, "sample", "1.0.0", createdPaths: []));

        // The record still has to come back. Dropping it because it has no paths would
        // hide an installed version from dependency checking and from removal.
        var stored = Assert.Single(await GetAsync(fixture, "sample"));

        Assert.Empty(stored.CreatedPaths);
    }

    [Fact]
    public async Task A_package_without_a_data_directory_reads_back_null_rather_than_empty()
    {
        using var fixture = await Fixture.OpenAsync();

        await AddAsync(fixture, Record(fixture, "sample", "1.0.0"));

        var stored = Assert.Single(await GetAsync(fixture, "sample"));

        // Removal branches on null to decide whether a data directory is protected. An
        // empty string is not "no directory": it resolves to the process's current
        // directory, so the branch would protect — or delete — whatever that happens to be.
        Assert.Null(stored.DataDirectory);
    }

    [Fact]
    public async Task A_declared_data_directory_reads_back_exactly()
    {
        using var fixture = await Fixture.OpenAsync();

        var data = Path.Combine(fixture.Root, "data", "sample instance, 1");

        await AddAsync(fixture, Record(fixture, "sample", "1.0.0", dataDirectory: data));

        var stored = Assert.Single(await GetAsync(fixture, "sample"));

        // This is the directory an update must leave alone (Rule 16). A value that came
        // back altered would have the update replace the user's data along with the
        // program files.
        Assert.Equal(data, stored.DataDirectory);
    }

    [Fact]
    public async Task The_installation_time_comes_back_in_utc_whatever_offset_it_was_recorded_in()
    {
        using var fixture = await Fixture.OpenAsync();

        var installedAt = new DateTimeOffset(2026, 3, 1, 15, 0, 0, TimeSpan.FromHours(3));

        await AddAsync(fixture, Record(fixture, "sample", "1.0.0", installedAt: installedAt));

        var stored = Assert.Single(await GetAsync(fixture, "sample"));

        // Not merely "the same instant": the offset itself has to be gone, because the
        // stored text is what orders records. A laptop carried across a daylight-saving
        // boundary would otherwise appear to have installed things backwards.
        Assert.Equal(TimeSpan.Zero, stored.InstalledAt.Offset);
        Assert.Equal(12, stored.InstalledAt.Hour);
        Assert.Equal(installedAt.UtcDateTime, stored.InstalledAt.UtcDateTime);
    }

    // ---- Version isolation (03-PACKAGE_SYSTEM.md, C26) ----

    [Fact]
    public async Task Two_versions_of_one_package_are_kept_side_by_side()
    {
        using var fixture = await Fixture.OpenAsync();

        await AddAsync(fixture, Record(fixture, "sample", "1.0.0"));
        await AddAsync(fixture, Record(fixture, "sample", "2.0.0"));

        var stored = await GetAsync(fixture, "sample");

        // Version isolation starts here: a store keyed on the identifier alone would have
        // made the second installation replace the first, and the copy still on disk would
        // then have no record of the paths it created.
        Assert.Equal(2, stored.Count);
        Assert.Equal(new[] { "1.0.0", "2.0.0" }, stored.Select(r => r.Version).Order());
    }

    [Fact]
    public async Task Removing_one_version_leaves_the_other_untouched()
    {
        using var fixture = await Fixture.OpenAsync();

        var kept = Record(
            fixture,
            "sample",
            "2.0.0",
            dataDirectory: Path.Combine(fixture.Root, "data", "sample"),
            createdPaths:
            [
                Path.Combine(fixture.Root, "packages", "sample", "2.0.0", "bin"),
                Path.Combine(fixture.Root, "packages", "sample", "2.0.0", "bin", "sample.exe"),
            ]);

        await AddAsync(fixture, Record(fixture, "sample", "1.0.0"));
        await AddAsync(fixture, kept);

        Assert.True((await fixture.Store.RemoveAsync(Id("sample"), "1.0.0")).IsSuccess);

        // C26: removing one version must not touch another. The created paths are asserted
        // as well as the record, because a cascade keyed on the Package rather than on the
        // version would take the survivor's paths with it — leaving a record that removal
        // would later act on by deleting nothing.
        AssertSame(kept, Assert.Single(await GetAsync(fixture, "sample")));
    }

    [Fact]
    public async Task Removing_a_version_of_one_package_leaves_other_packages_alone()
    {
        using var fixture = await Fixture.OpenAsync();

        await AddAsync(fixture, Record(fixture, "alpha", "1.0.0"));
        await AddAsync(fixture, Record(fixture, "beta", "1.0.0"));

        Assert.True((await fixture.Store.RemoveAsync(Id("alpha"), "1.0.0")).IsSuccess);

        Assert.Empty(await GetAsync(fixture, "alpha"));
        Assert.Single(await GetAsync(fixture, "beta"));
    }

    // ---- Writing ----

    [Fact]
    public async Task Recording_the_same_version_twice_is_reported_and_leaves_one_record()
    {
        using var fixture = await Fixture.OpenAsync();

        var first = Record(fixture, "sample", "1.0.0");
        await AddAsync(fixture, first);

        var again = Record(
            fixture,
            "sample",
            "1.0.0",
            createdPaths: [Path.Combine(fixture.Root, "somewhere", "else.txt")]);

        var second = await fixture.Store.AddAsync(again);

        // Reported rather than silently written or silently overwritten: the caller's next
        // step differs between "already installed" and "installed". A second row would make
        // "where did this version put its files" have two answers, and an overwrite would
        // replace the paths of the copy actually on disk with the paths of one that was
        // never created — after which removal deletes the wrong files (C26).
        Assert.False(second.IsSuccess);
        Assert.Contains(second.Problems, p => p.Code == ProblemCodes.InstalledPackagesAlreadyRecorded);

        AssertSame(first, Assert.Single(await GetAsync(fixture, "sample")));
    }

    [Fact]
    public async Task The_double_reports_a_duplicate_exactly_as_the_real_store_does()
    {
        using var fixture = await Fixture.OpenAsync();

        var record = Record(fixture, "sample", "1.0.0");
        var fake = new FakeInstalledPackageStore();

        await AddAsync(fixture, record);
        Assert.True((await fake.AddAsync(record)).IsSuccess);

        var real = await fixture.Store.AddAsync(record);
        var doubled = await fake.AddAsync(record);

        // Asserted against each other rather than against a literal, so the two cannot
        // drift apart without this failing. A double that accepts what the store refuses
        // is worse than no double at all: every workflow test that records an installation
        // twice passes, and the defect is found on a user's machine — where the second
        // record is the one removal acts on, deleting the paths of a copy that was never
        // created (C26).
        Assert.Equal(real.IsSuccess, doubled.IsSuccess);
        Assert.False(doubled.IsSuccess);
        Assert.Equal(
            real.Problems.Select(p => p.Code),
            doubled.Problems.Select(p => p.Code));

        // And the refusal has to leave the double as the store is left: one record, not
        // one record plus the rejected one.
        AssertSame(record, Assert.Single(await fake.GetAsync(Id("sample"))));
    }

    [Fact]
    public async Task Removing_a_record_that_is_not_there_succeeds()
    {
        using var fixture = await Fixture.OpenAsync();

        await AddAsync(fixture, Record(fixture, "sample", "1.0.0"));

        // Rule 12: the same operation under the same conditions produces the same result.
        // An uninstall resumed after an interrupted run reaches this call with the record
        // already gone, and reporting that as a failure would turn a finished uninstall
        // into one the user is told to investigate.
        Assert.True((await fixture.Store.RemoveAsync(Id("sample"), "9.9.9")).IsSuccess);
        Assert.True((await fixture.Store.RemoveAsync(Id("nothing-here"), "1.0.0")).IsSuccess);

        Assert.Single(await GetAsync(fixture, "sample"));
    }

    [Fact]
    public async Task A_write_that_cannot_reach_the_store_is_reported_as_a_failure()
    {
        using var directory = new TemporaryDirectory();
        var paths = new TestAppPaths(directory);
        paths.EnsureDirectories();

        // Never initialized, so there is no schema to write into. Swallowing this would
        // let an installation report success while nothing recorded where its files went,
        // and removal would then have nothing to undo.
        var operational = new SqliteOperationalStore(paths, NullLogger<SqliteOperationalStore>.Instance);

        var store = new SqliteInstalledPackageStore(
            paths,
            operational,
            NullLogger<SqliteInstalledPackageStore>.Instance);

        var result = await store.AddAsync(new InstallationRecord
        {
            PackageId = Id("sample"),
            Version = "1.0.0",
            InstallRoot = Path.Combine(directory.Path, "sample"),
            DeclarationRevision = "1",
            InstalledAt = Origin,
            CreatedPaths = [],
        });

        Assert.False(result.IsSuccess);
        Assert.Contains(result.Problems, p => p.Code == ProblemCodes.InstalledPackagesWriteFailed);
    }

    // ---- Reading ----

    [Fact]
    public async Task A_package_that_is_not_installed_reads_back_as_an_empty_list()
    {
        using var fixture = await Fixture.OpenAsync();

        await AddAsync(fixture, Record(fixture, "alpha", "1.0.0"));

        // Not a problem and not null: "nothing of this is installed" is the ordinary answer
        // dependency checking asks for, and reporting it as a failure would make a normal
        // question look like a fault.
        Assert.Empty(await GetAsync(fixture, "beta"));
    }

    [Fact]
    public async Task Every_record_across_every_package_is_returned_together()
    {
        using var fixture = await Fixture.OpenAsync();

        await AddAsync(fixture, Record(fixture, "alpha", "1.0.0"));
        await AddAsync(fixture, Record(fixture, "alpha", "2.0.0"));
        await AddAsync(fixture, Record(fixture, "beta", "1.0.0"));

        var all = await fixture.Store.GetAllAsync();

        // This is what the inventory screen and the history's retention exemptions read.
        // A view that returned one Package at a time would make "what is installed" a
        // question only the caller could answer, by knowing what to ask for first.
        Assert.Equal(3, all.Count);
        Assert.Equal(
            new[] { "alpha 1.0.0", "alpha 2.0.0", "beta 1.0.0" },
            all.Select(r => $"{r.PackageId.Value} {r.Version}").Order());
    }

    [Fact]
    public async Task What_one_store_wrote_a_newly_constructed_one_reads()
    {
        using var fixture = await Fixture.OpenAsync();

        var record = Record(
            fixture,
            "sample",
            "1.0.0",
            dataDirectory: Path.Combine(fixture.Root, "data", "sample"),
            createdPaths:
            [
                Path.Combine(fixture.Root, "packages", "sample", "1.0.0", "bin"),
                Path.Combine(fixture.Root, "packages", "sample", "1.0.0", "bin", "sample.exe"),
            ]);

        await AddAsync(fixture, record);

        // The application restarting. A store that answered from memory would pass every
        // other test here and lose the entire inventory the first time the process ended —
        // after which removal has nothing to undo and install writes over live files.
        var reopened = await fixture.ReopenAsync();

        AssertSame(record, Assert.Single(await reopened.GetAsync(Id("sample"))));
    }

    [Fact]
    public async Task A_store_that_was_never_initialized_reads_back_as_empty()
    {
        using var directory = new TemporaryDirectory();
        var paths = new TestAppPaths(directory);
        paths.EnsureDirectories();

        var operational = new SqliteOperationalStore(paths, NullLogger<SqliteOperationalStore>.Instance);

        var store = new SqliteInstalledPackageStore(
            paths,
            operational,
            NullLogger<SqliteInstalledPackageStore>.Instance);

        // Pinned because it is the one place this store cannot report: the contract returns
        // the list itself, so a read that failed and a machine with nothing installed look
        // identical to the caller. Anything that depends on telling them apart has to check
        // that the operational store initialized, not that this list is empty.
        Assert.Empty(await store.GetAllAsync());
        Assert.Empty(await store.GetAsync(Id("sample")));
    }
}
