using System.Security.Cryptography;
using DevServer.Core.Abstractions;
using DevServer.Core.Capabilities;
using DevServer.Core.Domain;
using DevServer.Core.Modules.EnvironmentManager;
using DevServer.Core.Modules.EnvironmentManager.Workflow;
using DevServer.Core.Modules.PackageManager;
using DevServer.Core.Modules.ProjectManager;
using DevServer.Core.Modules.ProjectManager.Workflow;
using DevServer.Core.Modules.ServiceManager;
using DevServer.Core.Results;
using DevServer.Infrastructure.Configuration;
using DevServer.Infrastructure.Projects;
using DevServer.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DevServer.Tests.Modules;

/// <summary>
/// The Project Manager (T-301, T-302, T-303, T-305, T-310): what a Project is, what
/// registering and importing may touch, what identification refuses, how configuration stays
/// isolated, and what removal is allowed to delete.
/// </summary>
/// <remarks>
/// <para>
/// Driven through <see cref="IProjectOperations"/> and through nothing else. The workflows
/// beneath it are internal, which is `14` §6.14 rule 5a working as intended: a test that
/// reached past the boundary would keep passing after the boundary stopped holding, and
/// would then be the reason nobody noticed.
/// </para>
/// <para>
/// <b>The file system is real.</b> The inspector, the configuration store and the file
/// remover are the shipping types, working on a temporary directory that this suite creates
/// and compares byte for byte. The two guarantees `04` states — importing modifies nothing,
/// removing deletes nothing — are guarantees <em>about files</em>, and a double asked
/// whether it wrote anything would answer whatever it was written to answer. Only the store
/// is a double, because what it does is tested against a real database elsewhere
/// (<c>ProjectStoreTests</c>) and what it fails to do cannot be arranged with one.
/// </para>
/// <para>
/// The source tree and the application's own storage are deliberately two different
/// directories. Sharing one would make "nothing was written into the project" impossible to
/// assert, because the registration row and the configuration file would land in the middle
/// of it — which is also exactly why the shipping code puts them somewhere else.
/// </para>
/// </remarks>
public sealed class ProjectTests
{
    /// <summary>A well-formed opaque type identifier, standing in for a real one.</summary>
    /// <remarks>
    /// Deliberately not the name of any development tool. `04`'s types are values the catalog
    /// defines, not members of an enumeration in the Core (Rule 3), so a test that named a
    /// real one would be asserting against a vocabulary this build does not have.
    /// </remarks>
    private static ProjectType SampleType(string value = "sample-type")
    {
        Assert.True(ProjectType.TryCreate(value, out var type));
        return type.Value;
    }

    private static PackageId Package(string id)
    {
        Assert.True(PackageId.TryCreate(id, out var parsed));
        return parsed.Value;
    }

    private static EnvironmentId Env(string value)
    {
        Assert.True(EnvironmentId.TryCreate(value, out var id));
        return id.Value;
    }

    /// <summary>
    /// The installation <see cref="FakeProjectServiceResolver"/> hands out for one Package.
    /// </summary>
    /// <remarks>
    /// Built the same way on both sides on purpose: the Service Manager double keys its reports
    /// by identity and version, so a test arranging a report for a Package the resolver
    /// resolves differently would arrange nothing at all and pass for the wrong reason.
    /// </remarks>
    private static InstallationRecord Installed(string packageId, string version = "1.0.0") =>
        new()
        {
            PackageId = Package(packageId),
            Version = version,
            InstallRoot = Path.Combine(Path.GetTempPath(), packageId, version),
            DeclarationRevision = "1",
            InstalledAt = DateTimeOffset.UnixEpoch,
            CreatedPaths = [],
        };

    /// <summary>A fixture whose Service Manager answers a start, with both doubles in hand.</summary>
    /// <remarks>
    /// The opt-in is deliberate and visible here rather than hidden in the fixture: every other
    /// test in this file keeps <c>FakeServiceOperations</c>'s CR-16 guard, which throws if
    /// anything reaches a start that no user asked for.
    /// </remarks>
    private static Fixture StartableFixture(
        out FakeServiceOperations services,
        out FakeProjectServiceResolver resolver, FakeProjectSites? sites = null)
    {
        services = new FakeServiceOperations { Startable = true };
        resolver = new FakeProjectServiceResolver();

        return Fixture.Create(services: services, resolver: resolver, sites: sites);
    }

    /// <summary>The module, its doubles, and two separate directories on disk.</summary>
    private sealed class Fixture : IDisposable
    {
        private readonly TemporaryDirectory _application;
        private readonly TemporaryDirectory _sources;

        private Fixture(
            TemporaryDirectory application,
            TemporaryDirectory sources,
            IProjectOperations projects,
            FakeProjectStore store,
            FakeApprovalService approval,
            FakePackageOperations packages,
            IEnvironmentOperations environments,
            FakeEnvironmentStore environmentStore,
            FakeServiceOperations services,
            FakeProjectServiceResolver resolver,
            IProjectConfigurationStore configuration)
        {
            Configuration = configuration;
            _application = application;
            _sources = sources;
            Projects = projects;
            Store = store;
            Approval = approval;
            Packages = packages;
            Environments = environments;
            EnvironmentStore = environmentStore;
            Services = services;
            Resolver = resolver;
        }

        /// <summary>The third edge §6.11 permits: what a start and a stop were actually asked.</summary>
        public FakeServiceOperations Services { get; }

        /// <summary>CR-43's capability: what this Project's Environment resolves to.</summary>
        public FakeProjectServiceResolver Resolver { get; }

        public IProjectOperations Projects { get; }

        /// <summary>The files this application keeps about each Project.</summary>
        public IProjectConfigurationStore Configuration { get; }

        /// <summary>The second edge §6.11 permits (CR-24), behind an in-memory store a test
        /// can seed directly with <c>EnvironmentStore.With(...)</c>.</summary>
        public IEnvironmentOperations Environments { get; }

        public FakeEnvironmentStore EnvironmentStore { get; }

        public FakeProjectStore Store { get; }

        public FakeApprovalService Approval { get; }

        public required FakeRecycleBin Bin { get; init; }

        /// <summary>The Package Manager behind the one module edge this build declares.</summary>
        public FakePackageOperations Packages { get; }

        /// <summary>Where the application keeps its own files. Never the user's project.</summary>
        public string ApplicationDirectory => _application.Path;

        public static Fixture Create(
            FakeProjectStore? store = null,
            FakeApprovalService? approval = null,
            FakePackageOperations? packages = null,
            FakeEnvironmentStore? environmentStore = null,
            FakeServiceOperations? services = null,
            FakeProjectServiceResolver? resolver = null,
            FakeDeclaredDependencySource? dependencies = null,
            FakeProjectSites? sites = null,
            FakeProjectProcesses? processes = null,
            IProjectActivity? activity = null)
        {
            var application = new TemporaryDirectory();
            var sources = new TemporaryDirectory();

            var paths = new TestAppPaths(application);
            paths.EnsureDirectories();

            store ??= new FakeProjectStore();
            approval ??= FakeApprovalService.Approving();

            // A double rather than the real Package Manager, because what is installed on
            // the machine running these tests must not decide whether they pass (Rule 12).
            // It answers one member and throws on the other seven, which is itself part of
            // what these tests assert: this module may ask a question and may not run an
            // operation.
            packages ??= new FakePackageOperations();
            environmentStore ??= new FakeEnvironmentStore();

            // The real module over the fake store, for the same reason `packages` above is a
            // fake store behind a real module wherever one exists: what is under test is
            // when this module asks and what it does with the answer, not the Environment
            // Manager's own compatibility rules — those are EnvironmentTests's job.
            IEnvironmentOperations environments = new EnvironmentManagerModule(
                environmentStore,
                packages,
                new FakeSuppliedServiceControl(),
                new FakeDeclaredDependencySource(),
                new TestClock(),
                NullLogger<EnvironmentManagerModule>.Instance);

            // The third edge §6.11 permits, and the capability CR-43 was answered with. Both
            // default to doubles that answer nothing, so a test that is not about starting is
            // unaffected by their presence; the start cases pass their own.
            services ??= new FakeServiceOperations { Startable = true };
            resolver ??= new FakeProjectServiceResolver();
            dependencies ??= new FakeDeclaredDependencySource();

            // The shipping types, not doubles. What is under test here includes whether
            // anything writes into a directory it must not, and only the real ones can fail
            // that.
            var configuration = new JsonProjectConfigurationStore(
                paths,
                new JsonFileStore(NullLogger<JsonFileStore>.Instance, new TestClock()),
                NullLogger<JsonProjectConfigurationStore>.Instance);

            var bin = new FakeRecycleBin();
            var module = new ProjectManagerModule(
                store,
                store,
                configuration,
                new FileSystemProjectInspector(NullLogger<FileSystemProjectInspector>.Instance),
                new FakeProjectTypes(),
                sites ?? new FakeProjectSites(),
                new FileProjectFileRemover(bin, NullLogger<FileProjectFileRemover>.Instance),
                packages,
                environments,
                services,
                resolver,
                dependencies,
                processes ?? new FakeProjectProcesses(),
                activity ?? new ProjectActivity(),
                approval,
                new TestClock(),
                NullLogger<ProjectManagerModule>.Instance);

            return new Fixture(
                application,
                sources,
                module,
                store,
                approval,
                packages,
                environments,
                environmentStore,
                services,
                resolver,
                configuration)
            {
                Bin = bin,
            };
        }

        /// <summary>Creates a directory of files standing in for a user's project.</summary>
        /// <remarks>
        /// Nested, with content, and with a name carrying a space — a project tree is the
        /// user's, and a guarantee that only holds for flat directories of tidy names is not
        /// the guarantee `04` asks for.
        /// </remarks>
        public string CreateSourceTree(string name = "shop")
        {
            var root = Path.Combine(_sources.Path, name);

            Directory.CreateDirectory(Path.Combine(root, "src", "nested folder"));
            File.WriteAllText(Path.Combine(root, "entry point.txt"), "the user's own file");
            File.WriteAllText(Path.Combine(root, "src", "main.txt"), "source");
            File.WriteAllText(Path.Combine(root, "src", "nested folder", "deep.txt"), "deeper");

            return root;
        }

        public void Dispose()
        {
            _application.Dispose();
            _sources.Dispose();
        }
    }

