using DevServer.Core.Abstractions;
using DevServer.Core.Capabilities;
using DevServer.Core.Domain;
using DevServer.Core.Modules.EnvironmentManager;
using DevServer.Core.Modules.ProjectManager;
using DevServer.Core.Results;
using DevServer.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DevServer.Tests.Capabilities;

/// <summary>Making a new Project, and leaving nothing when it cannot be finished (CR-65).</summary>
public sealed class ProjectCreatorTests
{
    private static readonly PackageId Runtime = Id("runtime");
    private static readonly PackageId Maker = Id("maker");
    private static readonly PackageId Store = Id("store");
    private static readonly PackageId Mail = Id("mail");
    private static readonly ProjectType Kind = ProjectType.TryCreate("acme", out var type) ? type.Value : default;

    private readonly FakeProjectOperations _projects = new();
    private readonly FakeEnvironmentOperations _environments = new();
    private readonly FakeDatabases _databases = new();
    private readonly FakeSuppliedServiceControl _services = new();
    private readonly FakeProjectSites _sites = new();
    private readonly FakePackageConfigurationStore _configuration = new();
    private readonly List<PackageId> _installed = [Runtime, Maker, Store, Mail];
    private FakeProjectBuilder _builder = new();
    private readonly FakeProjectConfigurationStore _written = new();
    private readonly ProjectActivity _activity = new();
    private ProjectSettings? _made;
    private readonly RunningWork _work = new();

    private ProjectSettings Settings() => _made!;

    private static PackageId Id(string value) => PackageId.TryCreate(value, out var id) ? id.Value : default;

    private ProjectCreator Creator()
    {
        var environment = new DevelopmentEnvironment
        {
            Id = EnvironmentId.New(),
            Name = "All",
            CreatedAt = DateTimeOffset.UnixEpoch,
            Supplies =
            [
                new SuppliedPackage { PackageId = Runtime, Version = "1" },
                new SuppliedPackage { PackageId = Store, Version = "1" },
                new SuppliedPackage { PackageId = Mail, Version = "1" },
            ],
        };
        _environments.With(environment);

        if (_databases.Servers.Count == 0)
        {
            _databases.Add(Store, "1", running: false);
        }

        var versions = new FakeVersionManager
        {
            Installed = _installed.ToDictionary(id => id, id => (IReadOnlyList<InstallationRecord>)[FakeVersionManager.Record(id, "1")]),
        };

        foreach (var (id, values) in new (PackageId, Dictionary<string, string>)[]
        {
            (Store, new() { ["port"] = "3000" }), (Mail, new() { ["mailPort"] = "2525" }), (Runtime, new() { ["port"] = "9000" }),
        })
        {
            _configuration.With(
                new PackageConfiguration { PackageId = id, Version = "1", Values = values, DeclarationRevision = "1" },
                FakeVersionManager.Record(id, "1").InstallRoot);
        }

        var types = new Types();
        _made = new ProjectSettings(_projects, _environments, types, _sites, versions, _configuration, _databases, _builder);

        return new ProjectCreator(
            types, _builder, _projects, new Assigning(_projects, environment.Id), new FakeProjectTools(), _made, _environments,
            versions, new FakePackageIndexSource { Packages = [FakePackageIndexSource.Summary("maker", PackageType.DevelopmentTool, "1") with { Name = "The Maker" }] },
            _databases, _services, _written, _activity, NullLogger<ProjectCreator>.Instance, _work);
    }

    private static NewProjectRequest Request(string name = "My Shop") => new() { Name = name, Parent = @"D:\sites", Type = Kind };

