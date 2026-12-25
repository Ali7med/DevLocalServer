using DevServer.App.Presentation;
using DevServer.App.Resources;
using DevServer.Core.Abstractions;
using DevServer.Core.Capabilities;
using DevServer.Core.Domain;
using DevServer.Core.Modules.EnvironmentManager;
using DevServer.Core.Modules.ProjectManager;
using DevServer.Core.Modules.ServiceManager;
using DevServer.Core.Results;
using DevServer.Infrastructure.Projects;
using DevServer.Packages.Declarations;
using DevServer.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DevServer.Tests.Capabilities;

/// <summary>
/// What is said about the first page of a project, against the reasons and the kinds this application ships. The lines are
/// those the real programs write.
/// </summary>
public sealed class SiteCheckTests : IDisposable
{
    private readonly TemporaryDirectory _directory = new();
    private readonly string _folder;
    private readonly FakeProjectOperations _projects = new();
    private readonly FakeProjectSites _sites = new();
    private readonly FakeProjectServiceResolver _resolver = new();
    private readonly FakeProjectProcesses _processes = new();
    private readonly FakeServiceOperations _services = new();
    private readonly FakeDatabases _databases = new();
    private readonly FakePackageConfigurationStore _values = new();
    private readonly FakeProjectEnvironmentSetup _setup = new();
    private readonly Dictionary<PackageId, IReadOnlyList<InstallationRecord>> _installed = [];
    private readonly Visitor _visitor = new();
    private readonly Preparation _preparation = new();
    private readonly Modules _modules = new();
    private readonly FakeProjectProcesses.Logs _logs = new();
    private readonly List<int> _listening = [];
    private Project _project = null!;

    public SiteCheckTests() => _folder = Directory.CreateDirectory(_directory.File("shop")).FullName;

    public void Dispose() => _directory.Dispose();

    private static PackageId Id(string id) => PackageId.TryCreate(id, out var parsed) ? parsed.Value : throw new InvalidOperationException(id);