    /// <summary>
    /// Everything under a directory, as content rather than as a listing.
    /// </summary>
    /// <remarks>
    /// Names, sizes and a hash of every file, plus every directory. `04` says importing
    /// "shall not modify the project files", and a comparison of names alone would pass for
    /// an import that rewrote every one of them in place — which is the modification most
    /// worth catching, because it is the one the user cannot see.
    /// </remarks>
    private static string Snapshot(string root)
    {
        var entries = new List<string>();

        foreach (var directory in Directory.EnumerateDirectories(root, "*", SearchOption.AllDirectories))
        {
            entries.Add($"D {Path.GetRelativePath(root, directory)}");
        }

        foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
        {
            var bytes = File.ReadAllBytes(file);

            entries.Add(
                $"F {Path.GetRelativePath(root, file)} {bytes.Length} {Convert.ToHexString(SHA256.HashData(bytes))}");
        }

        entries.Sort(StringComparer.Ordinal);

        return string.Join('\n', entries);
    }

    private static ProjectRegistrationRequest Request(string name, string location, ProjectType? type = null) =>
        new()
        {
            Name = name,
            Location = location,
            Type = type ?? SampleType(),
        };

    private static async Task<Project> RegisterAsync(Fixture fixture, string location, string name = "shop")
    {
        var registered = await fixture.Projects.RegisterAsync(Request(name, location));

        Assert.True(registered.IsSuccess);
        Assert.NotNull(registered.Value);

        return registered.Value!;
    }

    // ---- registration and import (T-301, T-302; `04` Project Registration and Discovery) ----

    [Fact]
    public async Task A_registered_project_carries_everything_04_requires_of_one()
    {
        using var fixture = Fixture.Create();
        var location = fixture.CreateSourceTree();

        var project = await RegisterAsync(fixture, location);

        // `04` Project Identity: identifier, name, location, type — and a status, which is
        // reported rather than stored (see the status suite below).
        Assert.NotEqual(string.Empty, project.Id.Value);
        Assert.Equal("shop", project.Name);
        Assert.Equal(location, project.Location);
        Assert.Equal("sample-type", project.Type.Value);
        Assert.Equal(ProjectOrigin.Registered, project.Origin);
    }

    [Fact]
    public async Task Registering_a_project_writes_nothing_into_the_source_tree()
    {
        // The guarantee `04` states and this suite exists to keep. Compared as content, on a
        // real directory, before and after — not asserted against a double that was told to
        // say it wrote nothing.
        using var fixture = Fixture.Create();
        var location = fixture.CreateSourceTree();

        var before = Snapshot(location);

        await RegisterAsync(fixture, location);

        Assert.Equal(before, Snapshot(location));
    }

    [Fact]
    public async Task Importing_a_project_writes_nothing_into_the_source_tree()
    {
        // `04`: "Importing a Project shall not modify the project files." Byte for byte, and
        // including the directories: an import that copied the tree somewhere would leave
        // this side untouched, so the assertion below is joined by the one about the
        // application's own directory.
        using var fixture = Fixture.Create();
        var location = fixture.CreateSourceTree();

        var before = Snapshot(location);

        var imported = await fixture.Projects.ImportAsync(Request("shop", location));

        Assert.True(imported.IsSuccess);
        Assert.Equal(before, Snapshot(location));
    }

    [Fact]
    public async Task Importing_a_project_copies_nothing_anywhere()
    {
        // The other half of "import modifies nothing": nothing was written into the project,
        // and nothing was copied out of it either. `04` never says an import copies anything,
        // so this one does not (Rule 10) — and a build that quietly started copying would
        // double every project on the machine before anyone noticed.
        using var fixture = Fixture.Create();
        var location = fixture.CreateSourceTree();

        var applicationBefore = Snapshot(fixture.ApplicationDirectory);

        await fixture.Projects.ImportAsync(Request("shop", location));

        Assert.Equal(applicationBefore, Snapshot(fixture.ApplicationDirectory));
    }

    [Fact]
    public async Task Registering_and_importing_differ_only_in_the_origin_they_record()
    {
        // `04` lists both operations and gives them no different behaviour, so this build
        // gives them none — and the difference it does keep is the one fact that cannot be
        // recovered from anywhere else afterwards.
        using var fixture = Fixture.Create();
        var location = fixture.CreateSourceTree();

        var registered = await RegisterAsync(fixture, location);

        var imported = await fixture.Projects.ImportAsync(Request("shop", location));

        Assert.True(imported.IsSuccess);
        Assert.Equal(ProjectOrigin.Registered, registered.Origin);
        Assert.Equal(ProjectOrigin.Imported, imported.Value!.Origin);
        Assert.Equal(registered.Location, imported.Value.Location);
        Assert.Equal(registered.Type, imported.Value.Type);
    }

    [Fact]
    public async Task A_blank_name_is_refused_and_nothing_is_stored()
    {
        // The identifier is never shown, so two blank rows are two things the user cannot
        // tell apart in the only place they will ever see them.
        using var fixture = Fixture.Create();
        var location = fixture.CreateSourceTree();

        var registered = await fixture.Projects.RegisterAsync(Request("   ", location));

        Assert.False(registered.IsSuccess);
        Assert.Contains(registered.Problems, p => p.Code == ProblemCodes.ProjectNameMissing);
        Assert.Empty(await fixture.Projects.ListAsync());
    }

    [Fact]
    public async Task A_location_that_is_not_there_is_refused()
    {
        // A Project is "a local development application", and a path that is not there is
        // not one. Recording it would produce a Project whose every later operation fails at
        // the point of use rather than at the point of the check.
        using var fixture = Fixture.Create();

        var registered = await fixture.Projects.RegisterAsync(
            Request("shop", Path.Combine(fixture.ApplicationDirectory, "never-created")));

        Assert.False(registered.IsSuccess);
        Assert.Contains(registered.Problems, p => p.Code == ProblemCodes.ProjectLocationNotFound);
        Assert.Empty(await fixture.Projects.ListAsync());
    }

    [Fact]
    public async Task A_location_that_is_a_file_is_refused_with_its_own_code()
    {
        // Kept apart from the absence, because the user's next action differs: a path that
        // is not there was mistyped or moved, while a path that is a file means they picked
        // their application's entry point instead of the folder holding it.
        using var fixture = Fixture.Create();
        var location = fixture.CreateSourceTree();
        var file = Path.Combine(location, "entry point.txt");

        var registered = await fixture.Projects.RegisterAsync(Request("shop", file));

        Assert.False(registered.IsSuccess);
        Assert.Contains(registered.Problems, p => p.Code == ProblemCodes.ProjectLocationNotADirectory);
    }

    [Fact]
    public async Task A_blank_location_is_refused_before_anything_touches_the_disk()
    {
        using var fixture = Fixture.Create();

        var registered = await fixture.Projects.RegisterAsync(Request("shop", "   "));

        Assert.False(registered.IsSuccess);
        Assert.Contains(registered.Problems, p => p.Code == ProblemCodes.ProjectLocationMissing);
    }

    [Fact]
    public async Task A_type_nobody_set_is_refused()
    {
        // `04` requires every Project to contain a Project Type. A default-constructed value
        // carries no text, and a row holding one would be a registration the application can
        // never read back.
        using var fixture = Fixture.Create();
        var location = fixture.CreateSourceTree();

        var registered = await fixture.Projects.RegisterAsync(new ProjectRegistrationRequest
        {
            Name = "shop",
            Location = location,
            Type = default,
        });

        Assert.False(registered.IsSuccess);
        Assert.Contains(registered.Problems, p => p.Code == ProblemCodes.ProjectTypeUnsupported);
        Assert.Equal(0, fixture.Store.Count);
    }

    [Fact]
    public async Task Two_projects_may_carry_the_same_name()
    {
        // `04` gives identity and name separately, and refusing a duplicate name would be
        // this application deciding what the user may call their own things.
        using var fixture = Fixture.Create();

        var first = await RegisterAsync(fixture, fixture.CreateSourceTree("first"), "shop");
        var second = await RegisterAsync(fixture, fixture.CreateSourceTree("second"), "shop");

        Assert.NotEqual(first.Id, second.Id);
        Assert.Equal(2, (await fixture.Projects.ListAsync()).Count);
    }

    [Fact]
    public async Task One_directory_may_be_registered_twice()
    {
        // Nothing in `04` forbids it: it requires a Unique Identifier and says nothing about
        // the directory. Refusing would be this application inventing a constraint the
        // specification does not have — met by a user at the moment their second
        // registration failed for a reason nothing could explain.
        using var fixture = Fixture.Create();
        var location = fixture.CreateSourceTree();

        var first = await RegisterAsync(fixture, location, "shop");
        var second = await RegisterAsync(fixture, location, "shop again");

        Assert.NotEqual(first.Id, second.Id);
        Assert.Equal(first.Location, second.Location);
    }

    [Fact]
    public async Task The_stored_location_is_absolute_however_it_was_given()
    {
        // A relative path kept as it was typed resolves against whatever the process's
        // current directory happens to be next time — a different directory once the
        // application is launched from a shortcut.
        using var fixture = Fixture.Create();
        var location = fixture.CreateSourceTree();

        var unnormalized = Path.Combine(location, "src", "..");

        var project = await RegisterAsync(fixture, unnormalized);

        Assert.Equal(location, project.Location);
        Assert.True(Path.IsPathFullyQualified(project.Location));
    }

    [Fact]
    public async Task A_registration_the_store_refuses_is_reported_rather_than_claimed()
    {
        // Reporting success would hand back an identifier that resolves to nothing the next
        // time anybody asks for it, and the user would have a Project they can see on one
        // screen and not on the next.
        using var fixture = Fixture.Create(new FakeProjectStore { FailWrites = true });
        var location = fixture.CreateSourceTree();

        var registered = await fixture.Projects.RegisterAsync(Request("shop", location));

        Assert.False(registered.IsSuccess);
        Assert.NotEmpty(registered.Problems);
        Assert.Empty(await fixture.Projects.ListAsync());
    }

    // ---- type identification (T-303; `04` Project Identification) ----

    [Fact]
    public async Task A_folder_with_the_marks_of_a_known_kind_is_recognised()
    {
        using var fixture = Fixture.Create();
        var location = fixture.CreateSourceTree();
        File.WriteAllText(Path.Combine(location, "acme.lock"), string.Empty);

        var identified = await fixture.Projects.IdentifyTypeAsync(location);

        Assert.Equal(("acme", "Acme"), (identified.Type?.Value, identified.TypeName));
        Assert.False(identified.RequiresManualSelection);
        Assert.Empty(identified.Problems);
    }

    [Fact]
    public async Task A_folder_that_fits_no_known_kind_asks_for_manual_selection()
    {
        using var fixture = Fixture.Create();
        var location = fixture.CreateSourceTree();

        var identified = await fixture.Projects.IdentifyTypeAsync(location);

        Assert.Null(identified.Type);
        Assert.True(identified.RequiresManualSelection);
        Assert.Contains(
            identified.Problems,
            p => p.Code == ProblemCodes.ProjectTypeIdentificationUnavailable);
    }

