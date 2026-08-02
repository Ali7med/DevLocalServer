using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.PackageManager;
using DevServer.Core.Results;
using DevServer.Infrastructure.Storage;
using DevServer.Tests.Support;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DevServer.Tests.Storage;

/// <summary>
/// A Project's required Packages against the real SQLite store (`04`, slice 3.7, migration 6).
/// </summary>
/// <remarks>
/// <para>
/// A real database file and the real migration list, not a double. What is being fixed here
/// is storage behaviour — what survives a restart, what a replacement leaves behind, what the
/// primary key refuses, and what the cascade takes with it — and a double would agree with
/// whatever the implementation happened to do.
/// </para>
/// <para>
/// The cascade is the case worth having. A requirement that outlived the Project explaining
/// it would be inherited by the next registration under the same identity, which is a Project
/// silently carrying dependencies nobody gave it.
/// </para>
/// </remarks>
[Collection(OperationalStoreCollection.Name)]
public sealed class ProjectRequirementStoreTests
{
    private static ProjectId Id(string value)
    {
        Assert.True(ProjectId.TryCreate(value, out var id));
        return id.Value;
    }

    private static PackageId Package(string value)
    {
        Assert.True(PackageId.TryCreate(value, out var id));
        return id.Value;
    }

    private static ProjectType Type()
    {
        Assert.True(ProjectType.TryCreate("sample-type", out var type));
        return type.Value;
    }

    private static PackageRequirement Requires(
        string packageId,
        string? minimum = null,
        string? maximum = null) =>
        new()
        {
            PackageId = Package(packageId),
            Minimum = minimum,
            Maximum = maximum,
        };

    /// <summary>A store on its own database file, with one Project already registered.</summary>
    private sealed class Fixture : IDisposable
    {
        private readonly TemporaryDirectory _directory;
        private readonly TestAppPaths _paths;

        private Fixture(TemporaryDirectory directory, TestAppPaths paths, IProjectStore store)
        {
            _directory = directory;
            _paths = paths;
            Store = store;
        }

        public IProjectStore Store { get; }

        public static async Task<Fixture> OpenAsync(params string[] projectIds)
        {
            var directory = new TemporaryDirectory();
            var paths = new TestAppPaths(directory);
            paths.EnsureDirectories();

            var store = await OpenStoreAsync(paths);

            foreach (var projectId in projectIds.DefaultIfEmpty("shop"))
            {
                var added = await store.AddAsync(new Project
                {
                    Id = Id(projectId),
                    Name = projectId,
                    Location = directory.Path,
                    Type = Type(),
                    Origin = ProjectOrigin.Registered,
                    RegisteredAt = DateTimeOffset.UnixEpoch,
                });

                Assert.True(added.IsSuccess);
            }

            return new Fixture(directory, paths, store);
        }

        /// <summary>A second store over the same file. This is the application restarting.</summary>
        public Task<IProjectStore> ReopenAsync() => OpenStoreAsync(_paths);

        private static async Task<IProjectStore> OpenStoreAsync(TestAppPaths paths)
        {
            // The real bootstrap, so the table under test is the one migration 6 creates. A
            // table created here would let the migration be wrong while these tests passed.
            var operational = new SqliteOperationalStore(paths, NullLogger<SqliteOperationalStore>.Instance);
            Assert.True((await operational.InitializeAsync()).IsSuccess);

            return new SqliteProjectStore(paths, operational, NullLogger<SqliteProjectStore>.Instance);
        }

        public void Dispose()
        {
            // The provider pools connections, so the file stays open after the last one is
            // disposed — and Windows will not delete an open file.
            SqliteConnection.ClearAllPools();
            _directory.Dispose();
        }
    }

    private static async Task<IReadOnlyList<PackageRequirement>> ReadAsync(
        IProjectStore store,
        string projectId)
    {
        var result = await store.GetRequirementsAsync(Id(projectId));

        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Value);

