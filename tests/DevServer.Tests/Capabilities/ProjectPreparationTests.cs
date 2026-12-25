using DevServer.Core.Abstractions;
using DevServer.Core.Capabilities;
using DevServer.Core.Domain;
using DevServer.Core.Modules.EnvironmentManager;
using DevServer.Core.Modules.PackageManager;
using DevServer.Core.Results;
using DevServer.Infrastructure.Discovery;
using DevServer.Infrastructure.Projects;
using DevServer.Packages.Declarations;
using DevServer.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DevServer.Tests.Capabilities;

/// <summary>
/// Preparing a Project that came from a repository, with the kinds that are shipped, real folders and programs that
/// only write down that they ran.
/// </summary>
public sealed class ProjectPreparationTests : IDisposable
{
    private const string Example = """
        APP_NAME=Laravel
        APP_KEY=
        APP_URL=http://localhost
        DB_CONNECTION=mysql
        DB_HOST=127.0.0.1
        DB_PORT=3306
        DB_DATABASE=laravel
        DB_USERNAME=root
        DB_PASSWORD=
        """;

    /// <summary>Settings of the user's own, that lead to the server of these tests.</summary>
    private const string Mine = """
        # mine
        APP_KEY=base64:mine
        DB_CONNECTION=mysql
        DB_HOST=localhost
        DB_PORT=3000
        DB_DATABASE=orders
        DB_USERNAME=admin
        DB_PASSWORD=
        MAIL_HOST=smtp.example.test
        """;

    /// <summary>Like the real one: only in the line that is there for it.</summary>
    private const string MakesTheKey =
        "((findstr /b APP_KEY= .env >nul || exit /b 1) & (echo APP_KEY=base64:made>.new) & findstr /v /b APP_KEY= .env >>.new & move /y .new .env >nul)";

    private readonly TemporaryDirectory _directory = new();
    private readonly Dictionary<PackageId, IReadOnlyList<InstallationRecord>> _installed = [];
    private readonly FakeDatabases _databases = new();
    private readonly FakeProjectOperations _projects = new();
    private readonly FakeEnvironmentOperations _environments = new();
    private readonly FakeProjectConfigurationStore _written = new();
    private readonly FakePackageConfigurationStore _values = new();
    private readonly ProjectActivity _activity = new();
    private readonly RunningWork _work = new();
    private readonly List<int> _answering = [];
    private readonly Installer _installer;
    private readonly string _folder;
    private readonly string _tools;

    public ProjectPreparationTests()
    {
        _folder = Directory.CreateDirectory(_directory.File("shop")).FullName;
        _tools = Directory.CreateDirectory(_directory.File("tools")).FullName;
        _installer = new Installer(this);

        // Each says that it ran, and leaves what the real one leaves.
        Program("composer", "if not exist vendor mkdir vendor", "echo x>vendor\\autoload.php");
        Program("php", "if \"%2\"==\"key:generate\" " + MakesTheKey);
        Program("node");
        Program("npm",
            "if \"%1\"==\"ci\" (if not exist node_modules mkdir node_modules)",
            "if \"%1\"==\"ci\" echo x>node_modules\\.package-lock.json",
            "if \"%1\"==\"run\" mkdir public\\build",
            "if \"%1\"==\"run\" echo x>public\\build\\manifest.json");
    }

    public void Dispose() => _directory.Dispose();

    private static PackageId Id(string id) => PackageId.TryCreate(id, out var parsed) ? parsed.Value : throw new InvalidOperationException(id);

    private void Program(string name, params string[] lines) =>
        File.WriteAllLines(Path.Combine(_tools, name + ".cmd"), ["@echo off", $"echo {name} %*>>\"{_directory.File("ran.txt")}\"", .. lines, "exit /b 0"]);

    private string[] Ran
    {
        get
        {
            var file = _directory.File("ran.txt");
            string[] lines = File.Exists(file) ? [.. File.ReadAllLines(file).Select(line => line.Trim())] : [];
            File.Delete(file);
            return lines;
        }
    }