    [Fact]
    public async Task It_makes_the_files_then_the_database_then_the_settings_then_the_rest()
    {
        var result = await Creator().CreateAsync(Request());

        Assert.Equal(["claim", "maker", "settings", "with", "runtime"], _builder.Operations);
        Assert.Equal(["store"], _services.Started);
        Assert.Equal("my_shop", result.Value!.Database);
        Assert.Equal(@"D:\sites\My Shop", result.Value.Project!.Location);
        Assert.Equal("My Shop", _builder.Written["NAME"]);
        Assert.Equal("127.0.0.1:3000/my_shop/admin", _builder.Written["DATABASE"]);
        Assert.Equal("2525", _builder.Written["MAIL"]);
        Assert.Equal(64, _builder.Written["KEY"].Length);

        // Nothing is known about it, so the file keeps what it has.
        Assert.False(_builder.Written.ContainsKey("ADDRESS"));
        Assert.False(_builder.Written.ContainsKey("OTHER"));
        Assert.False(_builder.Written.ContainsKey("FILE"));
    }

    /// <summary>A project that could not sign in to its own database would end with the first page (CR-109).</summary>
    [Fact]
    public async Task The_settings_sign_in_as_the_user_said()
    {
        await Creator().CreateAsync(Request());
        Assert.Equal((string.Empty, "store://admin@127.0.0.1"), (_builder.Written["PASSWORD"], _builder.Written["URL"]));

        var server = _databases.Servers.FindIndex(one => one.PackageId == Store);
        _databases.Servers[server] = _databases.Servers[server] with
        {
            Connection = new DatabaseConnection { PackageId = Store, Id = "1", User = "admin", Password = "a b@/c" },
        };
        await Creator().CreateAsync(Request("Other"));

        Assert.Equal(("a b@/c", "store://admin:a%20b%40%2Fc@127.0.0.1"), (_builder.Written["PASSWORD"], _builder.Written["URL"]));
    }

    [Fact]
    public async Task Without_a_database_server_it_is_set_up_for_a_file()
    {
        _databases.Add(Mail, "9", running: false);

        await Creator().CreateAsync(Request());

        Assert.Equal(["claim", "maker", "settings", "without", "runtime"], _builder.Operations);
        Assert.Equal("shop.sqlite", _builder.Written["FILE"]);
        Assert.False(_builder.Written.ContainsKey("DATABASE"));
    }

    [Fact]
    public async Task A_database_that_moved_is_followed_by_the_projects_that_named_it()
    {
        var creator = Creator();
        await creator.CreateAsync(Request());
        var settings = Settings();

        _builder.Settings["DATABASE"] = "127.0.0.1:3000/my_shop/admin";
        _builder.Settings["MAIL"] = "2525";
        await settings.MovePortAsync(Store, 3000, 3005);
        Assert.DoesNotContain("3005", string.Join(' ', _builder.Written.Values));

        _builder.Settings["PORT"] = "3000";
        _builder.Settings["HOST"] = "db.example.test";
        await settings.MovePortAsync(Store, 3000, 3005);
        Assert.False(_builder.Written.GetValueOrDefault("PORT") == "3005");

        _builder.Settings["HOST"] = "127.0.0.1";
        await settings.MovePortAsync(Store, 3000, 3005);
        var moved = new Dictionary<string, string> { ["DATABASE"] = "127.0.0.1:3005/my_shop/admin", ["PORT"] = "3005" };
        Assert.Equal(moved, _builder.Written);

        await settings.MovePortAsync(Store, 3306, 3005);
        Assert.Equal(moved, _builder.Written);
    }

    [Fact]
    public async Task Without_what_it_needs_nothing_is_made()
    {
        _installed.Remove(Maker);

        var result = await Creator().CreateAsync(Request());

        Assert.Null(result.Value!.Project);
        Assert.Equal(["The Maker"], Assert.Single(result.Value.Missing));
        Assert.Empty(_builder.Operations);
        Assert.Empty(_projects.Registered);
    }

    [Theory]
    [InlineData("maker", false)]
    [InlineData("settings", true)]
    [InlineData("runtime", true)]
    public async Task A_failure_takes_away_everything_that_was_made(string step, bool hadDatabase)
    {
        _builder = new FakeProjectBuilder { FailingAt = step };

        var result = await Creator().CreateAsync(Request());

        Assert.Equal(ProblemCodes.ProjectWorkFailed, Assert.Single(result.Problems).Code);
        Assert.Equal(@"discard D:\sites\My Shop", _builder.Operations[^1]);
        Assert.Empty(_projects.Registered);
        Assert.Equal(hadDatabase, _databases.Operations.Contains("remove my_shop"));
        Assert.Empty(_databases.Content["store 1"]);
    }