        return result.Value;
    }

    [Fact]
    public async Task A_project_with_no_requirements_reads_back_as_requiring_nothing()
    {
        // Success with an empty list, not a failure. `04` says a Project *may* depend on
        // Packages, so a Project that depends on none is a state this store must be able to
        // describe rather than a row somebody failed to write.
        using var fixture = await Fixture.OpenAsync();

        Assert.Empty(await ReadAsync(fixture.Store, "shop"));
    }

    [Fact]
    public async Task An_unregistered_project_is_reported_rather_than_read_as_requiring_nothing()
    {
        // The two are the same "no rows" in this table, and only one of them means the caller
        // is holding an identifier nothing answers to. What a caller does with "requires
        // nothing" is start the Project.
        using var fixture = await Fixture.OpenAsync();

        var result = await fixture.Store.GetRequirementsAsync(Id("absent"));

        Assert.False(result.IsSuccess);
        Assert.Contains(result.Problems, problem => problem.Code == ProblemCodes.ProjectNotFound);
    }

    [Fact]
    public async Task Requirements_survive_the_application_restarting()
    {
        // The whole reason this is a table rather than a field on an object. A store that
        // answered from memory would pass every other test in this file and lose every
        // requirement the first time the process ended.
        using var fixture = await Fixture.OpenAsync();

        Assert.True((await fixture.Store.SetRequirementsAsync(
            Id("shop"),
            [Requires("php", minimum: "8.3", maximum: "8.3.99"), Requires("mariadb")])).IsSuccess);

        var reopened = await fixture.ReopenAsync();

        var stored = await ReadAsync(reopened, "shop");

        Assert.Equal(2, stored.Count);
        Assert.Equal("php", stored[0].PackageId.Value);
        Assert.Equal("8.3", stored[0].Minimum);
        Assert.Equal("8.3.99", stored[0].Maximum);
    }

    [Fact]
    public async Task An_absent_bound_reads_back_as_absent_and_not_as_an_empty_version()
    {
        // Stored as NULL rather than as an empty string, so "no lower bound" and "a lower
        // bound that is the empty string" cannot read back as the same value. The second is
        // not a version and must never be compared as one.
        using var fixture = await Fixture.OpenAsync();

        await fixture.Store.SetRequirementsAsync(Id("shop"), [Requires("php")]);

        var stored = Assert.Single(await ReadAsync(fixture.Store, "shop"));

        Assert.Null(stored.Minimum);
        Assert.Null(stored.Maximum);
    }

    [Fact]
    public async Task One_bound_may_be_set_without_the_other()
    {
        // Unbounded below and unbounded above are different states, and a schema that made
        // the two columns nullable only together would force a maximum onto every requirement
        // that has a minimum.
        using var fixture = await Fixture.OpenAsync();

        await fixture.Store.SetRequirementsAsync(Id("shop"), [Requires("php", minimum: "8.3")]);

        var stored = Assert.Single(await ReadAsync(fixture.Store, "shop"));

        Assert.Equal("8.3", stored.Minimum);
        Assert.Null(stored.Maximum);
    }

    [Fact]
    public async Task The_order_the_requirements_were_given_in_is_the_order_they_read_back()
    {
        // Rule 12, and the reason the table carries an ordinal: a set the engine returned in
        // its own order would produce a screen whose rows moved between two readings that
        // changed nothing. The identifiers here are deliberately not in alphabetical order,
        // so a store that had simply sorted them would fail.
        using var fixture = await Fixture.OpenAsync();

        await fixture.Store.SetRequirementsAsync(
            Id("shop"),
            [Requires("zeta"), Requires("alpha"), Requires("mid")]);

        Assert.Equal(
            ["zeta", "alpha", "mid"],
            (await ReadAsync(fixture.Store, "shop")).Select(requirement => requirement.PackageId.Value));
    }

    [Fact]
    public async Task Setting_the_requirements_replaces_the_previous_set_rather_than_adding_to_it()
    {
        // A replacement, because the contract is one. A merge would make removing a
        // dependency impossible through this store, and the Project would go on being
        // verified against something the user had deleted.
        using var fixture = await Fixture.OpenAsync();

        await fixture.Store.SetRequirementsAsync(Id("shop"), [Requires("php"), Requires("mariadb")]);
        await fixture.Store.SetRequirementsAsync(Id("shop"), [Requires("node")]);

        var stored = Assert.Single(await ReadAsync(fixture.Store, "shop"));

        Assert.Equal("node", stored.PackageId.Value);
    }

    [Fact]
    public async Task An_empty_set_clears_the_requirements()
    {
        using var fixture = await Fixture.OpenAsync();

        await fixture.Store.SetRequirementsAsync(Id("shop"), [Requires("php")]);
        Assert.True((await fixture.Store.SetRequirementsAsync(Id("shop"), [])).IsSuccess);

        Assert.Empty(await ReadAsync(fixture.Store, "shop"));
    }

    [Fact]
    public async Task Requirements_are_not_written_for_a_project_that_is_not_registered()
    {
        // Reported as an absent Project rather than as a failed write. The foreign key would
        // refuse it too, but as a constraint failure that reaches the caller as "the write
        // failed" — and a caller retrying a write that can never succeed is worse than one
        // told the Project is not there.
        using var fixture = await Fixture.OpenAsync();

        var refused = await fixture.Store.SetRequirementsAsync(Id("absent"), [Requires("php")]);

        Assert.False(refused.IsSuccess);
        Assert.Contains(refused.Problems, problem => problem.Code == ProblemCodes.ProjectNotFound);
    }

    [Fact]
    public async Task One_projects_requirements_are_not_another_projects()
    {
        // Isolation by key rather than by care. Two Projects requiring different versions of
        // one Package is the ordinary case on a developer's machine, and a store that mixed
        // them would report each of them unsatisfiable because of the other.
        using var fixture = await Fixture.OpenAsync("shop", "blog");

        await fixture.Store.SetRequirementsAsync(Id("shop"), [Requires("php", minimum: "8.3")]);
        await fixture.Store.SetRequirementsAsync(Id("blog"), [Requires("php", maximum: "7.4")]);

        Assert.Equal("8.3", Assert.Single(await ReadAsync(fixture.Store, "shop")).Minimum);
        Assert.Equal("7.4", Assert.Single(await ReadAsync(fixture.Store, "blog")).Maximum);
    }

    [Fact]
    public async Task Removing_a_project_takes_its_requirements_with_it()
    {
        // The cascade, and the failure it prevents: a requirement outliving the Project that
        // explains it would be inherited by the next registration under the same identity — a
        // Project silently carrying dependencies nobody gave it.
        using var fixture = await Fixture.OpenAsync();

        await fixture.Store.SetRequirementsAsync(Id("shop"), [Requires("php"), Requires("mariadb")]);

        Assert.True((await fixture.Store.RemoveAsync(Id("shop"))).IsSuccess);

        Assert.True((await fixture.Store.AddAsync(new Project
        {
            Id = Id("shop"),
            Name = "shop",
            Location = "location",
            Type = Type(),
            Origin = ProjectOrigin.Registered,
            RegisteredAt = DateTimeOffset.UnixEpoch,
        })).IsSuccess);

        Assert.Empty(await ReadAsync(fixture.Store, "shop"));
    }

    [Fact]
    public async Task The_same_package_cannot_be_stored_twice_for_one_project()
    {
        // The module refuses the set before it reaches the store; the primary key is what
        // makes the refusal impossible to route around. Two rows would be two version ranges
        // over one Package with no rule for choosing between them, and `04` provides none.
        using var fixture = await Fixture.OpenAsync();

        var refused = await fixture.Store.SetRequirementsAsync(
            Id("shop"),
            [Requires("php", minimum: "8.0"), Requires("php", minimum: "8.3")]);

        Assert.False(refused.IsSuccess);
        Assert.Contains(refused.Problems, problem => problem.Code == ProblemCodes.ProjectWriteFailed);

        // And nothing was left behind: the whole write is one transaction, so the first row
        // does not survive the second one being refused.
        Assert.Empty(await ReadAsync(fixture.Store, "shop"));
    }

    [Fact]
    public async Task A_refused_replacement_leaves_the_previous_set_intact()
    {
        // The failure mode the transaction exists for. Delete-then-insert with the delete
        // committed and the insert refused would leave a Project requiring nothing — which
        // verifies clean and starts against software that is not there.
        using var fixture = await Fixture.OpenAsync();

        await fixture.Store.SetRequirementsAsync(Id("shop"), [Requires("php", minimum: "8.3")]);

        await fixture.Store.SetRequirementsAsync(
            Id("shop"),
            [Requires("node"), Requires("node")]);

        var kept = Assert.Single(await ReadAsync(fixture.Store, "shop"));

        Assert.Equal("php", kept.PackageId.Value);
        Assert.Equal("8.3", kept.Minimum);
    }
}