    private void Write(string file, string text = "x")
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(_folder, file))!);
        File.WriteAllText(Path.Combine(_folder, file), text);
    }

    private string Read(string file) => File.ReadAllText(Path.Combine(_folder, file));

    private void Install(params string[] packages)
    {
        foreach (var package in packages)
        {
            _installed[Id(package)] = [FakeVersionManager.Record(Id(package), "1.0.0")];
        }
    }

    private void InstallServer(params string[] databases)
    {
        Install("mariadb");
        var record = _installed[Id("mariadb")][0];
        _values.With(
            new PackageConfiguration { DeclarationRevision = "1", PackageId = record.PackageId, Version = record.Version, Values = new Dictionary<string, string> { ["port"] = "3000" } },
            record.InstallRoot);
        _databases.Add(record.PackageId, record.Version, running: true, databases);
    }

    private Project Clone(string kind, params (string File, string Text)[] files)
    {
        foreach (var (file, text) in files)
        {
            Write(file, text);
        }

        var project = new Project
        {
            Id = ProjectId.New(), Name = "Shop", Location = _folder, Type = ProjectType.TryCreate(kind, out var type) ? type.Value : default,
            Origin = ProjectOrigin.Registered, RegisteredAt = DateTimeOffset.UnixEpoch,
        };
        _projects.With(project);
        return project;
    }

    private Project CloneLaravel(string? settings = null)
    {
        var project = Clone("laravel", ("artisan", "x"), ("composer.json", "{}"), (".env.example", Example));

        if (settings is not null)
        {
            Write(".env", settings);
        }

        return project;
    }

    private ProjectPreparation Preparation()
    {
        var types = new Shipped();
        var facts = new Nowhere();
        var versions = new FakeVersionManager { Installed = _installed };
        var catalog = new FakePackageIndexSource { Packages = [FakePackageIndexSource.Summary("mariadb", PackageType.DatabaseServer)] };
        var builder = new ProjectBuilder(new HttpClient(), NullLogger<ProjectBuilder>.Instance, facts: facts);
        var tools = new FakeProjectTools { Toolset = new ProjectToolset { Location = _folder, Tools = [new ProjectTool("All", "1", _tools)] } };

        return new ProjectPreparation(
            _projects, _environments,
            new ProjectEnvironmentSetup(_projects, _environments, versions, types, catalog, new FileSystemProjectInspector(NullLogger<FileSystemProjectInspector>.Instance)),
            versions, catalog, _installer, types, tools, builder, new ProjectFolder(facts, NullLogger<ProjectFolder>.Instance),
            new NoBlueprint(),
            new ProjectSettings(_projects, _environments, types, new FakeProjectSites(), versions, _values, _databases, builder),
            _written, _databases, new FakeSuppliedServiceControl(), new FakePortProbe { InUse = _answering }, _activity, _work);
    }

    private async Task<string[]> NeedsAsync(Project project) =>
        [.. (await Preparation().LookAsync(project.Id)).Needs.Select(need => $"{need.Kind} {need.Name}".Trim())];

    // ----- Laravel -----------------------------------------------------------------------

    [Fact]
    public async Task A_fresh_clone_says_what_it_lacks_and_gets_it_with_one_press()
    {
        Install("php", "nginx", "composer");
        InstallServer();
        var project = CloneLaravel();
        var preparation = Preparation();

        var before = await preparation.LookAsync(project.Id);
        Assert.Equal((true, false, true), (before.IsKnown, before.IsReady, before.CanPrepare));
        Assert.Equal(["Folder vendor", "Settings .env", "Database"], await NeedsAsync(project));

        var done = await preparation.PrepareAsync(project.Id);

        Assert.True(done.IsSuccess, string.Join(", ", done.Problems.Select(problem => $"{problem.Code} {problem.Detail}")));
        Assert.Equal("shop", done.Value!.DatabaseMade);
        Assert.Equal(
            ["composer install --no-interaction --prefer-dist --no-progress", "php artisan key:generate --no-interaction", "php artisan migrate --force --no-interaction"],
            Ran);
        Assert.Contains("APP_KEY=base64:made", Read(".env"));
        Assert.Contains("DB_DATABASE=shop", Read(".env"));
        Assert.Contains("DB_PORT=3000", Read(".env"));

        var after = await preparation.LookAsync(project.Id);
        Assert.True(after.IsReady, string.Join(", ", after.Needs.Concat(after.Unseen).Select(need => need.ToString())));
        Assert.Equal((false, false, null), (_written.Written[project.Id].IsUnfinished, _written.Written[project.Id].IsPreparing, _written.Written[project.Id].UnfilledDatabase));

        // Again changes nothing.
        var settings = Read(".env");
        Assert.True((await preparation.PrepareAsync(project.Id)).IsSuccess);
        Assert.Empty(Ran);
        Assert.Equal(settings, Read(".env"));
        Assert.Equal(["create Shop"], _databases.Operations);
    }

    [Fact]
    public async Task Settings_a_key_and_a_database_that_are_there_stay_as_they_are()
    {
        Install("php", "nginx", "composer");
        InstallServer("orders");
        var project = CloneLaravel(Mine);
        await SetUpAsync(project);
        Assert.Equal(["Folder vendor"], await NeedsAsync(project));

        Assert.Null((await Preparation().PrepareAsync(project.Id)).Value!.DatabaseMade);

        Assert.Equal(Mine, Read(".env"));
        Assert.Empty(_databases.Operations);
        Assert.StartsWith("composer", Assert.Single(Ran));
    }

    [Fact]
    public async Task A_missing_key_is_made_and_the_rest_of_the_settings_is_left_alone()
    {
        Install("php", "nginx");
        InstallServer("orders");
        Write("vendor/autoload.php");
        var project = CloneLaravel(Mine.Replace("APP_KEY=base64:mine\r\n", string.Empty).Replace("APP_KEY=base64:mine\n", string.Empty));
        await SetUpAsync(project);
        Assert.Equal(["Key APP_KEY"], await NeedsAsync(project));

        Assert.True((await Preparation().PrepareAsync(project.Id)).IsSuccess);

        Assert.Equal(["php artisan key:generate --no-interaction"], Ran);
        Assert.Contains("APP_KEY=base64:made", Read(".env"));
        Assert.Contains("MAIL_HOST=smtp.example.test", Read(".env"));
        Assert.Contains("DB_DATABASE=orders", Read(".env"));
    }

    [Fact]
    public async Task The_database_its_settings_name_is_made_under_that_name()
    {
        Install("php", "nginx");
        InstallServer();
        Write("vendor/autoload.php");
        var project = CloneLaravel(Mine);
        await SetUpAsync(project);
        Assert.Equal(["Database orders"], await NeedsAsync(project));

        Assert.Equal("orders", (await Preparation().PrepareAsync(project.Id)).Value!.DatabaseMade);

        Assert.Equal(["make orders"], _databases.Operations);
        Assert.Equal(["php artisan migrate --force --no-interaction"], Ran);
        Assert.Equal(Mine, Read(".env"));
    }

    [Theory]
    [InlineData("DB_HOST=localhost", "DB_HOST=db.example.test")]
    [InlineData("DB_PORT=3000", "DB_PORT=3306")]
    [InlineData("DB_USERNAME=admin", "DB_USERNAME=shop")]
    [InlineData("DB_PASSWORD=", "DB_PASSWORD=secret")]
    public async Task A_database_somewhere_else_is_neither_made_nor_called_ready(string own, string other)
    {
        Install("php", "nginx");
        InstallServer();
        Write("vendor/autoload.php");
        var settings = Mine.Replace(own, other);
        var project = CloneLaravel(settings);
        await SetUpAsync(project);

        var looked = await Preparation().LookAsync(project.Id);

        Assert.Empty(looked.Needs);
        Assert.False(looked.IsReady);
        Assert.Equal(ProjectNeedKind.DatabaseElsewhere, Assert.Single(looked.Unseen).Kind);

        await Preparation().PrepareAsync(project.Id);
        Assert.Empty(_databases.Operations);
        Assert.Equal(settings, Read(".env"));
    }

    [Theory]
    [InlineData("DB_HOST=127.0.0.1", null, true)]           // nobody answers there, so a server is missing
    [InlineData("DB_HOST=127.0.0.1", 3306, false)]          // the user's own does
    [InlineData("DB_HOST=db.example.test", null, false)]
    [InlineData("DB_HOST=127.0.0.1\nDB_PASSWORD=secret", null, false)]
    public async Task A_server_is_missing_only_where_the_settings_expect_it_and_nobody_answers(string settings, int? answers, bool isMissing)
    {
        Install("php", "nginx");
        Write("vendor/autoload.php");
        var project = CloneLaravel($"APP_KEY=base64:mine\nDB_CONNECTION=mysql\nDB_DATABASE=orders\nDB_USERNAME=root\n{settings}\n");
        await SetUpAsync(project);

        if (answers is { } port)
        {
            _answering.Add(port);
        }

        Assert.Equal(isMissing ? ["Package mariadb", "Database"] : [], await NeedsAsync(project));
    }

    [Fact]
    public async Task An_empty_settings_file_is_filled_from_the_example()
    {
        Install("php", "nginx");
        InstallServer();
        Write("vendor/autoload.php");
        var project = CloneLaravel(" \r\n");
        await SetUpAsync(project);
        Assert.Equal(["Settings .env", "Database"], await NeedsAsync(project));

        Assert.True((await Preparation().PrepareAsync(project.Id)).IsSuccess);

        Assert.Contains("APP_KEY=base64:made", Read(".env"));
        Assert.Contains("DB_CONNECTION=mysql", Read(".env"));
    }

    [Fact]
    public async Task A_server_that_is_off_is_not_started_to_look()
    {
        Install("php", "nginx");
        InstallServer("orders");
        _databases.Servers[0] = _databases.Servers[0] with { IsRunning = false };
        Write("vendor/autoload.php");
        var project = CloneLaravel(Mine);
        await SetUpAsync(project);

        var looked = await Preparation().LookAsync(project.Id);

        Assert.Empty(looked.Needs);
        Assert.Equal((ProjectNeedKind.DatabaseUnseen, "orders"), (Assert.Single(looked.Unseen).Kind, looked.Unseen[0].Name));
    }

    [Fact]
    public async Task A_database_that_is_a_file_gets_its_tables_when_it_is_not_there()
    {
        Install("php", "nginx");
        Write("vendor/autoload.php");
        var project = CloneLaravel("APP_KEY=base64:mine\nDB_CONNECTION=sqlite\n");
        Assert.Equal(["Database database/database.sqlite"], await NeedsAsync(project));

        Assert.True((await Preparation().PrepareAsync(project.Id)).IsSuccess);
        Assert.Equal(["php artisan migrate --force --no-interaction"], Ran);

        Write("database/database.sqlite");
        Assert.True((await Preparation().LookAsync(project.Id)).IsReady);
    }

    [Fact]
    public async Task What_is_not_installed_is_installed_first_and_given_to_the_project()
    {
        // Only what its example speaks of: this one wants a database server.
        Install("php");
        var project = CloneLaravel();
        Assert.Equal(["Package nginx", "Folder vendor", "Settings .env", "Package mariadb", "Database"], await NeedsAsync(project));

        Assert.True((await Preparation().PrepareAsync(project.Id)).IsSuccess);

        Assert.Equal(["nginx", "mariadb"], _installer.Asked);
        var environment = (await _environments.GetAsync((await _projects.AssignedEnvironmentAsync(project.Id)).Value!.Value)).Value!;
        Assert.Contains(environment.Supplies, supplied => supplied.PackageId == Id("mariadb"));
        Assert.Contains("DB_DATABASE=shop", Read(".env"));
    }

    [Fact]
    public async Task Its_front_end_is_part_of_it_when_it_says_with_which_versions()
    {
        Install("php", "nginx");
        InstallServer("orders");
        Write("vendor/autoload.php");
        var project = CloneLaravel(Mine);
        await SetUpAsync(project);
        const string Manifest = """{ "scripts": { "build": "vite build" }, "devDependencies": { "vite": "^7" } }""";

        // A new project has this list and no versions, and its pages do without.
        Write("package.json", Manifest);
        Assert.Empty(await NeedsAsync(project));

        // What is built is brought with the rest. It is not called missing: whoever develops does without it.
        Write("package-lock.json", "{}");
        Assert.Equal(["Folder node_modules"], await NeedsAsync(project));

        Assert.True((await Preparation().PrepareAsync(project.Id)).IsSuccess);
        Assert.Equal(["npm ci --no-fund --no-audit", "npm run build"], Ran);
        Assert.True((await Preparation().LookAsync(project.Id)).IsReady);
    }

    [Fact]
    public async Task What_a_command_stands_in_for_while_it_runs_is_neither_missed_nor_built()
    {
        Install("php", "nginx");
        InstallServer("orders");
        Write("vendor/autoload.php");
        Write("package.json", """{ "scripts": { "build": "vite build", "dev": "vite" }, "devDependencies": { "vite": "^7" } }""");
        Write("package-lock.json", "{}");
        Write("node_modules/.package-lock.json", "{}");
        var project = CloneLaravel(Mine);
        await SetUpAsync(project);

        // Nobody can tell whether the user runs it by hand. So it is neither missing nor certainly complete.
        var looked = await Preparation().LookAsync(project.Id);
        Assert.Empty(looked.Needs);
        Assert.Equal((ProjectNeedKind.Unbuilt, "public/build", true), (Assert.Single(looked.Unseen).Kind, looked.Unseen[0].Name, looked.Unseen[0].CanBeBrought));
        Assert.False(looked.IsReady);

        // By hand it leaves this for as long as it runs.
        Write("public/hot");
        Assert.True((await Preparation().LookAsync(project.Id)).IsReady);
        File.Delete(Path.Combine(_folder, "public", "hot"));

        // With DevServer's own command there is nothing to build at all.
        _written.Written[project.Id] = new ProjectConfiguration
        {
            ProjectId = project.Id, Values = new Dictionary<string, string>(), Processes = [new ConfiguredProcess { Id = "vite", IsOn = true }],
        };
        Assert.True((await Preparation().LookAsync(project.Id)).IsReady);
        Assert.True((await Preparation().PrepareAsync(project.Id)).IsSuccess);
        Assert.Empty(Ran);

        _written.Written.Clear();
        Assert.True((await Preparation().PrepareAsync(project.Id)).IsSuccess);
        Assert.Equal(["npm run build"], Ran);
    }

    // ----- what looking costs ----------------------------------------------------------------

    [Fact]
    public async Task A_server_is_asked_once_until_something_may_have_changed()
    {
        Install("php", "nginx");
        InstallServer("orders");
        Write("vendor/autoload.php");
        var project = CloneLaravel(Mine);
        await SetUpAsync(project);
        var preparation = Preparation();

        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => preparation.LookAsync(project.Id)));
        await preparation.LookAsync(project.Id);
        Assert.Equal(1, _databases.Listed);

        // Files are looked at every time, and cost no program.
        File.Delete(Path.Combine(_folder, "vendor", "autoload.php"));
        Assert.Equal("vendor", Assert.Single((await preparation.LookAsync(project.Id)).Needs).Name);
        Assert.Equal(1, _databases.Listed);

        // Something else that makes databases has ended.
        _work.Begin(RunningWorkKind.RestoreDatabase, "orders").Dispose();
        await preparation.LookAsync(project.Id);
        Assert.Equal(2, _databases.Listed);

        // The page was opened again.
        preparation.Forget();
        await preparation.LookAsync(project.Id);
        Assert.Equal(3, _databases.Listed);

        // The server was seen stopped, and runs again.
        var running = _databases.Servers[0];
        _databases.Servers[0] = running with { IsRunning = false };
        Assert.Equal(ProjectNeedKind.DatabaseUnseen, Assert.Single((await preparation.LookAsync(project.Id)).Unseen).Kind);
        _databases.Servers[0] = running;
        await preparation.LookAsync(project.Id);
        Assert.Equal(4, _databases.Listed);

        // One that does not say is not asked again and again either.
        _databases.Failing.Add("list");
        preparation.Forget();
        await preparation.LookAsync(project.Id);
        await preparation.LookAsync(project.Id);
        Assert.Equal(5, _databases.Listed);
    }

    // ----- stopped, failed, cut short ------------------------------------------------------

    [Fact]
    public async Task Stopped_before_its_key_is_made_it_gets_its_key_the_next_time()
    {
        Install("php", "nginx", "composer");
        InstallServer();
        var project = CloneLaravel();
        var preparation = Preparation();
        _databases.Doing = operation =>
        {
            // The settings are written after this, and the key after them.
            if (operation.StartsWith("create", StringComparison.Ordinal))
            {
                _activity.Changed += StopAtTheLastStep;
            }
        };

        Assert.True((await preparation.PrepareAsync(project.Id)).IsCancelled);

        Assert.True(File.Exists(Path.Combine(_folder, ".env")));
        Assert.DoesNotContain("base64", Read(".env"));
        Assert.Equal(["create Shop", "remove shop"], _databases.Operations);
        Assert.False(_written.Written[project.Id].IsUnfinished);
        Assert.Empty(_activity.Current);
        Assert.Empty(_work.Current);
        Assert.Equal(["Key APP_KEY", "Database shop"], await NeedsAsync(project));

        _activity.Changed -= StopAtTheLastStep;
        _databases.Doing = null;
        _ = Ran;
        Assert.Equal("shop", (await preparation.PrepareAsync(project.Id)).Value!.DatabaseMade);
        Assert.Equal(["php artisan key:generate --no-interaction", "php artisan migrate --force --no-interaction"], Ran);
        Assert.Contains("APP_KEY=base64:made", Read(".env"));
        Assert.True((await preparation.LookAsync(project.Id)).IsReady);
    }

    private void StopAtTheLastStep(object? sender, EventArgs e)
    {
        if (_activity.Current is [{ Steps: [.., { Step: ProjectJobStep.Finishing }] } job])
        {
            _activity.Stop(job.Id);
        }
    }

    [Fact]
    public async Task What_failed_is_said_with_the_programs_words_and_can_be_done_again()
    {
        Install("php", "nginx", "composer");
        InstallServer();
        var project = CloneLaravel();
        var composer = File.ReadAllText(Path.Combine(_tools, "composer.cmd"));
        File.WriteAllText(Path.Combine(_tools, "composer.cmd"), "@echo off\r\necho no network\r\nexit /b 2\r\n");

        var failed = await Preparation().PrepareAsync(project.Id);

        Assert.Equal((ProblemCodes.ProjectWorkFailed, "composer", "no network"), (failed.Problems[0].Code, failed.Problems[0].Component, failed.Problems[0].Detail));
        Assert.False(_written.Written[project.Id].IsUnfinished);
        Assert.False(File.Exists(Path.Combine(_folder, ".env")));

        File.WriteAllText(Path.Combine(_tools, "composer.cmd"), composer);
        Assert.True((await Preparation().PrepareAsync(project.Id)).IsSuccess);
        Assert.True((await Preparation().LookAsync(project.Id)).IsReady);
    }

    [Fact]
    public async Task A_database_whose_tables_could_not_be_made_does_not_pass_for_a_complete_one()
    {
        Install("php", "nginx");
        InstallServer();
        Write("vendor/autoload.php");
        var project = CloneLaravel(Mine);
        await SetUpAsync(project);
        File.WriteAllText(Path.Combine(_tools, "php.cmd"), "@exit /b 1\r\n");

        Assert.Equal(OperationStatus.Failed, (await Preparation().PrepareAsync(project.Id)).Status);

        Assert.Equal(["make orders", "remove orders"], _databases.Operations);
        Assert.Equal(["Database orders"], await NeedsAsync(project));
    }

    [Fact]
    public async Task Cut_short_by_the_end_of_DevServer_it_is_not_ready_and_goes_on_from_there()
    {
        Install("php", "nginx");
        InstallServer("orders");
        Write("vendor/autoload.php");
        var project = CloneLaravel(Mine);
        await SetUpAsync(project);

        // As it is left when the power goes while the tables are made.
        await _written.WriteAsync(new ProjectConfiguration
        {
            ProjectId = project.Id, Values = new Dictionary<string, string>(), IsUnfinished = true, IsPreparing = true, UnfilledDatabase = "orders",
        });
        Assert.Equal(["Interrupted Shop", "Database orders"], await NeedsAsync(project));

        Assert.True((await Preparation().PrepareAsync(project.Id)).IsSuccess);

        Assert.Equal(["php artisan migrate --force --no-interaction"], Ran);
        Assert.Empty(_databases.Operations);
        Assert.True((await Preparation().LookAsync(project.Id)).IsReady);
    }

    [Fact]
    public async Task While_it_goes_on_everybody_can_see_it_and_nobody_can_begin_it_twice()
    {
        Install("php", "nginx", "composer");
        InstallServer();
        var project = CloneLaravel();
        var preparation = Preparation();
        ProjectJob? seen = null;
        RunningWorkItem? work = null;
        ProjectConfiguration? marked = null;
        Task<OperationResult<BlueprintOutcome>>? second = null;
        _databases.Doing = _ =>
        {
            seen = _activity.Current.Single();
            work = _work.Current.Single();
            marked = _written.Written[project.Id];
            second = preparation.PrepareAsync(project.Id);
        };

        Assert.True((await preparation.PrepareAsync(project.Id)).IsSuccess);

        Assert.Equal((ProjectJobKind.SetUp, true, project.Id), (seen!.Kind, seen.IsMaking, seen.Project));
        Assert.Equal((RunningWorkKind.PrepareProject, "Shop", true), (work!.Kind, work.Name, work.CanStop));
        Assert.Equal((true, true), (marked!.IsUnfinished, marked.IsPreparing));
        Assert.Equal(ProblemCodes.ProjectBeingMade, (await second!).Problems[0].Code);
    }

    [Fact]
    public async Task Of_two_that_begin_at_the_same_moment_one_goes_on()
    {
        Install("php", "nginx", "composer");
        InstallServer();
        var project = CloneLaravel();
        var preparation = Preparation();
        Task<OperationResult<BlueprintOutcome>>? second = null;

        // At the first moment it can be seen that something is being done with it, and before anything was.
        _work.Changed += (_, _) =>
        {
            if (second is null)
            {
                second = Task.FromResult(OperationResult<BlueprintOutcome>.Cancelled());
                second = preparation.PrepareAsync(project.Id);
            }
        };

        var both = new[] { await preparation.PrepareAsync(project.Id), await second! };

        Assert.Single(both, result => result.IsSuccess);
        Assert.Equal(ProblemCodes.ProjectBeingMade, Assert.Single(both, result => !result.IsSuccess).Problems[0].Code);
        Assert.Single(Ran, line => line.StartsWith("composer", StringComparison.Ordinal));
    }

    [Fact]
    public async Task One_that_was_never_finished_does_not_become_a_whole_one_by_preparing_it()
    {
        Install("php", "nginx", "composer");
        var project = CloneLaravel();
        _written.Written[project.Id] = new ProjectConfiguration { ProjectId = project.Id, Values = new Dictionary<string, string>(), IsUnfinished = true };

        var refused = await Preparation().PrepareAsync(project.Id);

        Assert.Equal(ProblemCodes.ProjectUnfinished, refused.Problems[0].Code);
        Assert.True(_written.Written[project.Id].IsUnfinished);
        Assert.Empty(Ran);
    }

    [Fact]
    public async Task Of_one_that_was_removed_meanwhile_nothing_is_written_down_again()
    {
        Install("php", "nginx", "composer");
        InstallServer();
        var project = CloneLaravel();
        _databases.Doing = _ =>
        {
            _projects.TakeAway(project.Id);
            _written.Written.Remove(project.Id);
        };

        await Preparation().PrepareAsync(project.Id);

        Assert.Empty(_written.Written);
    }

    [Fact]
    public async Task The_tables_alone_are_made_and_nothing_else_is_done()
    {
        Install("php", "nginx");
        InstallServer("orders");
        var project = CloneLaravel(Mine);
        await SetUpAsync(project);
        ProjectJob? seen = null;
        _activity.Changed += (_, _) => seen ??= _activity.Current.SingleOrDefault();

        Assert.True((await Preparation().MakeTablesAsync(project.Id)).IsSuccess);

        Assert.Equal(["php artisan migrate --force --no-interaction"], Ran);
        Assert.Equal(Mine, Read(".env"));
        Assert.Empty(_databases.Operations);
        Assert.Equal((ProjectJobKind.SetUp, project.Id), (seen!.Kind, seen.Project));
        Assert.False(_written.Written[project.Id].IsUnfinished);

        Program("php", "echo the table is there", "exit /b 1");
        var failed = await Preparation().MakeTablesAsync(project.Id);
        Assert.Equal(ProblemCodes.ProjectWorkFailed, failed.Problems[0].Code);
        Assert.Contains("the table is there", failed.Problems[0].Detail);
    }

    // ----- the other kinds -----------------------------------------------------------------

    [Fact]
    public async Task WordPress_gets_its_settings_with_keys_of_its_own_and_a_database()
    {
        Install("php", "nginx");
        InstallServer();
        var project = Clone("wordpress", ("wp-load.php", "x"), ("wp-includes/version.php", "x"), ("wp-config-sample.php", """
            <?php
            define( 'DB_NAME', 'database_name_here' );
            define( 'DB_USER', 'username_here' );
            define( 'DB_PASSWORD', 'password_here' );
            define( 'DB_HOST', 'localhost' );
            define( 'AUTH_KEY', 'put your unique phrase here' );
            require_once ABSPATH . 'wp-settings.php';
            """));
        Assert.Equal(["Settings wp-config.php", "Database"], await NeedsAsync(project));

        Assert.Equal("shop", (await Preparation().PrepareAsync(project.Id)).Value!.DatabaseMade);

        var settings = Read("wp-config.php");
        Assert.Contains("define( 'DB_NAME', 'shop' );", settings);
        Assert.Contains("define( 'DB_HOST', '127.0.0.1:3000' );", settings);
        Assert.DoesNotContain("unique phrase", settings);
        Assert.True((await Preparation().LookAsync(project.Id)).IsReady);
    }

    [Fact]
    public async Task Without_anything_to_make_the_settings_from_that_is_said_and_nothing_is_tried()
    {
        Install("php", "nginx");
        InstallServer();
        var project = Clone("wordpress", ("wp-load.php", "x"), ("wp-includes/version.php", "x"));

        var need = Assert.Single((await Preparation().LookAsync(project.Id)).Needs);
        Assert.Equal((ProjectNeedKind.Settings, false, "wp-config-sample.php"), (need.Kind, need.CanBeBrought, need.Detail));

        Assert.True((await Preparation().PrepareAsync(project.Id)).IsSuccess);
        Assert.Empty(_databases.Operations);
        Assert.False(File.Exists(Path.Combine(_folder, "wp-config.php")));
    }

    [Fact]
    public async Task A_node_project_gets_what_its_lock_file_names()
    {
        Install("nginx", "node");
        var project = Clone("node", ("package.json", """{ "dependencies": { "express": "^5" } }"""), ("package-lock.json", "{}"));
        Assert.Equal(["Folder node_modules"], await NeedsAsync(project));

        Assert.True((await Preparation().PrepareAsync(project.Id)).IsSuccess);
        Assert.Equal(["npm ci --no-fund --no-audit"], Ran);
        Assert.True((await Preparation().LookAsync(project.Id)).IsReady);
    }

    [Fact]
    public async Task One_that_uses_nothing_needs_no_folder_for_it()
    {
        // npm makes none then, so waiting for one would be waiting for ever.
        Install("nginx", "node");
        var project = Clone("node", ("package.json", """{ "scripts": { "start": "node server.js" }, "dependencies": {} }"""), ("package-lock.json", "{}"));

        Assert.True((await Preparation().LookAsync(project.Id)).IsReady);
    }

    [Fact]
    public async Task Without_a_lock_file_what_is_missing_is_said_and_nothing_is_run()
    {
        Install("nginx", "node");
        var project = Clone("node", ("package.json", """{ "dependencies": { "express": "^5" } }"""));

        var need = Assert.Single((await Preparation().LookAsync(project.Id)).Needs);
        Assert.Equal((ProjectNeedKind.Folder, "node_modules", false), (need.Kind, need.Name, need.CanBeBrought));

        Assert.True((await Preparation().PrepareAsync(project.Id)).IsSuccess);
        Assert.Empty(Ran);

        // However it got there.
        Directory.CreateDirectory(Path.Combine(_folder, "node_modules"));
        Assert.True((await Preparation().LookAsync(project.Id)).IsReady);
    }

    [Fact]
    public async Task A_package_manager_that_is_not_here_is_named_with_the_command_that_brings_it()
    {
        Install("nginx", "node");
        var project = Clone("node", ("package.json", """{ "dependencies": { "express": "^5" } }"""), ("pnpm-lock.yaml", "x"));

        var needs = (await Preparation().LookAsync(project.Id)).Needs;
        Assert.Equal([ProjectNeedKind.Program, ProjectNeedKind.Folder], needs.Select(need => need.Kind));
        Assert.Equal(("pnpm", "npm install --global pnpm", false), (needs[0].Name, needs[0].Detail, needs.Any(need => need.CanBeBrought)));

        // The user brings it, and then it can be done.
        Program("pnpm", "mkdir node_modules", "echo x>node_modules\\.modules.yaml");
        Assert.True((await Preparation().LookAsync(project.Id)).CanPrepare);
        Assert.True((await Preparation().PrepareAsync(project.Id)).IsSuccess);
        Assert.Equal(["pnpm install --frozen-lockfile"], Ran);
        Assert.True((await Preparation().LookAsync(project.Id)).IsReady);
    }

    [Fact]
    public async Task Of_two_lock_files_the_one_whose_program_is_here_is_used()
    {
        Install("nginx", "node");
        var project = Clone("node", ("package.json", """{ "dependencies": { "express": "^5" } }"""), ("yarn.lock", "x"), ("package-lock.json", "{}"));

        Assert.True((await Preparation().PrepareAsync(project.Id)).IsSuccess);

        Assert.Equal(["npm ci --no-fund --no-audit"], Ran);
    }

    [Fact]
    public async Task Libraries_that_are_kept_in_another_folder_are_not_missed_for_ever()
    {
        Install("php", "nginx", "composer");
        var project = Clone("php", ("composer.json", """{ "config": { "vendor-dir": "lib" } }"""), ("index.php", "x"));
        Program("composer", "mkdir lib");
        Assert.Equal(["Folder vendor"], await NeedsAsync(project));

        Assert.True((await Preparation().PrepareAsync(project.Id)).IsSuccess);

        Assert.Equal(["composer install --no-interaction --prefer-dist --no-progress"], Ran);
        Assert.True((await Preparation().LookAsync(project.Id)).IsReady);
    }

    [Fact]
    public async Task Laravel_for_Rust_gets_its_key_and_its_tables()
    {
        Install("rust", "w64devkit", "laravel-cli", "node", "nginx");
        InstallServer();
        Program("laravel", "if \"%1\"==\"key:generate\" " + MakesTheKey);
        var project = Clone("laravel-rust", ("Cargo.toml", "[dependencies]\nlaravel-rust = \"0.5\"\n"), (".env.example", "APP_KEY=\nDB_CONNECTION=sqlite\nDATABASE_URL=sqlite://storage/app/database.sqlite?mode=rwc\n"));
        await SetUpAsync(project);
        Assert.Equal(["Settings .env", "Database"], await NeedsAsync(project));

        Assert.True((await Preparation().PrepareAsync(project.Id)).IsSuccess);

        Assert.Equal(["laravel key:generate", "laravel migrate --force"], Ran);
        Assert.Contains("DATABASE_URL=mariadb://admin@127.0.0.1:3000/shop", Read(".env"));
        Assert.True((await Preparation().LookAsync(project.Id)).IsReady);
    }

    [Fact]
    public async Task What_cannot_be_told_is_not_called_ready()
    {
        Install("nginx");
        var project = Clone("app", ("requirements.txt", "django"));

        var looked = await Preparation().LookAsync(project.Id);

        Assert.Equal((false, false), (looked.IsKnown, looked.IsReady));
        Assert.Empty(looked.Needs);
    }

    [Fact]
    public async Task A_version_that_was_removed_is_missed()
    {
        Install("php", "nginx");
        var project = Clone("php", ("index.php", "x"));
        await SetUpAsync(project);
        Assert.True((await Preparation().LookAsync(project.Id)).IsReady);

        _installed.Remove(Id("php"));
        Assert.Equal(["Package php 1.0.0"], await NeedsAsync(project));

        Assert.True((await Preparation().PrepareAsync(project.Id)).IsSuccess);
        Assert.True((await Preparation().LookAsync(project.Id)).IsReady);
    }

    /// <summary>As the page does when a folder is added.</summary>
    private async Task SetUpAsync(Project project)
    {
        List<SuppliedPackage> supplies = [.. _installed.Values.SelectMany(records => records)
            .Where(record => record.PackageId.Value is "php" or "nginx" or "mariadb")
            .Select(record => new SuppliedPackage { PackageId = record.PackageId, Version = record.Version })];
        var environment = await _environments.CreateAsync(new CreateEnvironmentRequest { Name = "All", Supplies = supplies });
        await _projects.AssignEnvironmentAsync(project.Id, environment.Value!.Id);
    }

    private sealed class Installer(ProjectPreparationTests test) : IPackageInstaller
    {
        public Task<OperationResult<IReadOnlyList<ApprovalItem>>> PreviewAsync(
            IReadOnlyList<WantedPackage> wanted, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public List<string> Asked { get; } = [];

        public Task<OperationResult<IReadOnlyList<InstallationRecord>>> InstallAsync(
            IReadOnlyList<WantedPackage> wanted, IProgress<InstallProgress>? progress = null, CancellationToken cancellationToken = default)
        {
            var missing = wanted.Where(package => !test._installed.ContainsKey(package.PackageId)).ToList();

            foreach (var package in missing)
            {
                Asked.Add(package.PackageId.Value);

                if (package.PackageId.Value == "mariadb")
                {
                    test.InstallServer();
                }
                else
                {
                    test.Install(package.PackageId.Value);
                }
            }

            return Task.FromResult(OperationResult<IReadOnlyList<InstallationRecord>>.Success([.. missing.Select(package => test._installed[package.PackageId][0])]));
        }
    }

    private sealed class Shipped : IProjectTypeSource
    {
        public Task<OperationResult<IReadOnlyList<ProjectTypeMarks>>> ReadAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(DeclaredProjectTypes.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Content", "ProjectTypes.json"))));
    }

    /// <summary>A computer with nothing on its search path, whatever the one that runs this has.</summary>
    private sealed class Nowhere : IEnvironmentFacts
    {
        public string? FolderPath(string role) => null;

        public IReadOnlyList<string> SearchPathDirectories() => [];

        public IReadOnlyList<string> UsualDirectories(string executable) => [];

        public string? CurrentUserRegistryValue(string key, string value) => null;
    }

    private sealed class NoBlueprint : IProjectBlueprintFile
    {
        public string Name => "devserver.json";

        public Task<OperationResult<ProjectBlueprint?>> ReadAsync(string folder, CancellationToken cancellationToken = default) =>
            Task.FromResult(OperationResult<ProjectBlueprint?>.Success(null));

        public Task<OperationResult<string>> WriteAsync(string folder, ProjectBlueprint blueprint, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }
}