    private void Write(string file, string text = "x")
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(_folder, file))!);
        File.WriteAllText(Path.Combine(_folder, file), text);
    }

    private Project With(string kind)
    {
        _project = new Project
        {
            Id = ProjectId.New(), Name = "Shop", Location = _folder, Type = ProjectType.TryCreate(kind, out var type) ? type.Value : default,
            Origin = ProjectOrigin.Registered, RegisteredAt = DateTimeOffset.UnixEpoch,
        };
        _projects.With(_project);
        _sites.Addresses[_project.Id] = new Uri("http://shop.localhost/");
        Supply("nginx");
        Supply("php");
        return _project;
    }

    private void Supply(string package, bool running = true, string version = "1.0.0")
    {
        _resolver.Supplying(_project.Id, Id(package), version);
        var record = FakeVersionManager.Record(Id(package), version);
        _installed[Id(package)] = [record];
        _services.Declaring(record, running ? ServiceRunState.Running : ServiceRunState.Stopped);
        _values.With(
            new PackageConfiguration { DeclarationRevision = "1", PackageId = Id(package), Version = version, Values = new Dictionary<string, string> { ["extensions"] = "curl" } },
            record.InstallRoot);
    }

    private void SupplyDatabase(bool running, params string[] databases)
    {
        Supply("mariadb", running);
        _databases.Add(Id("mariadb"), "1.0.0", running, databases);
    }

    private async Task<SiteFinding> CheckAsync()
    {
        var catalog = new FakePackageIndexSource
        {
            Packages =
            [
                FakePackageIndexSource.Summary("nginx", PackageType.WebServer), FakePackageIndexSource.Summary("php", PackageType.Runtime) with { Name = "PHP" },
                FakePackageIndexSource.Summary("mariadb", PackageType.DatabaseServer) with { Name = "MariaDB" }, FakePackageIndexSource.Summary("mailpit", PackageType.DevelopmentTool),
            ],
        };
        var types = new Shipped();
        var builder = new ProjectBuilder(new HttpClient(), NullLogger<ProjectBuilder>.Instance);
        var check = new SiteCheck(
            _projects, _sites, _resolver, catalog, types, new NoLogs(), _processes, _logs, new FakePortProbe { InUse = _listening }, _visitor, new Problems(),
            _preparation, _setup, builder, new ProjectFolder(new Infrastructure.Discovery.WindowsEnvironmentFacts(), NullLogger<ProjectFolder>.Instance),
            new InstalledServices(catalog, new FakeVersionManager { Installed = _installed }, _values), _services, _databases, _modules)
        {
            Patience = TimeSpan.FromMilliseconds(60), Interval = TimeSpan.FromMilliseconds(10),
        };

        return (await check.CheckAsync(_project.Id))!;
    }

    private void Answers(int? status, params string[] lines) => _visitor.Answer = new PageAnswer
    {
        Address = "http://shop.localhost/", Status = status, Milliseconds = 120, Failure = status is null ? "refused" : null,
        NewIn = lines.Length == 0 ? [] : [new PageLog(@"C:\logs\php.log", lines)],
    };

    private string Here(string file) => Path.Combine(_folder, file.Replace('/', '\\'));

    // ----- what is right ------------------------------------------------------------------------

    [Fact]
    public async Task A_page_that_answers_is_said_to_with_its_time_and_was_asked_for_once_with_nothing_but_the_address()
    {
        With("php");
        Answers(200, "[24-Dec-2026 10:00:00 UTC] PHP Warning:  Undefined variable $a in C:\\x\\y.php on line 3");

        var finding = await CheckAsync();

        Assert.Equal((SiteState.Answers, false, null, null), (finding.State, finding.IsProblem, finding.Cause, finding.Remedy));
        Assert.Equal(Strings.Format(nameof(Strings.SiteCheck_Answers), "120 ms"), SiteText.Describe(finding));
        Assert.Equal(new Uri("http://shop.localhost/"), Assert.Single(_visitor.Asked).Address);
        Assert.False(_visitor.Asked[0].TakesDumps);
        Assert.Equal(["nginx", "php"], _visitor.Asked[0].Servers.Select(server => server.Installation.PackageId.Value));
    }

    [Theory]
    [InlineData(404)]
    [InlineData(401)]
    [InlineData(403)]
    [InlineData(405)]
    public async Task An_answer_without_a_page_can_be_right(int status)
    {
        With("laravel");
        Write("public/index.php");

        // Something else that went wrong at the same moment is no reason for it.
        SupplyDatabase(running: false);
        Answers(status, "[2026-12-24 10:00:00] local.ERROR: SQLSTATE[HY000] [2002] No connection could be made");

        var finding = await CheckAsync();

        Assert.Equal((SiteState.Declines, false, null), (finding.State, finding.IsProblem, finding.Cause));
        Assert.Contains("120 ms", SiteText.Describe(finding));
    }

    [Fact]
    public async Task A_page_that_leads_elsewhere_and_a_slow_one_are_no_errors()
    {
        With("laravel");
        _visitor.Answer = new PageAnswer { Address = "x", Status = 302, RedirectsTo = "http://shop.localhost/login", Milliseconds = 12_340 };

        var finding = await CheckAsync();

        Assert.False(finding.IsProblem);
        Assert.Equal(Strings.Format(nameof(Strings.SiteCheck_Leads), "12.3 s", "\u200Ehttp://shop.localhost/login\u200E"), SiteText.Describe(finding));
    }

    [Fact]
    public async Task An_article_about_an_error_is_none()
    {
        With("wordpress");
        _visitor.Answer = new PageAnswer { Address = "x", Status = 200, Milliseconds = 5, Body = "<h1>Fatal error: Uncaught Error</h1><p>How to fix \"Unknown database 'shop'\" on line 3</p>" };

        Assert.False((await CheckAsync()).IsProblem);
    }

    // ----- what is wrong and not known ------------------------------------------------------------

    [Fact]
    public async Task Without_a_known_reason_the_last_error_is_said_with_the_projects_own_file()
    {
        With("laravel");
        var json = _folder.Replace(@"\", @"\\");
        Answers(500,
            $$"""[2026-12-24 10:00:00] local.ERROR: No price for the order {"exception":"[object] (RuntimeException(code: 0): No price for the order at {{json}}\\vendor\\acme\\Money.php:70)""",
            "[stacktrace]",
            $"#0 {json}\\\\vendor\\\\laravel\\\\framework\\\\Router.php(805): handle()",
            $"#1 {json}\\\\app\\\\Http\\\\OrderController.php(31): price()",
            $"#2 {json}\\\\public\\\\index.php(20): run()",
            "#3 {main}",
            "\"} ");

        var finding = await CheckAsync();

        Assert.Equal((SiteState.Fails, true, null, "No price for the order"), (finding.State, finding.IsProblem, finding.Cause, finding.Message));
        Assert.Equal(("app/Http/OrderController.php", 31, @"C:\logs\php.log"), (finding.File, finding.Line!.Value, finding.Log));
        Assert.Contains("500", SiteText.Describe(finding));
        Assert.Contains("OrderController.php", SiteText.Describe(finding));
        Assert.Null(finding.Remedy);
    }

    [Fact]
    public async Task An_error_that_is_only_printed_into_the_page_is_seen_too()
    {
        // As PHP does with display_errors on, which answers 200.
        With("php");
        _visitor.Answer = new PageAnswer
        {
            Address = "x", Status = 200, Milliseconds = 5,
            Body = $"<h1>Shop</h1><br />\n<b>Fatal error</b>:  Uncaught Error: Call to undefined function price() in {_folder}\\index.php:3\nStack trace:\n#0 {{main}}\n  thrown in <b>{_folder}\\index.php</b> on line <b>3</b><br />",
        };

        var finding = await CheckAsync();

        Assert.Equal((SiteState.Fails, "Error: Call to undefined function price()", "index.php", 3), (finding.State, finding.Message, finding.File, finding.Line!.Value));
        Assert.StartsWith(Strings.SiteCheck_ErrorInPage[..10], SiteText.Describe(finding));
    }

    [Fact]
    public async Task What_another_project_wrote_to_the_same_log_is_not_about_this_one()
    {
        var other = Directory.CreateDirectory(_directory.File("shop-2")).FullName;
        With("php");
        var beside = ProjectsNamed("Other", other);
        _sites.Addresses[beside.Id] = new Uri("http://other.localhost/");
        Answers(500,
            $"[24-Dec-2026 10:00:00 UTC] PHP Fatal error:  Uncaught Error: Unknown database 'theirs' in {other}\\index.php:9",
            "2026/12/24 10:00:00 [error] 7#7: *1 broken there, client: 127.0.0.1, server: other.localhost, request: \"GET / HTTP/1.1\", host: \"other.localhost\"");

        var finding = await CheckAsync();
        Assert.Equal((null, null), (finding.Cause, finding.Message));
        Assert.Equal(Strings.Format(nameof(Strings.SiteCheck_ErrorUnsaid), 500), SiteText.Describe(finding));

        Answers(500, $"[24-Dec-2026 10:00:00 UTC] PHP Fatal error:  Uncaught Error: ours in {_folder}\\index.php:9");
        Assert.Equal("Error: ours", (await CheckAsync()).Message);
    }

    private Project ProjectsNamed(string name, string location)
    {
        var project = _project with { Id = ProjectId.New(), Name = name, Location = location };
        _projects.With(project);
        return project;
    }

    [Fact]
    public async Task Nobody_there_and_nobody_in_time_are_two_things()
    {
        With("php");
        Write("index.php");
        Answers(null);
        Assert.Equal(Strings.SiteCheck_Silent, SiteText.Describe(await CheckAsync()));

        _visitor.Answer = _visitor.Answer with { TookTooLong = true };
        Assert.Equal(Strings.SiteCheck_TooLong, SiteText.Describe(await CheckAsync()));
    }

    // ----- the known reasons -------------------------------------------------------------------------

    public static TheoryData<string, string, string?, string> ByLine() => new()
    {
        { "libraries", "PHP Fatal error:  Uncaught Error: Failed opening required 'D:\\work\\shop/vendor/autoload.php' (include_path='.') in D:\\work\\shop\\public\\index.php:5", "vendor/autoload.php", "Prepare" },
        { "libraries", "Error: Cannot find module 'express'", "express", "Prepare" },
        { "key", "[2026-12-24 10:00:00] local.ERROR: No application encryption key has been specified. {\"exception\":\"[object]", null, "Prepare" },
        { "front-end", "[2026-12-24 10:00:00] local.ERROR: Vite manifest not found at: D:\\\\work\\\\shop\\\\public\\\\build/manifest.json (View: x)", null, "Prepare" },
        { "database-missing", "local.ERROR: SQLSTATE[HY000] [1049] Unknown database 'orders' (Connection: mysql, SQL: select 1)", "orders", "Prepare" },
        { "database-missing", "local.ERROR: SQLSTATE[08006] [7] connection to server at \"127.0.0.1\", port 5432 failed: FATAL:  database \"orders\" does not exist", "orders", "Prepare" },
        { "tables", "local.ERROR: SQLSTATE[42S02]: Base table or view not found: 1146 Table 'shop.sessions' doesn't exist (Connection: mysql", "sessions", "MakeTables" },
        { "tables", "local.ERROR: SQLSTATE[HY000]: General error: 1 no such table: sessions (Connection: sqlite", "sessions", "MakeTables" },
        { "tables", "local.ERROR: SQLSTATE[42P01]: Undefined table: 7 ERROR:  relation \"sessions\" does not exist", "sessions", "MakeTables" },
        { "write", "PHP Fatal error:  Uncaught UnexpectedValueException: The stream or file \"D:\\work\\shop\\storage/logs/laravel.log\" could not be opened in append mode: Failed to open stream: Permission denied", "D:\\work\\shop\\storage/logs/laravel.log", "OpenFolder" },
    };

    [Theory]
    [MemberData(nameof(ByLine))]
    public async Task A_line_that_is_known_says_the_reason(string cause, string line, string? name, string remedy)
    {
        With("laravel");
        SupplyDatabase(running: true, "shop");
        _preparation.Said = new ProjectReadiness { IsKnown = true, Needs = [new ProjectNeed(ProjectNeedKind.Folder, "vendor")] };
        Answers(500, "[24-Dec-2026 10:00:00 UTC] PHP Warning:  something before", line);

        var finding = await CheckAsync();

        Assert.Equal((cause, name, remedy), (finding.Cause, finding.Name, finding.Remedy?.GetType().Name));
        Assert.True(finding.IsProblem);
        Said(finding);
    }

    [Fact]
    public async Task What_the_log_says_goes_before_what_the_page_shows_with_it()
    {
        With("laravel");
        Answers(500, "local.ERROR: SQLSTATE[HY000]: General error: 1 no such table: sessions");
        _visitor.Answer = _visitor.Answer with { Body = "<pre>// throws: No application encryption key has been specified</pre>" };

        Assert.Equal("tables", (await CheckAsync()).Cause);
    }

    [Fact]
    public async Task What_cannot_be_prepared_or_made_has_a_sentence_and_no_button()
    {
        With("php");
        Answers(500, "PHP Fatal error:  Uncaught PDOException: SQLSTATE[HY000] [1049] Unknown database 'orders'");
        Assert.Equal(("database-missing", null), ((await CheckAsync()).Cause, (await CheckAsync()).Remedy));

        Answers(500, "PHP Fatal error:  Uncaught PDOException: Table 'shop.orders' doesn't exist");
        Assert.Equal(("tables", null), ((await CheckAsync()).Cause, (await CheckAsync()).Remedy));
        Assert.True(_preparation.Forgotten > 0);
    }

    [Fact]
    public async Task What_was_not_built_is_built_by_preparing_it()
    {
        With("laravel");
        _preparation.Said = new ProjectReadiness { IsKnown = true, Unseen = [new ProjectNeed(ProjectNeedKind.Unbuilt, "public/build")] };
        Answers(500, "local.ERROR: Vite manifest not found at: x");

        Assert.IsType<SiteRemedy.Prepare>((await CheckAsync()).Remedy);
    }

    private const string Settings = "DB_CONNECTION=mysql\nDB_HOST=127.0.0.1\nDB_PORT=3000\nDB_DATABASE=shop\nDB_USERNAME=admin\nDB_PASSWORD=\n";

    [Fact]
    public async Task A_database_server_that_is_stopped_can_be_started()
    {
        const string Refused = "local.ERROR: SQLSTATE[HY000] [2002] No connection could be made because the target machine actively refused it (Connection: mysql";
        With("laravel");
        Write(".env", Settings);
        SupplyDatabase(running: false);
        Answers(500, Refused);

        var finding = await CheckAsync();
        Assert.Equal(("database-stopped", "MariaDB 1.0.0"), (finding.Cause, finding.Name));
        Assert.Equal("mariadb", Assert.IsType<ProblemFix.StartOther>(Assert.IsType<SiteRemedy.Fix>(finding.Remedy).What).Other.Installation.PackageId.Value);
        Said(finding);

        // It runs, so the settings lead somewhere else.
        _databases.Servers.Clear();
        SupplyDatabase(running: true);
        Write(".env", Settings.Replace("3000", "3999"));
        finding = await CheckAsync();
        Assert.Equal(("database-place", ".env: DB_HOST, DB_PORT", Here(".env")), (finding.Cause, finding.In, Assert.IsType<SiteRemedy.OpenSettings>(finding.Remedy).Path));
        Said(finding);
    }

    [Fact]
    public async Task WordPress_says_the_same_in_the_page_only()
    {
        With("wordpress");
        SupplyDatabase(running: false);
        _visitor.Answer = new PageAnswer { Address = "x", Status = 500, Body = "<title>Database Error</title><h1>Error establishing a database connection</h1>" };
        Assert.Equal("database-stopped", (await CheckAsync()).Cause);

        // Its settings file is made from the example by preparing it.
        _preparation.Said = new ProjectReadiness { IsKnown = true, Needs = [new ProjectNeed(ProjectNeedKind.Settings, "wp-config.php")] };
        _visitor.Answer = new PageAnswer { Address = "x", Status = 302, RedirectsTo = "http://shop.localhost/wp-admin/setup-config.php" };
        var finding = await CheckAsync();
        Assert.Equal(("settings", true), (finding.Cause, finding.IsProblem));
        Assert.IsType<SiteRemedy.Prepare>(finding.Remedy);
        Said(finding);

        // A new one that asks for its title is as it should be.
        _visitor.Answer = _visitor.Answer with { RedirectsTo = "http://shop.localhost/wp-admin/install.php" };
        Assert.False((await CheckAsync()).IsProblem);
    }

    [Theory]
    [InlineData("local.ERROR: SQLSTATE[HY000] [1045] Access denied for user 'root'@'localhost' (using password: YES)", "root")]
    [InlineData("local.ERROR: FATAL:  password authentication failed for user \"root\"", "root")]
    [InlineData("local.ERROR: fe_sendauth: no password supplied", null)]
    public async Task A_wrong_password_is_said_with_the_settings_that_hold_it(string line, string? user)
    {
        With("laravel");
        Write(".env", Settings);
        SupplyDatabase(running: true);
        Answers(500, line);

        var finding = await CheckAsync();

        Assert.Equal(("database-login", user, ".env: DB_USERNAME, DB_PASSWORD"), (finding.Cause, finding.Name, finding.In));
        Assert.Equal(Here(".env"), Assert.IsType<SiteRemedy.OpenSettings>(finding.Remedy).Path);
        Said(finding);
    }

    [Fact]
    public async Task A_kind_without_a_settings_file_gets_a_sentence_without_one()
    {
        With("php");
        SupplyDatabase(running: true);
        Answers(500, "PHP Fatal error:  Uncaught mysqli_sql_exception: Access denied for user 'root'@'localhost'");

        var finding = await CheckAsync();

        Assert.Equal(("database-login", null, null), (finding.Cause, finding.In, finding.Remedy));
        Assert.Equal(Strings.SiteCheck_Cause_DatabaseLogin_Plain, SiteText.Describe(finding));
    }

    [Theory]
    [InlineData("local.ERROR: could not find driver (Connection: mysql, SQL: select 1)", "pdo_mysql")]
    [InlineData("PHP Fatal error:  Uncaught Error: Call to undefined function mb_strlen() in C:\\x.php:1", "mbstring")]
    [InlineData("PHP Fatal error:  Uncaught Error: Class \"NumberFormatter\" not found in C:\\x.php:1", "intl")]
    [InlineData("PHP Fatal error:  Composer detected issues in your platform: Your Composer dependencies require the following PHP extensions to be installed: gd in C:\\x.php", "gd")]
    public async Task An_extension_that_is_off_can_be_switched_on(string line, string module)
    {
        With("laravel");
        _modules.Known.Add(new PackageModule { Name = module, IsPresent = true });
        Answers(500, line);

        var finding = await CheckAsync();

        Assert.Equal(("extension", module, "PHP 1.0.0"), (finding.Cause, finding.Name, finding.In));
        var fix = Assert.IsType<ProblemFix.TurnOnModule>(Assert.IsType<SiteRemedy.Fix>(finding.Remedy).What);
        Assert.Equal((module, false, "php"), (fix.Module, fix.IsFetched, fix.Service.Installation.PackageId.Value));
        Said(finding);

        // One that comes from elsewhere is downloaded, and one that nobody has is only named.
        _modules.Known[0] = new PackageModule { Name = module, IsPresent = false, Addition = new DeclaredAddition(module, module, "1.2") };
        Assert.True(Assert.IsType<ProblemFix.TurnOnModule>(Assert.IsType<SiteRemedy.Fix>((await CheckAsync()).Remedy).What).IsFetched);
        _modules.Known.Clear();
        finding = await CheckAsync();
        Assert.Equal(("extension", null), (finding.Cause, finding.Remedy));
    }

    [Fact]
    public async Task An_extension_that_is_on_is_not_the_reason()
    {
        With("php");
        _modules.Known.Add(new PackageModule { Name = "curl", IsPresent = true });
        Answers(500, "PHP Fatal error:  Uncaught Error: Call to undefined function curl_nothing() in C:\\x.php:1");

        var finding = await CheckAsync();

        Assert.Equal((null, "Error: Call to undefined function curl_nothing()"), (finding.Cause, finding.Message));
    }

    [Fact]
    public async Task Too_old_a_version_leads_to_the_nearest_that_will_do()
    {
        With("laravel");
        _setup.Runtime = new ProjectRuntime { PackageId = Id("php"), Name = "PHP", Version = "8.2.1", Installed = ["8.5.9", "8.4.2", "8.2.1"] };
        Answers(500, "PHP Fatal error:  Composer detected issues in your platform: Your Composer dependencies require a PHP version \">= 8.4.0\". You are running 8.2.1. in C:\\x.php on line 22");

        var finding = await CheckAsync();
        Assert.Equal(("version", "PHP 8.4.0", "PHP 8.2.1"), (finding.Cause, finding.Name, finding.In));
        Assert.Equal("8.4.2", Assert.IsType<SiteRemedy.UseVersion>(finding.Remedy).Version);
        Said(finding);

        _setup.Runtime = _setup.Runtime with { Installed = ["8.2.1"] };
        Assert.IsType<SiteRemedy.FindVersion>((await CheckAsync()).Remedy);
    }

    [Theory]
    [InlineData(403, "2026/12/24 10:00:00 [error] 7#7: *1 directory index of \"D:/work/shop/\" is forbidden, client: 127.0.0.1")]
    [InlineData(404, null)]
    public async Task A_folder_without_a_first_page_says_so(int status, string? line)
    {
        With("php");
        Write("notes.txt");
        Answers(status, line is null ? [] : [line]);

        var finding = await CheckAsync();
        Assert.Equal(("no-first-page", _folder), (finding.Cause, Assert.IsType<SiteRemedy.OpenFolder>(finding.Remedy).Path));
        Said(finding);

        Write("public/index.php");
        Assert.Null((await CheckAsync()).Cause);

        // In the folder the user chose, that is not one.
        await _projects.ConfigureAsync(new ConfigureProjectRequest { ProjectId = _project.Id, Values = new Dictionary<string, string> { [ProjectSites.PublicFolderKey] = "web" } });
        Assert.Equal("no-first-page", (await CheckAsync()).Cause);
        Write("web/index.html");
        Assert.Null((await CheckAsync()).Cause);
    }

    [Fact]
    public async Task What_the_web_server_may_not_read_is_named()
    {
        With("php");
        Write("index.php");
        Answers(403, "2026/12/24 10:00:00 [crit] 7#7: *1 open() \"D:/work/shop/index.html\" failed (13: Permission denied), client: 127.0.0.1");

        var finding = await CheckAsync();

        Assert.Equal(("no-access", "D:/work/shop/index.html"), (finding.Cause, finding.Name));
        Said(finding);
    }

    [Fact]
    public async Task A_server_it_runs_on_that_is_stopped_can_be_started_and_one_that_only_helps_is_no_reason()
    {
        const string Upstream = "2026/12/24 10:00:00 [error] 7#7: *1 connect() failed (10061: refused) while connecting to upstream, client: 127.0.0.1, server: shop.localhost";
        With("php");
        Write("index.php");
        Supply("mailpit", running: false);
        Answers(502, Upstream);
        Assert.Null((await CheckAsync()).Cause);

        Supply("php", running: false);
        var finding = await CheckAsync();
        Assert.Equal(("runtime-stopped", "PHP 1.0.0"), (finding.Cause, finding.Name));
        Assert.IsType<ProblemFix.StartOther>(Assert.IsType<SiteRemedy.Fix>(finding.Remedy).What);
        Said(finding);

        // The page itself says that it is closed for now.
        Answers(503);
        Assert.Null((await CheckAsync()).Cause);

        Supply("nginx", running: false);
        Answers(null);
        finding = await CheckAsync();
        Assert.Equal("server-stopped", finding.Cause);
        Said(finding);
    }

    [Fact]
    public async Task A_page_that_ends_itself_to_show_a_value_says_where()
    {
        With("laravel");
        _visitor.Answer = new PageAnswer { Address = "x", Status = 500, EndedAt = new PageDump(Here("routes/web.php"), 12, string.Empty, string.Empty) };

        var finding = await CheckAsync();
        Assert.Equal(("stops-to-show", "routes/web.php", 12), (finding.Cause, finding.File, finding.Line!.Value));
        Said(finding);

        // While nobody catches them they are in the page.
        _visitor.Answer = new PageAnswer { Address = "x", Status = 500, Body = "<pre class=sf-dump id=sf-dump-1>12</pre>" };
        finding = await CheckAsync();
        Assert.Equal("stops-to-show-itself", finding.Cause);
        Said(finding);
    }

    // ----- a program of its own --------------------------------------------------------------------------

    private void OwnProgram(bool running, int port = 3001)
    {
        With("node");
        _processes.Port = port;
        _processes.Processes.Add(new ProjectProcess { Id = ProjectProcess.App, Command = "npm run dev", IsOn = true, IsRunning = running });
    }

    [Fact]
    public async Task While_its_program_is_being_built_the_page_is_not_asked_for()
    {
        OwnProgram(running: true);

        var finding = await CheckAsync();

        Assert.Equal((SiteState.NotYet, false), (finding.State, finding.IsProblem));
        Assert.Empty(_visitor.Asked);
        Said(finding);

        _listening.Add(3001);
        Answers(404);
        Assert.False((await CheckAsync()).IsProblem);
        Assert.Single(_visitor.Asked);
    }

    [Fact]
    public async Task A_program_that_has_ended_says_why()
    {
        OwnProgram(running: false);
        _logs.Lines = ["> shop@1.0.0 dev", "SyntaxError: Unexpected token '}'", "    at wrapSafe (node:internal)"];
        Answers(502);

        var finding = await CheckAsync();

        Assert.Equal(("program-stopped", "SyntaxError: Unexpected token '}'"), (finding.Cause, finding.Message));
        Assert.Contains("app", finding.Log);
        Said(finding);

        _logs.Lines = ["Error: Cannot find module 'express'"];
        Assert.Equal("libraries", (await CheckAsync()).Cause);
    }

    [Fact]
    public async Task A_program_that_runs_and_is_silent_says_that()
    {
        OwnProgram(running: true);
        _listening.Add(3001);
        Answers(504, "2026/12/24 10:00:00 [error] 7#7: *1 upstream timed out (10060: x) while reading response header from upstream, client: 127.0.0.1");

        var finding = await CheckAsync();

        Assert.Equal("program-silent", finding.Cause);
        Said(finding);
    }

    [Fact]
    public async Task A_project_without_an_address_is_not_asked()
    {
        With("php");
        _sites.Addresses.Clear();

        Assert.Null(await CheckAsync());
        Assert.Empty(_visitor.Asked);
    }

    /// <summary>In whole words: with nothing left out, and no key in place of a text.</summary>
    private static void Said(SiteFinding finding)
    {
        var text = SiteText.Describe(finding);

        Assert.DoesNotContain("SiteCheck_", text);
        Assert.DoesNotContain("\u200E\u200E", text, StringComparison.Ordinal);
        Assert.DoesNotContain("{", text.Replace("{main}", string.Empty));

        if (finding.Remedy is not null)
        {
            Assert.False(string.IsNullOrEmpty(SiteText.ButtonOf(finding.Remedy)));
        }
    }

    private sealed class Visitor : IPageVisitor
    {
        public PageAnswer Answer { get; set; } = new() { Address = "x", Status = 200 };

        public List<PageRequest> Asked { get; } = [];

        public Task<PageAnswer> VisitAsync(PageRequest request, CancellationToken cancellationToken = default)
        {
            Asked.Add(request);
            return Task.FromResult(Answer);
        }
    }

    private sealed class Preparation : IProjectPreparation
    {
        public Task<IReadOnlyList<WantedPackage>> PackagesAsync(ProjectId projectId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<WantedPackage>>([]);

        public ProjectReadiness Said { get; set; } = new() { IsKnown = true };

        public int Forgotten { get; private set; }

        public void Forget() => Forgotten++;

        public Task<ProjectReadiness> LookAsync(ProjectId projectId, CancellationToken cancellationToken = default) => Task.FromResult(Said);

        public Task<OperationResult<BlueprintOutcome>> PrepareAsync(
            ProjectId projectId, IProgress<BlueprintProgress>? progress = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<OperationResult> MakeTablesAsync(
            ProjectId projectId, IProgress<BlueprintProgress>? progress = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class Modules : IPackageModules
    {
        public List<PackageModule> Known { get; } = [];

        public Task<PackageModules?> ReadAsync(InstallationRecord record, CancellationToken cancellationToken = default) =>
            Task.FromResult<PackageModules?>(new PackageModules("extensions", [.. Known]));
    }

    private sealed class NoLogs : IProjectLogs
    {
        public Task<IReadOnlyList<ProjectLog>> OfAsync(Project project, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<ProjectLog>>([]);

        public Task<OperationResult> TurnOnAsync(Project project, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class Problems : IPageProblemSource
    {
        public Task<OperationResult<PageProblems>> ReadAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(DeclaredPageProblems.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Content", "PageProblems.json"))));
    }

    private sealed class Shipped : IProjectTypeSource
    {
        public Task<OperationResult<IReadOnlyList<ProjectTypeMarks>>> ReadAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(DeclaredProjectTypes.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Content", "ProjectTypes.json"))));
    }
}