    [Fact]
    public async Task Identification_examines_the_location_and_writes_nothing_into_it()
    {
        // The operation reads. It is the only thing besides registration that is given a
        // path the user owns, and it holds one contract over it, which has one member and
        // that member asks a question.
        using var fixture = Fixture.Create();
        var location = fixture.CreateSourceTree();

        var before = Snapshot(location);

        await fixture.Projects.IdentifyTypeAsync(location);

        Assert.Equal(before, Snapshot(location));
    }

    [Fact]
    public async Task A_location_that_is_not_there_is_not_a_question_manual_selection_answers()
    {
        // Choosing a type by hand does not conjure a directory. Offering the manual list
        // here would let the user answer a question that was never the problem, and register
        // a Project pointing at nothing.
        using var fixture = Fixture.Create();

        var identified = await fixture.Projects.IdentifyTypeAsync(
            Path.Combine(fixture.ApplicationDirectory, "never-created"));

        Assert.Null(identified.Type);
        Assert.False(identified.RequiresManualSelection);
        Assert.Contains(identified.Problems, p => p.Code == ProblemCodes.ProjectLocationNotFound);
    }

    [Fact]
    public async Task The_manual_fallback_records_exactly_the_type_the_user_chose()
    {
        // `04`: "If identification cannot be completed automatically, the user shall be
        // allowed to select the project type manually." This is that path end to end — the
        // half of T-303 that is built — and what it must not do is second-guess the answer.
        using var fixture = Fixture.Create();
        var location = fixture.CreateSourceTree();

        var identified = await fixture.Projects.IdentifyTypeAsync(location);

        Assert.True(identified.RequiresManualSelection);

        var chosen = SampleType("chosen-by-hand");

        var project = await fixture.Projects.RegisterAsync(Request("shop", location, chosen));

        Assert.True(project.IsSuccess);
        Assert.Equal(chosen, project.Value!.Type);
    }

    // ---- per-project configuration (T-305; `05`, CR-5) ----

    [Fact]
    public async Task A_project_that_was_never_configured_reads_as_empty_rather_than_missing()
    {
        // `05` gives Project Configuration no defaults and no keys, so a Project nobody has
        // configured genuinely has nothing. Reporting that as a fault would make every
        // freshly registered Project look broken.
        using var fixture = Fixture.Create();
        var project = await RegisterAsync(fixture, fixture.CreateSourceTree());

        var configuration = await fixture.Projects.GetConfigurationAsync(project.Id);

        Assert.True(configuration.IsSuccess);
        Assert.Empty(configuration.Value!.Values);
    }

    [Fact]
    public async Task Configuration_persists_and_reads_back_exactly()
    {
        // `05`: configuration persists between application sessions. The store is the real
        // one and the file is on disk, so this is that requirement rather than a dictionary
        // held in memory by the test.
        using var fixture = Fixture.Create();
        var project = await RegisterAsync(fixture, fixture.CreateSourceTree());

        var applied = await fixture.Projects.ConfigureAsync(new ConfigureProjectRequest
        {
            ProjectId = project.Id,
            Values = new Dictionary<string, string>
            {
                ["entry"] = "public/index",
                ["port"] = "8080",
                ["الوصف"] = "قيمة",
            },
        });

        Assert.True(applied.IsSuccess);

        var read = await fixture.Projects.GetConfigurationAsync(project.Id);

        Assert.True(read.IsSuccess);
        Assert.Equal("public/index", read.Value!.Values["entry"]);
        Assert.Equal("8080", read.Value.Values["port"]);

        // A value outside ASCII survives untouched. `05` names no key and no type, so
        // anything the user writes is content — and a value that came back altered would be
        // a setting silently changed by the thing storing it.
        Assert.Equal("قيمة", read.Value.Values["الوصف"]);
    }

    [Fact]
    public async Task One_projects_configuration_is_not_reachable_by_loading_anothers()
    {
        // `14` §11.3: isolation is a property of the storage layout, not of caller
        // discipline. Two Projects, two files, and neither read touches the other's — a
        // single document holding both would satisfy the same contract and would make
        // isolation a matter of everybody indexing correctly, forever.
        using var fixture = Fixture.Create();

        var first = await RegisterAsync(fixture, fixture.CreateSourceTree("first"), "first");
        var second = await RegisterAsync(fixture, fixture.CreateSourceTree("second"), "second");

        await fixture.Projects.ConfigureAsync(new ConfigureProjectRequest
        {
            ProjectId = first.Id,
            Values = new Dictionary<string, string> { ["port"] = "8080" },
        });

        await fixture.Projects.ConfigureAsync(new ConfigureProjectRequest
        {
            ProjectId = second.Id,
            Values = new Dictionary<string, string> { ["port"] = "9090" },
        });

        Assert.Equal("8080", (await fixture.Projects.GetConfigurationAsync(first.Id)).Value!.Values["port"]);
        Assert.Equal("9090", (await fixture.Projects.GetConfigurationAsync(second.Id)).Value!.Values["port"]);

        // And the layout is what guarantees it: two files, one per Project, so there is no
        // shared document to read the wrong section of.
        var files = Directory.GetFiles(
            Path.Combine(fixture.ApplicationDirectory, "config", "projects"),
            "*.json");

        Assert.Equal(2, files.Length);
    }

    [Fact]
    public async Task Changing_one_projects_configuration_leaves_every_other_untouched()
    {
        // `05` in its own words: "Changes to one Project shall not affect another."
        using var fixture = Fixture.Create();

        var first = await RegisterAsync(fixture, fixture.CreateSourceTree("first"), "first");
        var second = await RegisterAsync(fixture, fixture.CreateSourceTree("second"), "second");

        await fixture.Projects.ConfigureAsync(new ConfigureProjectRequest
        {
            ProjectId = second.Id,
            Values = new Dictionary<string, string> { ["port"] = "9090" },
        });

        await fixture.Projects.ConfigureAsync(new ConfigureProjectRequest
        {
            ProjectId = first.Id,
            Values = new Dictionary<string, string> { ["port"] = "8080", ["extra"] = "yes" },
        });

        var untouched = await fixture.Projects.GetConfigurationAsync(second.Id);

        Assert.Equal(new Dictionary<string, string> { ["port"] = "9090" }, untouched.Value!.Values);
    }

    [Fact]
    public async Task A_replacement_removes_the_keys_it_leaves_out()
    {
        // A replacement rather than a merge. `05` names no keys and no defaults, so there is
        // no basis for deciding that an absent key means "keep the old value" — and a merge
        // would make removing a setting impossible through this contract.
        using var fixture = Fixture.Create();
        var project = await RegisterAsync(fixture, fixture.CreateSourceTree());

        await fixture.Projects.ConfigureAsync(new ConfigureProjectRequest
        {
            ProjectId = project.Id,
            Values = new Dictionary<string, string> { ["port"] = "8080", ["extra"] = "yes" },
        });

        await fixture.Projects.ConfigureAsync(new ConfigureProjectRequest
        {
            ProjectId = project.Id,
            Values = new Dictionary<string, string> { ["port"] = "8080" },
        });

        var read = await fixture.Projects.GetConfigurationAsync(project.Id);

        Assert.False(read.Value!.Values.ContainsKey("extra"));
    }

    [Fact]
    public async Task An_invalid_set_is_rejected_whole_and_the_previous_one_survives()
    {
        // `14` §11.5 rule 3: a configuration set is accepted whole or rejected whole. A
        // half-applied set is the partially configured state Rule 13 exists to prevent, and
        // it is worse than a rejection here — the user would be looking at a configuration
        // that is neither the old one nor the one they asked for.
        using var fixture = Fixture.Create();
        var project = await RegisterAsync(fixture, fixture.CreateSourceTree());

        await fixture.Projects.ConfigureAsync(new ConfigureProjectRequest
        {
            ProjectId = project.Id,
            Values = new Dictionary<string, string> { ["port"] = "8080" },
        });

        var rejected = await fixture.Projects.ConfigureAsync(new ConfigureProjectRequest
        {
            ProjectId = project.Id,
            Values = new Dictionary<string, string> { ["port"] = "9090", ["  "] = "orphan" },
        });

        Assert.False(rejected.IsSuccess);
        Assert.Contains(rejected.Problems, p => p.Code == ProblemCodes.ProjectConfigurationKeyBlank);

        var read = await fixture.Projects.GetConfigurationAsync(project.Id);

        Assert.Equal("8080", read.Value!.Values["port"]);
        Assert.Single(read.Value.Values);
    }

    [Fact]
    public async Task Configuring_a_project_writes_nothing_into_the_source_tree()
    {
        // CR-5 says "one file per Project" and does not say where. It cannot be inside the
        // project: `04` forbids modifying the project files, and a settings file written
        // there would do exactly that on the user's first configuration change.
        using var fixture = Fixture.Create();
        var location = fixture.CreateSourceTree();
        var project = await RegisterAsync(fixture, location);

        var before = Snapshot(location);

        await fixture.Projects.ConfigureAsync(new ConfigureProjectRequest
        {
            ProjectId = project.Id,
            Values = new Dictionary<string, string> { ["port"] = "8080" },
        });

        Assert.Equal(before, Snapshot(location));
    }

    [Fact]
    public async Task Configuring_a_project_that_is_not_registered_is_refused()
    {
        // Refused before validation, so a configuration file is never written for a Project
        // that is not registered — a file named after an unknown identifier would be
        // inherited by nothing and cleaned up by nothing.
        using var fixture = Fixture.Create();

        var configured = await fixture.Projects.ConfigureAsync(new ConfigureProjectRequest
        {
            ProjectId = ProjectId.New(),
            Values = new Dictionary<string, string> { ["port"] = "8080" },
        });

        Assert.False(configured.IsSuccess);
        Assert.Contains(configured.Problems, p => p.Code == ProblemCodes.ProjectNotFound);
        Assert.False(Directory.Exists(Path.Combine(fixture.ApplicationDirectory, "config", "projects")));
    }

    [Fact]
    public async Task Reading_the_configuration_of_a_project_that_is_not_registered_is_refused()
    {
        // An unknown identifier and an unconfigured Project both come back as "no values",
        // and only one of them means the caller is holding a stale identifier.
        using var fixture = Fixture.Create();

        var read = await fixture.Projects.GetConfigurationAsync(ProjectId.New());

        Assert.False(read.IsSuccess);
        Assert.Contains(read.Problems, p => p.Code == ProblemCodes.ProjectNotFound);
    }

    // ---- status reporting (T-301; `04` Project Status) ----

    [Fact]
    public async Task A_registered_project_reports_registered()
    {
        using var fixture = Fixture.Create();
        var project = await RegisterAsync(fixture, fixture.CreateSourceTree());

        var report = await fixture.Projects.StatusAsync(project.Id);

        Assert.True(report.IsSuccess);
        Assert.Equal(ProjectStatus.Registered, report.Value!.Status);
    }