    [Fact]
    public async Task Stopping_it_takes_everything_away_too()
    {
        using var stop = new CancellationTokenSource();
        _builder = new FakeProjectBuilder { During = program => { if (program == "runtime") { stop.Cancel(); } } };

        var result = await Creator().CreateAsync(Request(), null, stop.Token);

        Assert.True(result.IsCancelled);
        Assert.Contains("remove my_shop", _databases.Operations);
        Assert.Empty(_projects.Registered);
    }

    [Fact]
    public async Task Stopped_from_the_list_of_running_work_it_is_over_only_when_everything_is_taken_away()
    {
        RunningWorkItem? seen = null;
        var left = -1;
        _builder = new FakeProjectBuilder { During = program =>
        {
            if (program == "runtime")
            {
                seen = _work.Current.Single();
                _work.Stop(seen.Id);
            }
        } };
        _work.Changed += (_, _) => left = _work.Current.Count == 0 ? _projects.Registered.Count : -1;

        var result = await Creator().CreateAsync(Request());

        Assert.True(result.IsCancelled);
        Assert.Equal((RunningWorkKind.CreateProject, "My Shop"), (seen!.Kind, seen.Name));
        Assert.Contains("remove my_shop", _databases.Operations);
        Assert.Equal(0, left);
    }

    [Fact]
    public async Task Everybody_sees_how_far_it_is_and_that_it_is_not_finished_yet()
    {
        var seen = new List<(string Program, ProjectJobStep Step, bool IsListed, bool IsUnfinished)>();
        _builder = new FakeProjectBuilder
        {
            During = program =>
            {
                var job = Assert.Single(_activity.Current);
                seen.Add((program, job.Steps[^1].Step, job.Project == _projects.Registered.Single().Id, _written.Written[job.Project!.Value].IsUnfinished));
            },
        };
        var told = new List<NewProjectProgress>();

        var result = await Creator().CreateAsync(Request(), new Told(told));

        Assert.Equal(
            [("maker", ProjectJobStep.Files, true, true), ("with", ProjectJobStep.Finishing, true, true), ("runtime", ProjectJobStep.Finishing, true, true)], seen);
        Assert.Empty(_activity.Current);
        Assert.False(_written.Written[result.Value!.Project!.Id].IsUnfinished);

        // The one who asked is told once that it is on the list, before anything is fetched.
        Assert.Equal(result.Value.Project.Id, Assert.Single(told, progress => progress.Project is not null).Project);
        Assert.True(told.FindIndex(progress => progress.Project is not null) < told.FindIndex(progress => progress.Stage is NewProjectStage.Files));
    }

    [Fact]
    public async Task Whoever_looks_can_stop_it_and_it_is_on_the_list_until_its_folder_is_gone()
    {
        var steps = new List<ProjectJobStep>();
        _builder = new FakeProjectBuilder
        {
            During = program => { if (program == "runtime") { _activity.Stop(_activity.Current[0].Id); } },
            Discarding = () => Assert.True(_written.Written[Assert.Single(_projects.Registered).Id].IsUnfinished),
        };
        _activity.Changed += (_, _) => steps.AddRange(_activity.Current.SelectMany(job => job.Steps).Select(step => step.Step).Except(steps).ToArray());

        var result = await Creator().CreateAsync(Request());

        Assert.True(result.IsCancelled);
        Assert.Equal(
            [ProjectJobStep.Preparing, ProjectJobStep.Files, ProjectJobStep.Database, ProjectJobStep.Finishing, ProjectJobStep.TakingAway], steps);
        Assert.Contains("remove my_shop", _databases.Operations);
        Assert.Equal(@"discard D:\sites\My Shop", _builder.Operations[^1]);
        Assert.Empty(_projects.Registered);
        Assert.Empty(_activity.Current);
    }

