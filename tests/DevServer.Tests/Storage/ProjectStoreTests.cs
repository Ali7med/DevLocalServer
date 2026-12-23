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
/// Registered Projects against the real SQLite store (`04`, `10`, CR-5).
/// </summary>
/// <remarks>
/// Exercised through the migration list and a real database file rather than through a
/// double. What is being fixed here is <em>storage</em> behaviour — what survives a round
/// trip, what a second registration of one identity does, what a removal touches, and above
/// all what the schema does <b>not</b> hold — and a double would simply agree with whatever
/// the implementation happened to do.
/// </remarks>
[Collection(OperationalStoreCollection.Name)]
public sealed class ProjectStoreTests
{
    /// <summary>The instant every Project in these tests is registered at.</summary>
    private static readonly DateTimeOffset Origin = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static ProjectId Id(string value)
    {
        Assert.True(ProjectId.TryCreate(value, out var id));
        return id.Value;
    }

    private static ProjectType Type(string value = "sample-type")
    {
        Assert.True(ProjectType.TryCreate(value, out var type));
        return type.Value;
    }

    private static EnvironmentId Env(string value)
    {
        Assert.True(EnvironmentId.TryCreate(value, out var id));
        return id.Value;
    }

    /// <summary>A store on its own database file, torn down with the test.</summary>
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