    [Fact]
    public async Task A_project_with_nothing_to_run_stays_registered_rather_than_reporting_stopped()
    {
        // Registered and Stopped are reached differently: one says the application knows about
        // this Project, the other says it was looked at and something is not running. A Project
        // with no Environment has nothing to look at, and reporting Stopped would assert
        // something nothing observed — the mistake `14` §21 corrected for the Environment.
        using var fixture = Fixture.Create();

        var first = await RegisterAsync(fixture, fixture.CreateSourceTree("first"), "first");
        var second = await RegisterAsync(fixture, fixture.CreateSourceTree("second"), "second");

        foreach (var project in new[] { first, second })
        {
            var report = await fixture.Projects.StatusAsync(project.Id);

            Assert.Equal(ProjectStatus.Registered, report.Value!.Status);
        }
    }

    [Fact]
    public async Task A_project_whose_every_declared_service_is_running_reports_running()
    {
        // CR-43 and CR-46, built: the status is an observation through the Service Manager
        // edge, not a memory of what a start once reported.
        using var fixture = StartableFixture(out var services, out var resolver);

        var project = await RegisterAsync(fixture, fixture.CreateSourceTree());
        resolver.Supplying(project.Id, Package("acme-database"));
        services.Declaring(Installed("acme-database"), ServiceRunState.Stopped);
        await fixture.Projects.StartAsync(project.Id);

        var report = await fixture.Projects.StatusAsync(project.Id);

        Assert.True(report.IsSuccess);
        Assert.Equal(ProjectStatus.Running, report.Value!.Status);
    }

    [Fact]
    public async Task Services_another_project_started_do_not_make_this_one_running()
    {
        // Its address would answer with another page until the web server is told about it.
        var sites = new FakeProjectSites { IsServed = false };
        using var fixture = StartableFixture(out var services, out var resolver, sites: sites);
        var project = await RegisterAsync(fixture, fixture.CreateSourceTree());
        resolver.Supplying(project.Id, Package("acme-database"));
        services.Declaring(Installed("acme-database"), ServiceRunState.Running);

        // And nobody started it, so it is not running even where its address would answer (CR-48).
        sites.IsServed = true;
        Assert.Equal(ProjectStatus.Stopped, (await fixture.Projects.StatusAsync(project.Id)).Value!.Status);

        await fixture.Projects.StartAsync(project.Id);
        sites.IsServed = false;
        Assert.Equal(ProjectStatus.Stopped, (await fixture.Projects.StatusAsync(project.Id)).Value!.Status);

        sites.IsServed = true;
        Assert.Equal(ProjectStatus.Running, (await fixture.Projects.StatusAsync(project.Id)).Value!.Status);
    }

    [Fact]
    public async Task One_service_that_is_not_running_makes_the_whole_project_stopped()
    {
        // Every one, not most. A Project whose database is up and whose web server is not is
        // not running, and reporting it as running would be this application telling the user
        // their application is available when it is not.
        using var fixture = StartableFixture(out var services, out var resolver);

        var project = await RegisterAsync(fixture, fixture.CreateSourceTree());

        resolver
            .Supplying(project.Id, Package("acme-database"))
            .Supplying(project.Id, Package("acme-web"));

        services.Declaring(Installed("acme-database"), ServiceRunState.Running);
        services.Declaring(Installed("acme-web"), ServiceRunState.Stopped);

        var report = await fixture.Projects.StatusAsync(project.Id);

        Assert.Equal(ProjectStatus.Stopped, report.Value!.Status);
    }

    [Fact]
    public async Task A_project_whose_packages_declare_no_service_stays_registered()
    {
        // An Environment that supplies a compiler and nothing else is ordinary. Pinning every
        // Project on it at Stopped would report a fault where there is nothing to run.
        using var fixture = StartableFixture(out _, out var resolver);

        var project = await RegisterAsync(fixture, fixture.CreateSourceTree());
        resolver.Supplying(project.Id, Package("acme-compiler"));

        var report = await fixture.Projects.StatusAsync(project.Id);

        Assert.Equal(ProjectStatus.Registered, report.Value!.Status);
    }

    [Fact]
    public async Task Nothing_in_this_build_reports_a_failed_project()
    {
        // `04` lists the state and says nothing about what enters it. A start that half
        // succeeded is reported as it happens, and nothing keeps that answer afterwards — so
        // there is no record a later status could read it from. If this ever fails, something
        // began remembering an outcome instead of observing a state.
        using var fixture = StartableFixture(out var services, out var resolver);

        var project = await RegisterAsync(fixture, fixture.CreateSourceTree());
        resolver.Supplying(project.Id, Package("acme-database"));
        services.Declaring(Installed("acme-database"), ServiceRunState.Stopped);

        await fixture.Projects.StartAsync(project.Id);

        var report = await fixture.Projects.StatusAsync(project.Id);

        Assert.NotEqual(ProjectStatus.Failed, report.Value!.Status);
    }

    [Fact]
    public async Task The_status_of_a_project_that_is_not_registered_is_a_reported_absence()
    {
        // Not one of `04`'s four states. Those describe a Project; none of them describes
        // the absence of one, and pressing Failed into that role would tell the user
        // something went wrong with a Project they do not have.
        using var fixture = Fixture.Create();

        var report = await fixture.Projects.StatusAsync(ProjectId.New());

        Assert.False(report.IsSuccess);
        Assert.Null(report.Value);
        Assert.Contains(report.Problems, p => p.Code == ProblemCodes.ProjectNotFound);
    }

    [Fact]
    public async Task Projects_are_listed_by_name_with_the_identifier_breaking_the_tie()
    {
        using var fixture = Fixture.Create();

        await RegisterAsync(fixture, fixture.CreateSourceTree("b"), "beta");
        await RegisterAsync(fixture, fixture.CreateSourceTree("a"), "alpha");

        var listed = await fixture.Projects.ListAsync();

        Assert.Equal(["alpha", "beta"], listed.Select(project => project.Name));
    }

    // ---- removal (T-310; `04` Project Operations) ----

    [Fact]
    public async Task Removing_a_project_deletes_no_user_file()
    {
        // The guarantee T-310 exists for, asserted against a real directory compared as
        // content before and after. `04`: "Removing a Project from the application shall not
        // delete the project files unless explicitly requested by the user."
        using var fixture = Fixture.Create();
        var location = fixture.CreateSourceTree();
        var project = await RegisterAsync(fixture, location);

        var before = Snapshot(location);

        var report = await fixture.Projects.RemoveAsync(new RemoveProjectRequest
        {
            ProjectId = project.Id,
        });

        Assert.True(report.Result.IsSuccess);
        Assert.False(report.ProjectFilesDeleted);
        Assert.True(Directory.Exists(location));
        Assert.Equal(before, Snapshot(location));
        Assert.Empty(await fixture.Projects.ListAsync());
    }

    private static ProjectBelonging Database(List<string> asked, params Problem[] problems) => new(
        new ApprovalEffect { Kind = ApprovalEffectKind.KeepDatabase, Target = "shop (Acme 1)" },
        _ =>
        {
            asked.Add("delete");
            return Task.FromResult(problems.Length == 0 ? OperationResult.Success() : OperationResult.Failure(problems));
        });

    [Fact]
    public async Task Its_database_is_named_in_the_question_and_stays_when_nothing_else_is_chosen()
    {
        using var fixture = Fixture.Create(approval: FakeApprovalService.ApprovingEverything());
        var project = await RegisterAsync(fixture, fixture.CreateSourceTree());
        var asked = new List<string>();

        var report = await fixture.Projects.RemoveAsync(
            new RemoveProjectRequest { ProjectId = project.Id, AsksUser = true, Belonging = Database(asked) });

        Assert.True(report.Result.IsSuccess);
        Assert.False(report.BelongingDeleted);
        Assert.Empty(asked);
        Assert.Equal("shop (Acme 1)", fixture.Approval.LastRequest!.Kept!.Target);
        Assert.True(fixture.Approval.LastRequest.OffersKept);
    }

    [Fact]
    public async Task Its_database_goes_after_the_project_when_that_was_chosen()
    {
        using var fixture = Fixture.Create(approval: FakeApprovalService.TakingWhatIsKept());
        var project = await RegisterAsync(fixture, fixture.CreateSourceTree());
        var asked = new List<string>();

        var report = await fixture.Projects.RemoveAsync(
            new RemoveProjectRequest { ProjectId = project.Id, AsksUser = true, Belonging = Database(asked) });

        Assert.True(report.Result.IsSuccess);
        Assert.True(report.BelongingDeleted);
        Assert.Equal(["delete"], asked);
    }

    [Fact]
    public async Task A_database_that_could_not_be_saved_stays_and_is_named_first()
    {
        using var fixture = Fixture.Create(approval: FakeApprovalService.TakingWhatIsKept());
        var project = await RegisterAsync(fixture, fixture.CreateSourceTree());

        var report = await fixture.Projects.RemoveAsync(new RemoveProjectRequest
        {
            ProjectId = project.Id, AsksUser = true, Belonging = Database([], Problem.Error(ProblemCodes.DatabaseNotDeleted, "shop")),
        });

        Assert.False(report.BelongingDeleted);
        Assert.True(report.Result.IsPartial);
        Assert.Equal((ProblemCodes.ProjectDatabaseKept, "shop (Acme 1)"), (report.Result.Problems[0].Code, report.Result.Problems[0].Component));
        Assert.Empty(await fixture.Projects.ListAsync());
    }

    [Fact]
    public async Task Taking_back_a_project_that_was_just_made_asks_nobody()
    {
        // The application does this itself when making a Project fails half way. The user
        // pressed nothing, so there is nothing to ask about, and the files stay.
        using var fixture = Fixture.Create();
        var project = await RegisterAsync(fixture, fixture.CreateSourceTree());

        await fixture.Projects.RemoveAsync(new RemoveProjectRequest { ProjectId = project.Id });

        Assert.Equal(0, fixture.Approval.RequestCount);
    }

    [Fact]
    public async Task Removal_deletes_the_applications_own_configuration_file()
    {
        // Ours, not the user's: it sits in the application's configuration directory and was
        // never part of the project's source tree. Leaving it behind would be litter this
        // application created and then abandoned.
        using var fixture = Fixture.Create();
        var project = await RegisterAsync(fixture, fixture.CreateSourceTree());

        await fixture.Projects.ConfigureAsync(new ConfigureProjectRequest
        {
            ProjectId = project.Id,
            Values = new Dictionary<string, string> { ["port"] = "8080" },
        });

        var file = Path.Combine(
            fixture.ApplicationDirectory,
            "config",
            "projects",
            $"{project.Id.Value}.json");

        Assert.True(File.Exists(file));

        await fixture.Projects.RemoveAsync(new RemoveProjectRequest { ProjectId = project.Id });

        Assert.False(File.Exists(file));
    }