    [Fact]
    public async Task One_that_cannot_be_marked_as_unfinished_is_not_begun()
    {
        _written.WriteRefusal = Problem.Error(ProblemCodes.ConfigurationWriteFailed);

        var result = await Creator().CreateAsync(Request());

        Assert.False(result.IsSuccess);
        Assert.Equal(["claim", @"discard D:\sites\My Shop"], _builder.Operations);
        Assert.Empty(_projects.Registered);
    }

    private sealed class Told(List<NewProjectProgress> into) : IProgress<NewProjectProgress>
    {
        public void Report(NewProjectProgress value) => into.Add(value);
    }

    [Fact]
    public async Task Another_database_is_never_shared_or_removed()
    {
        _databases.Add(Store, "1", running: true, "my_shop");
        _databases.Failing.Add("create");

        var result = await Creator().CreateAsync(Request());

        Assert.False(result.IsSuccess);
        Assert.DoesNotContain(_databases.Operations, operation => operation.StartsWith("remove", StringComparison.Ordinal));
        Assert.Equal(["my_shop"], _databases.Content["store 1"]);
    }

    private sealed class Types : IProjectTypeSource
    {
        public Task<OperationResult<IReadOnlyList<ProjectTypeMarks>>> ReadAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(OperationResult<IReadOnlyList<ProjectTypeMarks>>.Success(
            [
                new ProjectTypeMarks
                {
                    Type = Kind,
                    Name = "Acme",
                    Needs = [[Runtime]],
                    Settings = new ProjectSettingsFile
                    {
                        File = "settings",
                        Format = ProjectSettingsFormat.Env,
                        Values = new Dictionary<string, string> { ["NAME"] = "{name}", ["ADDRESS"] = "{address}" },
                        Secrets = ["KEY"],
                        Without = new Dictionary<string, string> { ["FILE"] = "shop.sqlite" },
                        With =
                        [
                            new PackageSettings([Store], new Dictionary<string, string> { ["DATABASE"] = "127.0.0.1:{port}/{database}/{user}", ["HOST"] = "127.0.0.1", ["PORT"] = "{port}", ["PASSWORD"] = "{password}", ["URL"] = "store://{login}@127.0.0.1" }),
                            new PackageSettings([Mail], new Dictionary<string, string> { ["MAIL"] = "{mailPort}" }),
                            new PackageSettings([Maker], new Dictionary<string, string> { ["OTHER"] = "x" }),
                        ],
                    },
                    Create = new ProjectRecipe
                    {
                        Needs = [[Maker]],
                        Fetch = [new ProjectWork { Run = "maker" }],
                        Finish =
                        [
                            new ProjectWork { Run = "with", With = [Store] },
                            new ProjectWork { Run = "without", With = [] },
                            new ProjectWork { Run = "other", With = [Mail] },
                            new ProjectWork { Run = "runtime" },
                        ],
                    },
                },
            ]));
    }

    private sealed class Assigning(FakeProjectOperations projects, EnvironmentId environment) : IProjectEnvironmentSetup
    {
        public async Task<OperationResult<ProjectEnvironmentOutcome>> SetUpAsync(ProjectId projectId, CancellationToken cancellationToken = default)
        {
            await projects.AssignEnvironmentAsync(projectId, environment, cancellationToken);
            return OperationResult<ProjectEnvironmentOutcome>.Success(new ProjectEnvironmentOutcome { EnvironmentName = "All" });
        }

        public Task<OperationResult<ProjectEnvironmentOutcome>> SetUpAsync(
            ProjectId projectId, SuppliedPackage chosen, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<OperationResult<ProjectEnvironmentOutcome>> ChooseAgainAsync(ProjectId projectId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<ProjectRuntime>> RuntimesAsync(ProjectId projectId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ProjectRuntime>>([]);

        public Task<OperationResult<ProjectEnvironmentOutcome>> UseRuntimeAsync(
            ProjectId projectId, PackageId packageId, string version, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