            return new Fixture(directory, paths, await OpenStoreAsync(paths));
        }

        /// <summary>A second store, freshly constructed over the same database file.</summary>
        /// <remarks>
        /// This is the application restarting. A store that answered from state held in
        /// memory would pass every other test here and lose every registered Project the
        /// first time the process ended.
        /// </remarks>
        public Task<IProjectStore> ReopenAsync() => OpenStoreAsync(_paths);

        private static async Task<IProjectStore> OpenStoreAsync(TestAppPaths paths)
        {
            // The real bootstrap, so the table these tests use is the one the migration list
            // creates. A table created here instead would let the migration be wrong and the
            // tests still pass — and the no-status assertion below would then be asserting
            // about a schema this file wrote.
            var operational = new SqliteOperationalStore(paths, NullLogger<SqliteOperationalStore>.Instance);
            Assert.True((await operational.InitializeAsync()).IsSuccess);

            return new SqliteProjectStore(paths, operational, NullLogger<SqliteProjectStore>.Instance);
        }

        public void Dispose()
        {
            // The provider pools connections, so the database file stays open after the last
            // one is disposed — and Windows will not delete an open file.
            SqliteConnection.ClearAllPools();
            _directory.Dispose();
        }
    }

    [Fact]
    public async Task What_the_user_started_is_remembered_after_a_restart_and_goes_with_the_project()
    {
        using var fixture = await Fixture.OpenAsync();
        await fixture.Store.AddAsync(Define("project-1"));
        await fixture.Store.AddAsync(Define("project-2"));
        var started = (IStartedProjects)fixture.Store;
        Assert.Empty(await started.StartedAsync());

        Assert.True((await started.SetStartedAsync(Id("project-1"), started: true)).IsSuccess);
        Assert.True((await started.SetStartedAsync(Id("project-2"), started: true)).IsSuccess);
        Assert.True((await started.SetStartedAsync(Id("project-2"), started: false)).IsSuccess);

        var reopened = await fixture.ReopenAsync();
        Assert.Equal([Id("project-1")], await ((IStartedProjects)reopened).StartedAsync());

        await reopened.RemoveAsync(Id("project-1"));
        Assert.Empty(await ((IStartedProjects)reopened).StartedAsync());
    }

    private static Project Define(
        string projectId,
        string name = "shop",
        string location = @"C:\projects\shop",
        string type = "sample-type",
        ProjectOrigin origin = ProjectOrigin.Registered,
        DateTimeOffset? registeredAt = null) => new()
        {
            Id = Id(projectId),
            Name = name,
            Location = location,
            Type = Type(type),
            Origin = origin,
            RegisteredAt = registeredAt ?? Origin,
        };

    private static async Task AddAsync(Fixture fixture, Project project)
    {
        var result = await fixture.Store.AddAsync(project);
        Assert.True(result.IsSuccess);
    }

    private static async Task<Project> GetAsync(Fixture fixture, string projectId)
    {
        var result = await fixture.Store.GetAsync(Id(projectId));

        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Value);

        return result.Value;
    }

    /// <summary>The columns a table actually has, read from the database itself.</summary>
    /// <remarks>
    /// Read through <c>PRAGMA table_info</c> rather than compared against the migration's
    /// text, so this describes the schema a machine ends up with rather than the string this
    /// build happens to ship. The table name is a literal from this file and never input — a
    /// pragma cannot take a parameter, so anything else here would be a place a value could
    /// reach the statement.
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

    // ---- What a registration has to survive ----

    [Fact]
    public async Task A_project_reads_back_with_everything_04_requires_of_one()
    {
        using var fixture = await Fixture.OpenAsync();

        var project = Define("a1b2c3d4", name: "Shop front", location: @"D:\work\shop front");

        await AddAsync(fixture, project);

        var stored = await GetAsync(fixture, "a1b2c3d4");

        Assert.Equal(project.Id, stored.Id);
        Assert.Equal(project.Name, stored.Name);
        Assert.Equal(project.Location, stored.Location);
        Assert.Equal(project.Type, stored.Type);
        Assert.Equal(project.Origin, stored.Origin);
        Assert.Equal(project.RegisteredAt, stored.RegisteredAt);
    }

    [Fact]
    public async Task An_imported_project_does_not_read_back_as_a_registered_one()
    {
        // The one fact about a Project that cannot be recovered from anywhere else. `04`
        // lists Register and Import as two operations; a store that flattened them would
        // make the distinction unobservable the moment the application restarted.
        using var fixture = await Fixture.OpenAsync();

        await AddAsync(fixture, Define("a1b2c3d4", origin: ProjectOrigin.Imported));

        Assert.Equal(ProjectOrigin.Imported, (await GetAsync(fixture, "a1b2c3d4")).Origin);
    }

    [Fact]
    public async Task A_name_with_a_quote_and_a_path_outside_ascii_survive_the_round_trip()
    {
        using var fixture = await Fixture.OpenAsync();

        // The name and the location are both the user's, and `04` puts no constraint on
        // either. The apostrophe is what a value pasted into SQL rather than passed as a
        // parameter breaks on, and the Arabic path is what a column that assumed ASCII loses
        // silently — after which the Project points at a directory that does not exist.
        var project = Define(
            "a1b2c3d4",
            name: "O'Brien's shop — المتجر",
            location: @"D:\العمل\my project (v2)");

        await AddAsync(fixture, project);

        var stored = await GetAsync(fixture, "a1b2c3d4");

        Assert.Equal(project.Name, stored.Name);
        Assert.Equal(project.Location, stored.Location);
    }

    [Fact]
    public async Task The_registration_time_comes_back_in_utc_whatever_offset_it_was_recorded_in()
    {
        using var fixture = await Fixture.OpenAsync();

        var registeredAt = new DateTimeOffset(2026, 3, 1, 15, 0, 0, TimeSpan.FromHours(3));

        await AddAsync(fixture, Define("a1b2c3d4", registeredAt: registeredAt));

        var stored = await GetAsync(fixture, "a1b2c3d4");

        // Not merely "the same instant": the offset itself has to be gone, because the
        // stored text is what orders every table in this database. A laptop carried across a
        // daylight-saving boundary would otherwise appear to have registered things
        // backwards.
        Assert.Equal(TimeSpan.Zero, stored.RegisteredAt.Offset);
        Assert.Equal(12, stored.RegisteredAt.Hour);
        Assert.Equal(registeredAt.UtcDateTime, stored.RegisteredAt.UtcDateTime);
    }

    // ---- The schema, asserted structurally ----

    [Fact]
    public async Task No_column_records_a_status()
    {
        using var fixture = await Fixture.OpenAsync();

        var columns = ColumnsOf(fixture, "RegisteredProject");

        // Asserted against the whole column list rather than by searching it for a name, so
        // a column added for any reason fails here rather than passing review. Status is
        // derived, never stored: a stored one is correct until the moment something stops,
        // and is thereafter a row asserting Running about a Project that is not — wrong in a
        // way nothing corrects and nobody sees, because the record looks exactly as it did
        // when it was true. StartRequested is what the user asked for (CR-48): a Project is only
        // Running when the machine says so as well, which ProjectTests asserts.
        Assert.Equal(
            new[]
            {
                "ProjectId", "Name", "Location", "ProjectType", "Origin", "RegisteredAt",
                "EnvironmentId", "StartRequested",
            },
            columns);

        // And the same rule stated the way it would be broken, so a failure names the rule
        // rather than only the difference.
        foreach (var column in columns)
        {
            foreach (var forbidden in new[] { "status", "state" })
            {
                Assert.DoesNotContain(forbidden, column, StringComparison.OrdinalIgnoreCase);
            }
        }
    }

    [Fact]
    public async Task Two_projects_may_share_one_directory()
    {
        // `04` requires a Unique Identifier and says nothing about the location, so a UNIQUE
        // constraint here would be this application inventing a rule the specification does
        // not have — met by a user at the moment their second registration failed for a
        // reason nothing could explain.
        using var fixture = await Fixture.OpenAsync();

        await AddAsync(fixture, Define("a1b2c3d4", name: "First", location: @"D:\work\shop"));
        await AddAsync(fixture, Define("e5f6a7b8", name: "Second", location: @"D:\work\shop"));

        Assert.Equal(2, (await fixture.Store.GetAllAsync()).Count);
    }

    // ---- The assigned Environment (CR-24; `14` §6.10) ----

    [Fact]
    public async Task A_column_holds_it_and_a_newly_registered_project_is_assigned_to_nothing()
    {
        using var fixture = await Fixture.OpenAsync();

        Assert.Contains("EnvironmentId", ColumnsOf(fixture, "RegisteredProject"));

        await AddAsync(fixture, Define("a1b2c3d4"));

        var assigned = await fixture.Store.GetAssignedEnvironmentAsync(Id("a1b2c3d4"));

        Assert.True(assigned.IsSuccess);
        Assert.Null(assigned.Value);
    }

    [Fact]
    public async Task Assigning_an_environment_reads_back()
    {
        using var fixture = await Fixture.OpenAsync();

        await AddAsync(fixture, Define("a1b2c3d4"));

        var environmentId = Env("php-stack");

        Assert.True((await fixture.Store
            .SetAssignedEnvironmentAsync(Id("a1b2c3d4"), environmentId))
            .IsSuccess);

        var assigned = await fixture.Store.GetAssignedEnvironmentAsync(Id("a1b2c3d4"));

        Assert.True(assigned.IsSuccess);
        Assert.Equal(environmentId, assigned.Value);
    }

    [Fact]
    public async Task Assigning_again_overwrites_the_previous_environment()
    {
        // `04` states no rule against reassignment, and a Project moving to a newer
        // Environment is the ordinary case CR-24's "many Projects to one Environment" answer
        // exists to serve.
        using var fixture = await Fixture.OpenAsync();

        await AddAsync(fixture, Define("a1b2c3d4"));

        await fixture.Store.SetAssignedEnvironmentAsync(Id("a1b2c3d4"), Env("php-8-2"));
        await fixture.Store.SetAssignedEnvironmentAsync(Id("a1b2c3d4"), Env("php-8-3"));

        var assigned = await fixture.Store.GetAssignedEnvironmentAsync(Id("a1b2c3d4"));

        Assert.True(assigned.IsSuccess);
        Assert.Equal(Env("php-8-3"), assigned.Value);
    }

    [Fact]
    public async Task Assigning_null_clears_it()
    {
        using var fixture = await Fixture.OpenAsync();

        await AddAsync(fixture, Define("a1b2c3d4"));
        await fixture.Store.SetAssignedEnvironmentAsync(Id("a1b2c3d4"), Env("php-stack"));

        Assert.True((await fixture.Store
            .SetAssignedEnvironmentAsync(Id("a1b2c3d4"), null))
            .IsSuccess);

        var assigned = await fixture.Store.GetAssignedEnvironmentAsync(Id("a1b2c3d4"));

        Assert.True(assigned.IsSuccess);
        Assert.Null(assigned.Value);
    }

    [Fact]
    public async Task An_assignment_survives_the_application_restarting()
    {
        using var fixture = await Fixture.OpenAsync();

        await AddAsync(fixture, Define("a1b2c3d4"));
        await fixture.Store.SetAssignedEnvironmentAsync(Id("a1b2c3d4"), Env("php-stack"));

        var reopened = await fixture.ReopenAsync();
        var assigned = await reopened.GetAssignedEnvironmentAsync(Id("a1b2c3d4"));

        Assert.True(assigned.IsSuccess);
        Assert.Equal(Env("php-stack"), assigned.Value);
    }

    [Fact]
    public async Task Getting_or_setting_the_environment_of_an_unregistered_project_is_reported()
    {
        // "Assigned to nothing" and "does not exist" must not collapse into one answer, for
        // the same reason GetRequirementsAsync keeps them apart: a caller that read either as
        // "fine, start it" would be starting a Project that was never registered.
        using var fixture = await Fixture.OpenAsync();

        var get = await fixture.Store.GetAssignedEnvironmentAsync(Id("a1b2c3d4"));
        Assert.False(get.IsSuccess);
        Assert.Contains(get.Problems, p => p.Code == ProblemCodes.ProjectNotFound);

        var set = await fixture.Store.SetAssignedEnvironmentAsync(Id("a1b2c3d4"), Env("php-stack"));
        Assert.False(set.IsSuccess);
        Assert.Contains(set.Problems, p => p.Code == ProblemCodes.ProjectNotFound);
    }

    // ---- Writing ----

    [Fact]
    public async Task Registering_the_same_identity_twice_is_reported_and_leaves_the_first()
    {
        using var fixture = await Fixture.OpenAsync();

        var first = Define("a1b2c3d4", name: "First", location: @"D:\work\first");
        await AddAsync(fixture, first);

        var second = await fixture.Store.AddAsync(
            Define("a1b2c3d4", name: "Second", location: @"D:\work\second"));

        // Never overwritten. Overwriting would repoint an existing Project at a different
        // directory from a call that believed it was creating a new one — and the
        // configuration file named after that identity would then belong to a Project nobody
        // registered.
        Assert.False(second.IsSuccess);
        Assert.Contains(second.Problems, p => p.Code == ProblemCodes.ProjectAlreadyRegistered);

        var stored = await GetAsync(fixture, "a1b2c3d4");

        Assert.Equal("First", stored.Name);
        Assert.Equal(@"D:\work\first", stored.Location);
    }

    [Fact]
    public async Task A_project_with_no_type_is_refused_and_stores_nothing()
    {
        using var fixture = await Fixture.OpenAsync();

        var result = await fixture.Store.AddAsync(new Project
        {
            Id = Id("a1b2c3d4"),
            Name = "shop",
            Location = @"D:\work\shop",
            Type = default,
            Origin = ProjectOrigin.Registered,
            RegisteredAt = Origin,
        });

        // `04` requires every Project to contain a Project Type. A row without one would
        // read back as a format failure for the rest of that Project's life — a registration
        // the user can see and the application can never open.
        Assert.False(result.IsSuccess);
        Assert.Contains(result.Problems, p => p.Code == ProblemCodes.ProjectTypeUnsupported);
        Assert.Empty(await fixture.Store.GetAllAsync());
    }

    [Fact]
    public async Task A_write_that_cannot_reach_the_store_is_reported_as_a_failure()
    {
        using var directory = new TemporaryDirectory();
        var paths = new TestAppPaths(directory);
        paths.EnsureDirectories();

        // Never initialized, so there is no schema to write into. Swallowing this would let
        // a Project be reported as registered while nothing recorded it, and the next
        // listing would be missing something the user just created.
        var operational = new SqliteOperationalStore(paths, NullLogger<SqliteOperationalStore>.Instance);

        var store = new SqliteProjectStore(paths, operational, NullLogger<SqliteProjectStore>.Instance);

        var result = await store.AddAsync(Define("a1b2c3d4"));

        Assert.False(result.IsSuccess);
        Assert.Contains(result.Problems, p => p.Code == ProblemCodes.ProjectWriteFailed);
    }

    // ---- Removing ----

    [Fact]
    public async Task Removing_a_project_takes_its_row_and_leaves_every_other()
    {
        using var fixture = await Fixture.OpenAsync();

        await AddAsync(fixture, Define("a1b2c3d4", name: "First"));
        await AddAsync(fixture, Define("e5f6a7b8", name: "Second"));

        Assert.True((await fixture.Store.RemoveAsync(Id("a1b2c3d4"))).IsSuccess);

        var remaining = Assert.Single(await fixture.Store.GetAllAsync());

        Assert.Equal("Second", remaining.Name);

        var gone = await fixture.Store.GetAsync(Id("a1b2c3d4"));

        Assert.False(gone.IsSuccess);
        Assert.Contains(gone.Problems, p => p.Code == ProblemCodes.ProjectNotFound);
    }

    [Fact]
    public async Task Removing_a_project_that_is_not_there_succeeds()
    {
        using var fixture = await Fixture.OpenAsync();

        await AddAsync(fixture, Define("a1b2c3d4"));

        // Rule 12: the same operation under the same conditions produces the same result. A
        // removal resumed after an interrupted run reaches this call with the row already
        // gone, and reporting that as a failure would turn finished work into work the user
        // is told to investigate.
        Assert.True((await fixture.Store.RemoveAsync(Id("e5f6a7b8"))).IsSuccess);

        Assert.Single(await fixture.Store.GetAllAsync());
    }

    [Fact]
    public async Task Removing_a_registration_leaves_the_directory_it_named_untouched()
    {
        // T-310's guarantee, at the layer where it would be broken. This store has no file
        // system at all, which is the strongest form the guarantee can take — but a later
        // change that gave it one would be caught here rather than by a user whose project
        // folder had gone.
        using var fixture = await Fixture.OpenAsync();
        using var sources = new TemporaryDirectory();

        var location = Path.Combine(sources.Path, "shop");
        Directory.CreateDirectory(location);
        File.WriteAllText(Path.Combine(location, "the user's file.txt"), "content");

        await AddAsync(fixture, Define("a1b2c3d4", location: location));

        Assert.True((await fixture.Store.RemoveAsync(Id("a1b2c3d4"))).IsSuccess);

        Assert.True(Directory.Exists(location));
        Assert.Equal("content", File.ReadAllText(Path.Combine(location, "the user's file.txt")));
    }

    // ---- Reading ----

    [Fact]
    public async Task An_unknown_identifier_is_a_reported_absence()
    {
        using var fixture = await Fixture.OpenAsync();

        await AddAsync(fixture, Define("a1b2c3d4"));

        var result = await fixture.Store.GetAsync(Id("e5f6a7b8"));

        // Not an exception, and not an empty Project. A Project with no configuration yet is
        // ordinary; an identifier nothing answers to means something points at a registration
        // that is gone, and only one of those is fixed by editing a Project.
        Assert.False(result.IsSuccess);
        Assert.Null(result.Value);
        Assert.Contains(result.Problems, p => p.Code == ProblemCodes.ProjectNotFound);
    }

    [Fact]
    public async Task Every_project_is_returned_together_by_name()
    {
        using var fixture = await Fixture.OpenAsync();

        await AddAsync(fixture, Define("a1b2c3d4", name: "Node stack"));
        await AddAsync(fixture, Define("e5f6a7b8", name: "Legacy shop"));
        await AddAsync(fixture, Define("c9d0e1f2", name: "Legacy shop"));

        var all = await fixture.Store.GetAllAsync();

        // By name, with the identifier breaking the tie. `04` lets two Projects share a
        // name, and rows the engine considers equal may arrive in either order (Rule 12).
        Assert.Equal(3, all.Count);
        Assert.Equal(new[] { "Legacy shop", "Legacy shop", "Node stack" }, all.Select(p => p.Name));
        Assert.Equal(new[] { "a1b2c3d4", "c9d0e1f2", "e5f6a7b8" }, all.Select(p => p.Id.Value).Order());
    }

    [Fact]
    public async Task What_one_store_wrote_a_newly_constructed_one_reads()
    {
        using var fixture = await Fixture.OpenAsync();

        var project = Define("a1b2c3d4", name: "Shop front", location: @"D:\work\shop");

        await AddAsync(fixture, project);

        // The application restarting. A store that answered from memory would pass every
        // other test here and lose every registered Project the first time the process
        // ended.
        var reopened = await fixture.ReopenAsync();

        var read = await reopened.GetAsync(Id("a1b2c3d4"));

        Assert.True(read.IsSuccess);
        Assert.Equal(project.Location, read.Value!.Location);
        Assert.Equal(project.Type, read.Value.Type);
    }

    [Fact]
    public async Task A_store_that_was_never_initialized_reads_back_as_empty_and_reports_a_lookup()
    {
        using var directory = new TemporaryDirectory();
        var paths = new TestAppPaths(directory);
        paths.EnsureDirectories();

        var operational = new SqliteOperationalStore(paths, NullLogger<SqliteOperationalStore>.Instance);

        var store = new SqliteProjectStore(paths, operational, NullLogger<SqliteProjectStore>.Instance);

        // The listing has nowhere to report, so it answers empty and logs — the same
        // weakness the other stores carry, and the reason anything that has to tell "none
        // registered" from "could not be read" asks about a specific Project instead, which
        // reports both.
        Assert.Empty(await store.GetAllAsync());

        var result = await store.GetAsync(Id("a1b2c3d4"));

        Assert.False(result.IsSuccess);
        Assert.Contains(result.Problems, p => p.Code == ProblemCodes.ProjectReadFailed);
    }

    // ---- The identity and the type ----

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
        // Refused at the boundary rather than defended against at every use. This identifier
        // <em>is</em> a file name: per-Project configuration is one JSON file named after it
        // (CR-5), so a value that could traverse a path would let one Project's settings be
        // written on top of another's — or outside the application's directory entirely.
        Assert.False(ProjectId.TryCreate(candidate, out var id));
        Assert.Null(id);
    }

    [Theory]
    [InlineData("a1b2c3d4")]
    [InlineData("shop-front")]
    [InlineData("0")]
    public void An_ordinary_identifier_is_accepted(string candidate)
    {
        Assert.True(ProjectId.TryCreate(candidate, out var id));
        Assert.Equal(candidate, id.Value.Value);
    }

    [Fact]
    public void A_minted_identifier_is_one_this_type_accepts()
    {
        // The factory and the validator have to agree. A factory that could emit a value its
        // own validator rejects would fail at the store, long after the call that produced it
        // — and the Project the user just registered would be the one that vanished.
        var minted = ProjectId.New();

        Assert.True(ProjectId.TryCreate(minted.Value, out var reparsed));
        Assert.Equal(minted, reparsed.Value);
        Assert.NotEqual(minted, ProjectId.New());
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Upper")]
    [InlineData("with space")]
    [InlineData("dotted.type")]
    [InlineData("-leading")]
    [InlineData("trailing-")]
    public void A_malformed_type_identifier_is_refused(string candidate)
    {
        // Well-formedness is all this can check. Whether the value names a type this
        // application supports cannot be asked in the Core — it holds no development tool's
        // name (Rule 3) and no document defines the catalog — so what is guaranteed is that
        // the value is storable and safe to put in a report.
        Assert.False(ProjectType.TryCreate(candidate, out var type));
        Assert.Null(type);
    }
}