    [Fact]
    public async Task Everything_is_asked_in_one_question_that_names_the_project_and_its_folder()
    {
        using var fixture = Fixture.Create(approval: FakeApprovalService.Approving());
        var location = fixture.CreateSourceTree();
        var project = await RegisterAsync(fixture, location, "Ali's shop");
        var before = Snapshot(location);

        var report = await fixture.Projects.RemoveAsync(new RemoveProjectRequest { ProjectId = project.Id, AsksUser = true });

        Assert.Equal(1, fixture.Approval.RequestCount);
        Assert.Equal("Ali's shop", fixture.Approval.LastRequest!.Component);

        // The files are the user's choice and never part of the plain yes.
        Assert.Empty(fixture.Approval.LastRequest.Effects);
        var offered = Assert.Single(fixture.Approval.LastRequest.Optional);
        Assert.Equal((ApprovalEffectKind.Recycle, location), (offered.Kind, offered.Target));

        Assert.True(report.Result.IsSuccess);
        Assert.False(report.ProjectFilesDeleted);
        Assert.Empty(fixture.Bin.Asked);
        Assert.Equal(before, Snapshot(location));
        Assert.Empty(await fixture.Projects.ListAsync());
    }

    [Fact]
    public async Task The_files_go_to_the_recycle_bin_only_when_the_user_chose_it()
    {
        using var fixture = Fixture.Create(approval: FakeApprovalService.ApprovingEverything());
        var location = fixture.CreateSourceTree();
        var project = await RegisterAsync(fixture, location);

        // As Git leaves them, and Windows does not take away what is read only.
        var stored = Path.Combine(Directory.CreateDirectory(Path.Combine(location, ".git", "objects", "0a")).FullName, "1b2c");
        File.WriteAllText(stored, "blob");
        File.SetAttributes(stored, FileAttributes.ReadOnly);

        var report = await fixture.Projects.RemoveAsync(new RemoveProjectRequest { ProjectId = project.Id, AsksUser = true });

        Assert.True(report.Result.IsSuccess);
        Assert.True(report.ProjectFilesDeleted);
        Assert.Equal([location], fixture.Bin.Asked);
        Assert.False(Directory.Exists(location));
        Assert.Empty(await fixture.Projects.ListAsync());
    }

    [Fact]
    public async Task Cancel_leaves_the_project_its_settings_its_commands_and_its_files_as_they_were()
    {
        var services = new FakeServiceOperations { Startable = true };
        var resolver = new FakeProjectServiceResolver();
        var dependencies = new FakeDeclaredDependencySource();
        var processes = new FakeProjectProcesses();
        using var fixture = Fixture.Create(
            approval: FakeApprovalService.Refusing(), services: services, resolver: resolver, dependencies: dependencies, processes: processes);
        var project = await Chained(fixture, services, resolver, dependencies);
        await fixture.Projects.ConfigureAsync(new ConfigureProjectRequest
        {
            ProjectId = project.Id,
            Values = new Dictionary<string, string> { ["port"] = "8080" },
        });
        await fixture.Projects.StartAsync(project.Id);
        var before = Snapshot(project.Location);
        var asked = processes.Operations.Count;
        var ended = false;

        var report = await fixture.Projects.RemoveAsync(new RemoveProjectRequest
        {
            ProjectId = project.Id,
            AsksUser = true,
            EndFirst = _ =>
            {
                ended = true;
                return Task.CompletedTask;
            },
        });

        Assert.True(report.Result.IsCancelled);
        Assert.False(report.ProjectFilesDeleted);
        Assert.False(ended);
        Assert.Empty(services.Stops);
        Assert.Equal(asked, processes.Operations.Count);
        Assert.Empty(fixture.Bin.Asked);
        Assert.Equal(before, Snapshot(project.Location));
        Assert.Equal(project.Id, Assert.Single(await fixture.Projects.ListAsync()).Id);
        Assert.Equal("8080", (await fixture.Projects.GetConfigurationAsync(project.Id)).Value!.Values["port"]);
        Assert.Equal(ProjectStatus.Running, (await fixture.Projects.StatusAsync(project.Id)).Value!.Status);
    }

    [Fact]
    public async Task What_runs_ends_before_the_project_goes_and_what_others_need_stays_on()
    {
        var services = new FakeServiceOperations { Startable = true };
        var resolver = new FakeProjectServiceResolver();
        var processes = new FakeProjectProcesses();
        using var fixture = Fixture.Create(
            approval: FakeApprovalService.ApprovingEverything(), services: services, resolver: resolver, processes: processes);
        var (shop, blog) = await SharingAsync(fixture, services, resolver);
        await fixture.Projects.StartAsync(shop.Id);
        await fixture.Projects.StartAsync(blog.Id);
        processes.Operations.Clear();
        var stoppedBefore = -1;

        var report = await fixture.Projects.RemoveAsync(new RemoveProjectRequest
        {
            ProjectId = shop.Id,
            AsksUser = true,
            EndFirst = _ =>
            {
                stoppedBefore = services.Stops.Count;
                return Task.CompletedTask;
            },
        });

        Assert.True(report.Result.IsSuccess);
        Assert.Equal(0, stoppedBefore);
        Assert.Equal(["stop:acme-database"], services.Operations.Where(operation => operation.StartsWith("stop", StringComparison.Ordinal)));
        Assert.Equal(["stop", "forget"], processes.Operations);
        Assert.Equal(ProjectStatus.Running, (await fixture.Projects.StatusAsync(blog.Id)).Value!.Status);
        Assert.Equal(blog.Id, Assert.Single(await fixture.Projects.ListAsync()).Id);
    }

    [Fact]
    public async Task Removing_a_project_nobody_started_stops_nothing()
    {
        // The user may have started the same servers for something else.
        using var fixture = StartableFixture(out var services, out var resolver);
        var (shop, _) = await SharingAsync(fixture, services, resolver);
        services.Declaring(Installed("acme-web"), ServiceRunState.Running);

        Assert.True((await fixture.Projects.RemoveAsync(new RemoveProjectRequest { ProjectId = shop.Id, AsksUser = true })).Result.IsSuccess);

        Assert.Empty(services.Stops);
    }

    [Fact]
    public async Task A_service_that_will_not_stop_is_said_and_does_not_hold_the_project()
    {
        var services = new FakeServiceOperations { Startable = true, StopRefusal = Problem.Error(ProblemCodes.ServiceStopFailed) };
        var resolver = new FakeProjectServiceResolver();
        using var fixture = Fixture.Create(services: services, resolver: resolver);
        var (_, blog) = await SharingAsync(fixture, services, resolver);
        await fixture.Projects.StartAsync(blog.Id);

        var report = await fixture.Projects.RemoveAsync(new RemoveProjectRequest { ProjectId = blog.Id, AsksUser = true });

        Assert.True(report.Result.IsPartial);
        Assert.Contains(report.Result.Problems, problem => problem.Code == ProblemCodes.ProjectServiceStopFailed);
        Assert.Contains("registration", report.Result.CompletedSteps);
        Assert.Equal(["stop"], report.Result.IncompleteSteps);
        Assert.DoesNotContain(await fixture.Projects.ListAsync(), project => project.Id == blog.Id);
    }

    [Theory]
    [InlineData(RecycleOutcome.Failed, ProblemCodes.ProjectFilesNotRecycled)]
    [InlineData(RecycleOutcome.Impossible, ProblemCodes.ProjectFilesCannotBeRecycled)]
    public async Task A_folder_that_stays_keeps_its_project_and_can_be_removed_again(RecycleOutcome outcome, string code)
    {
        using var fixture = Fixture.Create(approval: FakeApprovalService.ApprovingEverything());
        var location = fixture.CreateSourceTree();
        var project = await RegisterAsync(fixture, location);
        await fixture.Projects.ConfigureAsync(new ConfigureProjectRequest
        {
            ProjectId = project.Id,
            Values = new Dictionary<string, string> { ["port"] = "8080" },
        });
        var before = Snapshot(location);
        fixture.Bin.Outcome = outcome;
        var request = new RemoveProjectRequest { ProjectId = project.Id, AsksUser = true };

        var report = await fixture.Projects.RemoveAsync(request);

        Assert.Equal(OperationStatus.Failed, report.Result.Status);
        Assert.Equal(code, Assert.Single(report.Result.Problems).Code);
        Assert.False(report.ProjectFilesDeleted);
        Assert.Equal(before, Snapshot(location));
        Assert.Single(await fixture.Projects.ListAsync());
        Assert.Equal("8080", (await fixture.Projects.GetConfigurationAsync(project.Id)).Value!.Values["port"]);

        // The editor is closed, and the same button works.
        fixture.Bin.Outcome = RecycleOutcome.Moved;
        Assert.True((await fixture.Projects.RemoveAsync(request)).Result.IsSuccess);
        Assert.Empty(await fixture.Projects.ListAsync());
    }

    [Fact]
    public async Task A_project_whose_files_are_in_the_bin_goes_as_well_when_it_is_stopped_then()
    {
        using var stop = new CancellationTokenSource();
        using var fixture = Fixture.Create(approval: FakeApprovalService.ApprovingEverything());
        var project = await RegisterAsync(fixture, fixture.CreateSourceTree());
        fixture.Bin.OnMoved = stop.Cancel;

        var report = await fixture.Projects.RemoveAsync(new RemoveProjectRequest { ProjectId = project.Id, AsksUser = true }, stop.Token);

        Assert.True(report.Result.IsSuccess);
        Assert.Empty(await fixture.Projects.ListAsync());
    }

    [Fact]
    public async Task A_project_whose_folder_is_already_gone_can_still_be_removed()
    {
        using var fixture = Fixture.Create(approval: FakeApprovalService.ApprovingEverything());
        var location = fixture.CreateSourceTree();
        var project = await RegisterAsync(fixture, location);
        Directory.Delete(location, recursive: true);

        Assert.True((await fixture.Projects.RemoveAsync(new RemoveProjectRequest { ProjectId = project.Id, AsksUser = true })).Result.IsSuccess);
        Assert.Empty(fixture.Bin.Asked);
        Assert.Empty(await fixture.Projects.ListAsync());
    }

    [Fact]
    public async Task A_registration_that_cannot_be_removed_is_a_failure_that_can_be_tried_again()
    {
        using var fixture = Fixture.Create(new FakeProjectStore { FailWrites = true });
        var location = fixture.CreateSourceTree();

        // Arranged through the store directly, because a store that refuses writes cannot be
        // made to hold a Project through the module.
        var project = new Project
        {
            Id = ProjectId.New(),
            Name = "shop",
            Location = location,
            Type = SampleType(),
            Origin = ProjectOrigin.Registered,
            RegisteredAt = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero),
        };

        fixture.Store.With(project);

        var before = Snapshot(location);

        var report = await fixture.Projects.RemoveAsync(new RemoveProjectRequest { ProjectId = project.Id, AsksUser = true });

        Assert.Equal(OperationStatus.Failed, report.Result.Status);
        Assert.False(report.ProjectFilesDeleted);
        Assert.Equal(before, Snapshot(location));
    }

    [Fact]
    public async Task Removing_a_project_that_is_not_registered_is_reported_and_asks_nothing()
    {
        // Not the idempotent case the store handles. Without the row this workflow does not
        // know which directory the request was about, and guessing is the one thing a
        // removal may never do.
        using var fixture = Fixture.Create(approval: FakeApprovalService.ApprovingEverything());

        var report = await fixture.Projects.RemoveAsync(new RemoveProjectRequest
        {
            ProjectId = ProjectId.New(),
            AsksUser = true,
        });

        Assert.False(report.Result.IsSuccess);
        Assert.False(report.ProjectFilesDeleted);
        Assert.Equal(0, fixture.Approval.RequestCount);
        Assert.Contains(report.Result.Problems, p => p.Code == ProblemCodes.ProjectNotFound);
    }

    [Fact]
    public async Task A_project_registered_at_the_root_of_a_drive_is_never_moved()
    {
        // `04` permits removing a Project's files when the user asks. A Project whose
        // location is a drive root would turn that permission into the removal of a
        // machine, so the refusal sits next to the move — the only code that could get
        // it wrong.
        var bin = new FakeRecycleBin { Outcome = RecycleOutcome.Failed };
        var remover = new FileProjectFileRemover(bin, NullLogger<FileProjectFileRemover>.Instance);

        var root = Path.GetPathRoot(Path.GetTempPath());

        Assert.False(string.IsNullOrEmpty(root));

        var outcome = await remover.RecycleAsync(root!);

        Assert.False(outcome.IsComplete);
        Assert.Contains(outcome.Problems, p => p.Code == ProblemCodes.ProjectLocationRefusedForDeletion);
        Assert.Empty(bin.Asked);
    }

    // ---- Environment assignment (T-304; CR-24; `14` §6.10) ----

    [Fact]
    public async Task A_newly_registered_project_is_assigned_to_no_environment()
    {
        using var fixture = Fixture.Create();
        var project = await RegisterAsync(fixture, fixture.CreateSourceTree());

        var assigned = await fixture.Projects.AssignedEnvironmentAsync(project.Id);

        Assert.True(assigned.IsSuccess);
        Assert.Null(assigned.Value);
    }

    [Fact]
    public async Task A_compatible_environment_is_assigned_and_reads_back()
    {
        using var fixture = Fixture.Create();
        var project = await RegisterAsync(fixture, fixture.CreateSourceTree());

        await fixture.Projects.SetRequirementsAsync(new SetProjectRequirementsRequest
        {
            ProjectId = project.Id,
            Requires = [new PackageRequirement { PackageId = Package("php") }],
        });

        fixture.EnvironmentStore.With("php-stack", "PHP stack", ("php", "8.3.14"));
        var environmentId = Env("php-stack");

        var assign = await fixture.Projects.AssignEnvironmentAsync(project.Id, environmentId);
        Assert.True(assign.IsSuccess);

        var assigned = await fixture.Projects.AssignedEnvironmentAsync(project.Id);

        Assert.True(assigned.IsSuccess);
        Assert.Equal(environmentId, assigned.Value);
    }

    [Fact]
    public async Task An_incompatible_environment_is_refused_and_nothing_is_assigned()
    {
        // `03` and CR-15 draw the same line here that they draw for a Package's own
        // dependencies and an Environment's supplied set: a reference this application would
        // immediately have to call unusable is not one it records.
        using var fixture = Fixture.Create();
        var project = await RegisterAsync(fixture, fixture.CreateSourceTree());

        await fixture.Projects.SetRequirementsAsync(new SetProjectRequirementsRequest
        {
            ProjectId = project.Id,
            Requires = [new PackageRequirement { PackageId = Package("mariadb"), Minimum = "11.0.0" }],
        });

        fixture.EnvironmentStore.With("php-only", "PHP only", ("php", "8.3.14"));

        var assign = await fixture.Projects.AssignEnvironmentAsync(project.Id, Env("php-only"));

        Assert.False(assign.IsSuccess);
        Assert.Contains(assign.Problems, p => p.Code == ProblemCodes.ProjectEnvironmentIncompatible);

        var assigned = await fixture.Projects.AssignedEnvironmentAsync(project.Id);

        Assert.True(assigned.IsSuccess);
        Assert.Null(assigned.Value);
    }

    [Fact]
    public async Task Assigning_an_environment_to_an_unregistered_project_is_refused()
    {
        using var fixture = Fixture.Create();

        fixture.EnvironmentStore.With("php-stack", "PHP stack", ("php", "8.3.14"));

        var result = await fixture.Projects.AssignEnvironmentAsync(ProjectId.New(), Env("php-stack"));

        Assert.False(result.IsSuccess);
        Assert.Contains(result.Problems, p => p.Code == ProblemCodes.ProjectNotFound);
    }

    [Fact]
    public async Task Assigning_a_second_compatible_environment_overwrites_the_first()
    {
        // `04` states no rule against reassignment, and a Project moving to a newer
        // Environment is the ordinary case CR-24's "many Projects to one Environment" answer
        // exists to serve.
        using var fixture = Fixture.Create();
        var project = await RegisterAsync(fixture, fixture.CreateSourceTree());

        fixture.EnvironmentStore.With("php-8-2", "PHP 8.2", ("php", "8.2.29"));
        fixture.EnvironmentStore.With("php-8-3", "PHP 8.3", ("php", "8.3.14"));

        Assert.True((await fixture.Projects.AssignEnvironmentAsync(project.Id, Env("php-8-2"))).IsSuccess);
        Assert.True((await fixture.Projects.AssignEnvironmentAsync(project.Id, Env("php-8-3"))).IsSuccess);

        var assigned = await fixture.Projects.AssignedEnvironmentAsync(project.Id);

        Assert.True(assigned.IsSuccess);
        Assert.Equal(Env("php-8-3"), assigned.Value);
    }

    [Fact]
    public async Task An_environment_DevServer_made_goes_when_the_last_project_leaves_it_and_no_other_does()
    {
        using var fixture = Fixture.Create();
        var (one, other) = (await RegisterAsync(fixture, fixture.CreateSourceTree()), await RegisterAsync(fixture, fixture.CreateSourceTree()));
        await MadeAsync("made", isAutomatic: true);
        await MadeAsync("next", isAutomatic: true);
        await MadeAsync("mine", isAutomatic: false);

        await GiveAsync(one, "made");
        await GiveAsync(other, "made");
        await GiveAsync(one, "mine");
        Assert.Equal(["made", "mine", "next"], await LeftAsync());

        // Given the same one again, it is still used.
        await GiveAsync(other, "made");
        Assert.Contains("made", await LeftAsync());

        await GiveAsync(other, "next");
        await GiveAsync(one, "next");
        Assert.Equal(["mine", "next"], await LeftAsync());

        // Removing a Project is leaving it too, and a removal that was declined is not.
        fixture.Approval.Answer = false;
        Assert.False((await fixture.Projects.RemoveAsync(new RemoveProjectRequest { ProjectId = one.Id, AsksUser = true })).Result.IsSuccess);
        fixture.Approval.Answer = true;
        await fixture.Projects.RemoveAsync(new RemoveProjectRequest { ProjectId = one.Id });
        Assert.Contains("next", await LeftAsync());
        await fixture.Projects.RemoveAsync(new RemoveProjectRequest { ProjectId = other.Id });
        Assert.Equal(["mine"], await LeftAsync());

        async Task MadeAsync(string id, bool isAutomatic) => await fixture.EnvironmentStore.AddAsync(
            new DevelopmentEnvironment { Id = Env(id), Name = id, Supplies = [], CreatedAt = DateTimeOffset.UnixEpoch, IsAutomatic = isAutomatic });

        async Task GiveAsync(Project project, string id) => Assert.True((await fixture.Projects.AssignEnvironmentAsync(project.Id, Env(id))).IsSuccess);

        async Task<string[]> LeftAsync() => [.. (await fixture.EnvironmentStore.GetAllAsync()).Select(environment => environment.Name).Order()];
    }

    [Fact]
    public async Task An_environment_is_deleted_by_hand_only_when_no_project_uses_it()
    {
        using var fixture = Fixture.Create();
        var project = await RegisterAsync(fixture, fixture.CreateSourceTree());
        fixture.EnvironmentStore.With("used", "Used").With("spare", "Spare");
        await fixture.Projects.AssignEnvironmentAsync(project.Id, Env("used"));

        var refused = await fixture.Projects.RemoveEnvironmentAsync(Env("used"));
        Assert.Equal(ProblemCodes.EnvironmentInUse, Assert.Single(refused.Problems).Code);
        Assert.True((await fixture.Projects.RemoveEnvironmentAsync(Env("spare"))).IsSuccess);

        Assert.Equal(["Used"], (await fixture.EnvironmentStore.GetAllAsync()).Select(environment => environment.Name));
    }

    // ---- start, stop and restart (T-308; CR-43, CR-46; `04` Project Operations) ----

    /// <summary>Registers a Project whose Environment supplies a chained database and web server.</summary>
    /// <remarks>
    /// A chain rather than a set, for the reason <c>EnvironmentTests</c> gives: a set would
    /// pass under any order at all and prove nothing about the one CR-46(a) derives.
    /// </remarks>
    private static async Task<Project> Chained(
        Fixture fixture,
        FakeServiceOperations services,
        FakeProjectServiceResolver resolver,
        FakeDeclaredDependencySource dependencies)
    {
        var project = await RegisterAsync(fixture, fixture.CreateSourceTree());

        // Web first, so an order taken from this list rather than from the declarations would
        // start the web server before the database it depends on.
        resolver
            .Supplying(project.Id, Package("acme-web"))
            .Supplying(project.Id, Package("acme-database"));

        dependencies
            .Declaring(Package("acme-database"))
            .Declaring(Package("acme-web"), [new PackageRequirement { PackageId = Package("acme-database") }]);

        services.Declaring(Installed("acme-database"), ServiceRunState.Stopped);
        services.Declaring(Installed("acme-web"), ServiceRunState.Stopped);

        return project;
    }

    [Fact]
    public async Task Starting_a_project_starts_its_environments_services_in_declared_order()
    {
        var services = new FakeServiceOperations { Startable = true };
        var resolver = new FakeProjectServiceResolver();
        var dependencies = new FakeDeclaredDependencySource();

        using var fixture = Fixture.Create(
            services: services, resolver: resolver, dependencies: dependencies);

        var project = await Chained(fixture, services, resolver, dependencies);

        var result = await fixture.Projects.StartAsync(project.Id);

        Assert.True(result.IsSuccess);
        Assert.Equal(["start:acme-database", "start:acme-web"], services.Operations);
    }

    [Fact]
    public async Task What_runs_with_a_project_starts_after_its_servers_and_stops_before_them()
    {
        var order = new List<string>();
        var services = new FakeServiceOperations { Startable = true };
        var resolver = new FakeProjectServiceResolver();
        var dependencies = new FakeDeclaredDependencySource();
        var processes = new FakeProjectProcesses();
        using var fixture = Fixture.Create(services: services, resolver: resolver, dependencies: dependencies, processes: processes);
        var project = await Chained(fixture, services, resolver, dependencies);

        processes.Asked = operation => order.Add($"{operation} with {services.Operations.Count}");
        await fixture.Projects.StartAsync(project.Id);
        await fixture.Projects.StopAsync(project.Id);

        // Its port is known before the web server is told about its site.
        Assert.Equal(["prepare with 0", "start with 2", "stop with 2"], order);
        Assert.Equal(4, services.Operations.Count);
    }

    [Fact]
    public async Task A_command_that_fails_is_said_and_leaves_the_project_running()
    {
        var services = new FakeServiceOperations { Startable = true };
        var resolver = new FakeProjectServiceResolver();
        var dependencies = new FakeDeclaredDependencySource();
        var processes = new FakeProjectProcesses { Refusal = Problem.Error(ProblemCodes.ProjectProcessFailed, component: "Worker") };
        using var fixture = Fixture.Create(services: services, resolver: resolver, dependencies: dependencies, processes: processes);
        var project = await Chained(fixture, services, resolver, dependencies);

        var result = await fixture.Projects.StartAsync(project.Id);

        Assert.True(result.IsSuccess);
        Assert.Equal("Worker", Assert.Single(result.Problems).Component);
        Assert.Equal(ProjectStatus.Running, (await fixture.Projects.StatusAsync(project.Id)).Value!.Status);
    }

    [Theory]
    [InlineData(null, ProjectStatus.Running)]     // a web server answers, or somebody else starts the program
    [InlineData(true, ProjectStatus.Running)]
    [InlineData(false, ProjectStatus.Stopped)]
    public async Task A_project_whose_own_program_ended_does_not_run(bool? answers, ProjectStatus expected)
    {
        var services = new FakeServiceOperations { Startable = true };
        var resolver = new FakeProjectServiceResolver();
        var dependencies = new FakeDeclaredDependencySource();
        using var fixture = Fixture.Create(
            services: services, resolver: resolver, dependencies: dependencies, processes: new FakeProjectProcesses { Answers = answers });
        var project = await Chained(fixture, services, resolver, dependencies);

        await fixture.Projects.StartAsync(project.Id);

        Assert.Equal(expected, (await fixture.Projects.StatusAsync(project.Id)).Value!.Status);
    }

    [Fact]
    public async Task What_a_removed_project_ran_is_forgotten()
    {
        var processes = new FakeProjectProcesses();
        using var fixture = Fixture.Create(processes: processes);
        var project = (await fixture.Projects.RegisterAsync(new ProjectRegistrationRequest
        {
            Name = "Shop", Location = fixture.CreateSourceTree(), Type = SampleType(),
        })).Value!;

        await fixture.Projects.RemoveAsync(new RemoveProjectRequest { ProjectId = project.Id });

        Assert.Equal(["forget"], processes.Operations);
    }

    [Fact]
    public async Task Every_service_a_project_starts_is_recorded_as_that_projects()
    {
        // CR-4 needs to know not merely that this application started something, but on whose
        // behalf — which is why a Project starts through its own Service Manager edge rather
        // than through the capability that resolved the services (CR-43).
        using var fixture = StartableFixture(out var services, out var resolver);

        var project = await RegisterAsync(fixture, fixture.CreateSourceTree());
        resolver.Supplying(project.Id, Package("acme-database"));
        services.Declaring(Installed("acme-database"), ServiceRunState.Stopped);

        await fixture.Projects.StartAsync(project.Id);

        var request = Assert.Single(services.Starts);
        Assert.Equal(ServiceRequester.ForProject(project.Id), request.RequestedBy);
    }

    [Fact]
    public async Task Stopping_a_project_stops_its_services_in_the_reverse_of_that_order()
    {
        var services = new FakeServiceOperations { Startable = true };
        var resolver = new FakeProjectServiceResolver();
        var dependencies = new FakeDeclaredDependencySource();

        using var fixture = Fixture.Create(
            services: services, resolver: resolver, dependencies: dependencies);

        var project = await Chained(fixture, services, resolver, dependencies);

        var result = await fixture.Projects.StopAsync(project.Id);

        Assert.True(result.IsSuccess);
        Assert.Equal(["stop:acme-web", "stop:acme-database"], services.Operations);
    }

    /// <summary>Two Projects on one web server: "shop" has a database of its own.</summary>
    private static async Task<(Project Shop, Project Blog)> SharingAsync(
        Fixture fixture, FakeServiceOperations services, FakeProjectServiceResolver resolver)
    {
        var shop = await RegisterAsync(fixture, fixture.CreateSourceTree("shop"), "shop");
        var blog = await RegisterAsync(fixture, fixture.CreateSourceTree("blog"), "blog");

        resolver
            .Supplying(shop.Id, Package("acme-database"))
            .Supplying(shop.Id, Package("acme-web"))
            .Supplying(blog.Id, Package("acme-web"));

        services.Declaring(Installed("acme-database"), ServiceRunState.Stopped);
        services.Declaring(Installed("acme-web"), ServiceRunState.Stopped);

        return (shop, blog);
    }

    [Fact]
    public async Task Stopping_a_project_leaves_what_another_running_one_needs_and_says_so()
    {
        using var fixture = StartableFixture(out var services, out var resolver);
        var (shop, blog) = await SharingAsync(fixture, services, resolver);
        await fixture.Projects.StartAsync(shop.Id);
        await fixture.Projects.StartAsync(blog.Id);

        var result = await fixture.Projects.StopAsync(shop.Id);

        Assert.True(result.IsSuccess);
        Assert.Equal(["stop:acme-database"], services.Operations.Where(operation => operation.StartsWith("stop", StringComparison.Ordinal)));

        var kept = Assert.Single(result.Problems, problem => problem.Code == ProblemCodes.ProjectServicesKept);
        Assert.Equal("blog", kept.Component);
        Assert.Equal("acme-web 1.0.0", kept.Detail);

        Assert.Equal(ProjectStatus.Stopped, (await fixture.Projects.StatusAsync(shop.Id)).Value!.Status);
        Assert.Equal(ProjectStatus.Running, (await fixture.Projects.StatusAsync(blog.Id)).Value!.Status);

        // The last one takes everything with it, and has nothing to explain.
        var last = await fixture.Projects.StopAsync(blog.Id);
        Assert.Empty(last.Problems);
        Assert.Contains("stop:acme-web", services.Operations);
    }

    [Fact]
    public async Task A_project_nobody_started_keeps_nothing_running()
    {
        using var fixture = StartableFixture(out var services, out var resolver);
        var (shop, _) = await SharingAsync(fixture, services, resolver);
        await fixture.Projects.StartAsync(shop.Id);

        var result = await fixture.Projects.StopAsync(shop.Id);

        Assert.Empty(result.Problems);
        Assert.Contains("stop:acme-web", services.Operations);
    }

    [Fact]
    public async Task Another_version_of_the_same_package_is_not_shared()
    {
        using var fixture = StartableFixture(out var services, out var resolver);
        var shop = await RegisterAsync(fixture, fixture.CreateSourceTree("shop"), "shop");
        var blog = await RegisterAsync(fixture, fixture.CreateSourceTree("blog"), "blog");
        resolver.Supplying(shop.Id, Package("acme-web")).Supplying(blog.Id, Package("acme-web"), "2.0.0");
        services.Declaring(Installed("acme-web"), ServiceRunState.Stopped);
        services.Declaring(Installed("acme-web") with { Version = "2.0.0" }, ServiceRunState.Stopped);
        await fixture.Projects.StartAsync(shop.Id);
        await fixture.Projects.StartAsync(blog.Id);

        var result = await fixture.Projects.StopAsync(shop.Id);

        Assert.Empty(result.Problems);
        Assert.Equal("1.0.0", Assert.Single(services.Stops).Installation.Version);
    }

    [Fact]
    public async Task A_project_that_went_down_since_is_forgotten_when_another_starts()
    {
        // Windows was restarted: yesterday's projects are down, and starting one is about that one.
        using var fixture = StartableFixture(out var services, out var resolver);
        var (shop, blog) = await SharingAsync(fixture, services, resolver);
        await fixture.Projects.StartAsync(blog.Id);
        services.Declaring(Installed("acme-web"), ServiceRunState.Stopped);

        await fixture.Projects.StartAsync(shop.Id);

        Assert.Equal(ProjectStatus.Stopped, (await fixture.Projects.StatusAsync(blog.Id)).Value!.Status);
        Assert.Empty((await fixture.Projects.StopAsync(shop.Id)).Problems);
    }

    [Fact]
    public async Task A_project_that_could_not_be_stopped_is_still_running()
    {
        var services = new FakeServiceOperations { Startable = true, StopRefusal = Problem.Error(ProblemCodes.ServiceStopFailed) };
        var resolver = new FakeProjectServiceResolver();
        using var fixture = Fixture.Create(services: services, resolver: resolver);
        var (_, blog) = await SharingAsync(fixture, services, resolver);
        await fixture.Projects.StartAsync(blog.Id);

        Assert.False((await fixture.Projects.StopAsync(blog.Id)).IsSuccess);
        Assert.Equal(ProjectStatus.Running, (await fixture.Projects.StatusAsync(blog.Id)).Value!.Status);
    }

    [Fact]
    public async Task Restarting_a_project_stops_everything_before_starting_anything()
    {
        // Two whole sweeps, not one restart per service: restarting each where it stands would
        // bring the database down while the web server talking to it is still up.
        var services = new FakeServiceOperations { Startable = true };
        var resolver = new FakeProjectServiceResolver();
        var dependencies = new FakeDeclaredDependencySource();

        using var fixture = Fixture.Create(
            services: services, resolver: resolver, dependencies: dependencies);

        var project = await Chained(fixture, services, resolver, dependencies);

        var result = await fixture.Projects.RestartAsync(project.Id);

        Assert.True(result.IsSuccess);

        Assert.Equal(
            ["stop:acme-web", "stop:acme-database", "start:acme-database", "start:acme-web"],
            services.Operations);
    }

    [Fact]
    public async Task A_service_that_fails_to_start_does_not_stop_the_ones_that_do_not_depend_on_it()
    {
        // CR-46(b), as the owner answered it: the failing service stops along with what depends
        // on it, and everything else continues and starts. Here nothing depends on the web
        // server, so the database it was going to talk to is still running when this returns.
        var services = new FakeServiceOperations { Startable = true };
        var resolver = new FakeProjectServiceResolver();
        var dependencies = new FakeDeclaredDependencySource();

        using var fixture = Fixture.Create(
            services: services, resolver: resolver, dependencies: dependencies);

        var project = await Chained(fixture, services, resolver, dependencies);
        services.Unstartable.Add("acme-web");

        var result = await fixture.Projects.StartAsync(project.Id);

        Assert.False(result.IsSuccess);
        Assert.DoesNotContain("stop:acme-database", services.Operations);
        Assert.Contains(result.Problems, p => p.Code == ProblemCodes.ProjectServiceStartFailed);
    }

    [Fact]
    public async Task A_project_that_is_still_being_made_is_not_started()
    {
        // It is on the list from its first second, and its own programs would only complain (CR-88).
        var activity = new ProjectActivity();
        var services = new FakeServiceOperations { Startable = true };
        var resolver = new FakeProjectServiceResolver();
        var processes = new FakeProjectProcesses();
        using var fixture = Fixture.Create(services: services, resolver: resolver, processes: processes, activity: activity);
        var project = await RegisterAsync(fixture, fixture.CreateSourceTree());
        resolver.Supplying(project.Id, Package("acme-database"));
        services.Declaring(Installed("acme-database"), ServiceRunState.Stopped);

        using (var making = activity.Begin(ProjectJobKind.Make, "shop"))
        {
            making.Concerns(project.Id);

            foreach (var refused in new[] { await fixture.Projects.StartAsync(project.Id), await fixture.Projects.RestartAsync(project.Id) })
            {
                Assert.False(refused.IsSuccess);
                Assert.Equal((ProblemCodes.ProjectBeingMade, project.Name), (Assert.Single(refused.Problems).Code, refused.Problems[0].Component));
            }

            Assert.Single(activity.Current);
        }

        Assert.Empty(services.Operations);
        Assert.Empty(processes.Operations);

        // Starting one says so to everybody, and gets in nobody's way.
        var seen = new List<ProjectJobKind>();
        activity.Changed += (_, _) => seen.AddRange(activity.Current.Where(job => job.Project == project.Id).Select(job => job.Kind));
        Assert.True((await fixture.Projects.StartAsync(project.Id)).IsSuccess);
        Assert.True((await fixture.Projects.RestartAsync(project.Id)).IsSuccess);
        Assert.True((await fixture.Projects.StopAsync(project.Id)).IsSuccess);
        Assert.Equal([ProjectJobKind.Start, ProjectJobKind.Restart, ProjectJobKind.Stop], seen);
        Assert.Empty(activity.Current);
    }

    [Fact]
    public async Task Preparing_that_begins_at_the_same_moment_keeps_a_project_from_starting()
    {
        var activity = new ProjectActivity();
        var services = new FakeServiceOperations { Startable = true };
        var resolver = new FakeProjectServiceResolver();
        using var fixture = Fixture.Create(services: services, resolver: resolver, activity: activity);
        var project = await RegisterAsync(fixture, fixture.CreateSourceTree());
        resolver.Supplying(project.Id, Package("acme-database"));
        services.Declaring(Installed("acme-database"), ServiceRunState.Stopped);
        IProjectJobHandle? preparing = null;
        activity.Changed += (_, _) =>
        {
            if (preparing is null && activity.Current is [{ Kind: ProjectJobKind.Start }])
            {
                preparing = activity.Begin(ProjectJobKind.SetUp, "shop", project.Id);
            }
        };

        var refused = await fixture.Projects.StartAsync(project.Id);

        Assert.Equal(ProblemCodes.ProjectBeingMade, Assert.Single(refused.Problems).Code);
        Assert.Empty(services.Operations);
        preparing!.Dispose();
    }

    [Fact]
    public async Task While_it_is_prepared_the_user_cannot_remove_it_and_what_makes_it_can()
    {
        var activity = new ProjectActivity();
        using var fixture = Fixture.Create(approval: FakeApprovalService.ApprovingEverything(), activity: activity);
        var project = await RegisterAsync(fixture, fixture.CreateSourceTree());

        using (activity.Begin(ProjectJobKind.SetUp, "shop", project.Id))
        {
            var refused = await fixture.Projects.RemoveAsync(new RemoveProjectRequest { ProjectId = project.Id, AsksUser = true });
            Assert.Equal(ProblemCodes.ProjectBeingMade, Assert.Single(refused.Result.Problems).Code);
            Assert.True(Directory.Exists(project.Location));
            Assert.Single(await fixture.Projects.ListAsync());

            Assert.True((await fixture.Projects.RemoveAsync(new RemoveProjectRequest { ProjectId = project.Id })).Result.IsSuccess);
        }
    }

    [Fact]
    public async Task A_project_whose_preparing_was_cut_short_is_not_started_and_says_that_it_is_prepared_again()
    {
        var services = new FakeServiceOperations { Startable = true };
        using var fixture = Fixture.Create(services: services);
        var project = await RegisterAsync(fixture, fixture.CreateSourceTree());
        var written = (await fixture.Projects.GetConfigurationAsync(project.Id)).Value!;
        Assert.Equal((false, null, 0), (written.IsPreparing, written.UnfilledDatabase, written.NotMissed.Count));
        await fixture.Configuration.WriteAsync(written with { IsUnfinished = true, IsPreparing = true, UnfilledDatabase = "shop", NotMissed = ["vendor"] });

        Assert.Equal(ProblemCodes.ProjectNotPrepared, Assert.Single((await fixture.Projects.StartAsync(project.Id)).Problems).Code);
        Assert.Equal(ProblemCodes.ProjectNotPrepared, Assert.Single((await fixture.Projects.RestartAsync(project.Id)).Problems).Code);
        Assert.Empty(services.Operations);

        // Changing something else about it takes none of that back.
        await fixture.Projects.ConfigureAsync(new ConfigureProjectRequest { ProjectId = project.Id, Values = new Dictionary<string, string> { ["one"] = "1" } });
        var after = (await fixture.Projects.GetConfigurationAsync(project.Id)).Value!;
        Assert.Equal((true, "shop", "vendor"), (after.IsPreparing, after.UnfilledDatabase, Assert.Single(after.NotMissed)));
    }

    [Fact]
    public async Task A_project_that_was_never_finished_is_not_started_and_can_be_removed()
    {
        // Also when it is another program of this application that asks, or the next run of it.
        var services = new FakeServiceOperations { Startable = true };
        using var fixture = Fixture.Create(services: services);
        var project = await RegisterAsync(fixture, fixture.CreateSourceTree());
        var written = (await fixture.Projects.GetConfigurationAsync(project.Id)).Value!;
        Assert.False(written.IsUnfinished);
        Assert.True((await fixture.Configuration.WriteAsync(written with { IsUnfinished = true })).IsSuccess);

        Assert.Equal(ProblemCodes.ProjectUnfinished, Assert.Single((await fixture.Projects.StartAsync(project.Id)).Problems).Code);
        Assert.Empty(services.Operations);

        // Changing something else about it does not finish it.
        await fixture.Projects.ConfigureAsync(new ConfigureProjectRequest { ProjectId = project.Id, Values = new Dictionary<string, string> { ["one"] = "1" } });
        Assert.True((await fixture.Projects.GetConfigurationAsync(project.Id)).Value!.IsUnfinished);

        var removed = await fixture.Projects.RemoveAsync(new RemoveProjectRequest { ProjectId = project.Id });
        Assert.True(removed.Result.IsSuccess);
        Assert.Empty(await fixture.Projects.ListAsync());
    }

    [Fact]
    public async Task A_start_refuses_before_touching_anything_when_a_requirement_is_unmet()
    {
        // `04`: "The application shall verify required Packages before starting the Project."
        // Before, not alongside — starting the services of a Project whose requirements are
        // unmet would fail at the point of use, after the user was told it had started.
        using var fixture = StartableFixture(out var services, out var resolver);

        var project = await RegisterAsync(fixture, fixture.CreateSourceTree());
        resolver.Supplying(project.Id, Package("acme-database"));

        await fixture.Projects.SetRequirementsAsync(new SetProjectRequirementsRequest
        {
            ProjectId = project.Id,
            Requires = [new PackageRequirement { PackageId = Package("acme-database") }],
        });

        var result = await fixture.Projects.StartAsync(project.Id);

        Assert.False(result.IsSuccess);
        Assert.Contains(result.Problems, p => p.Code == ProblemCodes.ProjectRequirementsUnmet);
        Assert.Empty(services.Operations);
    }

    [Fact]
    public async Task A_stop_runs_even_when_a_requirement_is_unmet()
    {
        // Deliberately not symmetrical with the start. Stopping is how a user recovers from a
        // machine that has drifted, and refusing it because something is missing would leave
        // them with services running and no way to stop them from this application.
        using var fixture = StartableFixture(out var services, out var resolver);

        var project = await RegisterAsync(fixture, fixture.CreateSourceTree());
        resolver.Supplying(project.Id, Package("acme-database"));
        services.Declaring(Installed("acme-database"), ServiceRunState.Running);

        await fixture.Projects.SetRequirementsAsync(new SetProjectRequirementsRequest
        {
            ProjectId = project.Id,
            Requires = [new PackageRequirement { PackageId = Package("acme-database") }],
        });

        var result = await fixture.Projects.StopAsync(project.Id);

        Assert.True(result.IsSuccess);
        Assert.Equal(["stop:acme-database"], services.Operations);
    }

    [Fact]
    public async Task A_project_with_no_environment_is_told_so_rather_than_started_with_nothing()
    {
        // An empty list and "you have not said what this runs on" would both render as a start
        // that did nothing, and only one of them has an action the user can take.
        var services = new FakeServiceOperations { Startable = true };

        var resolver = new FakeProjectServiceResolver
        {
            Refusal = Problem.Error(ProblemCodes.ProjectEnvironmentUnassigned),
        };

        using var fixture = Fixture.Create(services: services, resolver: resolver);

        var project = await RegisterAsync(fixture, fixture.CreateSourceTree());

        var result = await fixture.Projects.StartAsync(project.Id);

        Assert.False(result.IsSuccess);
        Assert.Contains(result.Problems, p => p.Code == ProblemCodes.ProjectEnvironmentUnassigned);
        Assert.Empty(services.Operations);
    }
}
