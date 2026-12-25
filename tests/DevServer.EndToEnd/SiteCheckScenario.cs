using System.Diagnostics;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.ProjectManager;
using DevServer.Core.Modules.ServiceManager;
using DevServer.Core.Results;
using Microsoft.Extensions.DependencyInjection;

namespace DevServer.EndToEnd;

/// <summary>
/// First pages that fail in the ways people meet every day, as the real servers report them. The unit tests hold lines
/// that were written down once; this is what notices when a new version words them otherwise.
/// </summary>
internal sealed class SiteCheckScenario(RunPaths paths, ProcessGroup processes, Report report) : Scenario(paths, processes, report)
{
    /// <summary>Reads its settings as Laravel does, and lets every error end the page.</summary>
    private const string Shop =
        """
        <?php
        $env = parse_ini_file(__DIR__ . '/../.env', false, INI_SCANNER_RAW);
        $database = new PDO("mysql:host={$env['DB_HOST']};port={$env['DB_PORT']};dbname={$env['DB_DATABASE']}", $env['DB_USERNAME'], $env['DB_PASSWORD']);
        echo 'orders ', $database->query('SELECT COUNT(*) FROM orders')->fetchColumn();
        """;

    private const string Artisan =
        """
        <?php
        $env = parse_ini_file(__DIR__ . '/.env', false, INI_SCANNER_RAW);
        $database = new PDO("mysql:host={$env['DB_HOST']};port={$env['DB_PORT']};dbname={$env['DB_DATABASE']}", $env['DB_USERNAME'], $env['DB_PASSWORD']);
        if ($argv[1] === 'migrate') { $database->exec('CREATE TABLE orders (id INT PRIMARY KEY)'); }
        """;

    private IProjectOperations Projects => _services.GetRequiredService<IProjectOperations>();

    private ISiteCheck Check => _services.GetRequiredService<ISiteCheck>();

    private IProblemFixes Fixes => _services.GetRequiredService<IProblemFixes>();

    public override async Task ExecuteAsync(CancellationToken cancellationToken)
    {
        await LoadAsync(cancellationToken);
        var ports = FreePorts(3).Select(port => port.ToString()).ToArray();
        var folder = Path.Combine(_paths.DataDirectory, "default");
        Directory.CreateDirectory(folder);

        await InstallAsync("mariadb", cancellationToken, changed: new Dictionary<string, string> { ["port"] = ports[2] });
        await InstallAsync("php", cancellationToken, changed: new Dictionary<string, string> { ["port"] = ports[0] });
        await InstallAsync("nginx", cancellationToken, changed: new Dictionary<string, string>
        {
            ["port"] = ports[1], ["documentRoot"] = folder, ["runtimeAddress"] = $"127.0.0.1:{ports[0]}",
        });

        await CheckPhpAsync(cancellationToken);
        await CheckDatabaseAsync(ports[2], cancellationToken);
    }

    public override async Task CleanUpAsync()
    {
        foreach (var project in await Projects.ListAsync())
        {
            await Projects.StopAsync(project.Id);
        }

        await base.CleanUpAsync();
    }

    private async Task CheckPhpAsync(CancellationToken cancellationToken)
    {
        var site = await AddAsync("Site", "php", cancellationToken, ("index.php", "<?php file_put_contents(__DIR__ . '/asked.txt', $_SERVER['REQUEST_METHOD'] . ' ' . $_SERVER['REQUEST_URI'] . PHP_EOL, FILE_APPEND); echo 'hello';"));
        var other = await AddAsync("Other", "php", cancellationToken, ("index.php", "<?php missing_in_other();"));
        await StartAsync(site, cancellationToken);
        await StartAsync(other, cancellationToken);

        var clock = Stopwatch.StartNew();
        var said = await Check.CheckAsync(site.Id, cancellationToken);
        var asked = await File.ReadAllLinesAsync(Path.Combine(site.Location, "asked.txt"), cancellationToken);
        _report.Check("a page that works answers, and was asked for once with GET", said is { State: SiteState.Answers, Status: 200 } && asked is ["GET /"], $"{Seconds(clock)} {Say(said)} {string.Join(", ", asked)}");

        await PageAsync(site, "<?php\n\nunknown_to_everybody();\n", cancellationToken);
        said = await Check.CheckAsync(site.Id, cancellationToken);
        _report.Check("an error that PHP prints into the page is said with its file and line",
            said is { State: SiteState.Fails, Cause: null, File: "index.php", Line: 3 } && said.Message!.Contains("unknown_to_everybody", StringComparison.Ordinal), Say(said));

        await PageAsync(site, "<?php\nini_set('display_errors', '0');\nunknown_to_everybody();\n", cancellationToken);
        said = await Check.CheckAsync(site.Id, cancellationToken);
        _report.Check("one that is only in the log is found there",
            said is { State: SiteState.Fails, Status: 500, File: "index.php", Line: 3 } && said.Message!.Contains("unknown_to_everybody", StringComparison.Ordinal), Say(said));

        // The other project writes into the same log at the same moment.
        await PageAsync(site, "<?php http_response_code(500); usleep(700000);", cancellationToken);
        var address = (await _services.GetRequiredService<IProjectSites>().AddressesAsync(cancellationToken))[other.Id];
        var checking = Check.CheckAsync(site.Id, cancellationToken);
        await Task.Delay(200, cancellationToken);
        await GetAsync(address, cancellationToken);
        said = await checking;
        _report.Check("what another project writes meanwhile is not said of this one", said is { State: SiteState.Fails, Message: null }, Say(said));

        await PageAsync(site, "<?php echo class_exists('SoapClient') ? 'soap' : new SoapClient(null, []);", cancellationToken);
        said = await Check.CheckAsync(site.Id, cancellationToken);

        if (_report.Check("an extension that is off is named and can be switched on", said is { Cause: "extension", Name: "soap", Remedy: SiteRemedy.Fix { What: ProblemFix.TurnOnModule } }, Say(said)))
        {
            var mended = await Fixes.ApplyAsync(((SiteRemedy.Fix)said!.Remedy!).What, null, cancellationToken);
            said = await Check.CheckAsync(site.Id, cancellationToken);
            _report.Check("switched on, the page works", mended.IsSuccess && said is { State: SiteState.Answers, IsProblem: false }, $"{Say(said)} {Describe(mended.Problems)}");
        }

        File.Move(Path.Combine(site.Location, "index.php"), Path.Combine(site.Location, "start.php"));
        said = await Check.CheckAsync(site.Id, cancellationToken);
        _report.Check("a folder without a first page says so", said is { Cause: "no-first-page", Remedy: SiteRemedy.OpenFolder }, Say(said));
        File.Move(Path.Combine(site.Location, "start.php"), Path.Combine(site.Location, "index.php"));

        var php = _installed.Single(subject => subject.Installation.PackageId.Value == "php");
        await _control.StopAsync(php, cancellationToken);
        said = await Check.CheckAsync(site.Id, cancellationToken);

        if (_report.Check("a PHP that is stopped is named and can be started", said is { Cause: "runtime-stopped", Remedy: SiteRemedy.Fix { What: ProblemFix.StartOther } }, Say(said)))
        {
            var mended = await Fixes.ApplyAsync(((SiteRemedy.Fix)said!.Remedy!).What, null, cancellationToken);
            said = await Check.CheckAsync(site.Id, cancellationToken);
            _report.Check("started, the page works", mended.IsSuccess && said is { State: SiteState.Answers }, $"{Say(said)} {Describe(mended.Problems)}");
        }

        await Projects.StopAsync(other.Id, cancellationToken);
    }

    private async Task CheckDatabaseAsync(string port, CancellationToken cancellationToken)
    {
        string Settings(string user = "root", string password = "", string database = "shop", string? at = null) =>
            $"APP_KEY=base64:x\nDB_CONNECTION=mysql\nDB_HOST=127.0.0.1\nDB_PORT={at ?? port}\nDB_DATABASE={database}\nDB_USERNAME={user}\nDB_PASSWORD={password}\n";

        var shop = await AddAsync("Shop", "laravel", cancellationToken,
            ("artisan", Artisan), ("composer.json", """{ "require": { "laravel/framework": "^13.0" } }"""), ("vendor/autoload.php", "<?php"), ("public/index.php", Shop), (".env", Settings()));
        await StartAsync(shop, cancellationToken);
        var settings = Path.Combine(shop.Location, ".env");

        var said = await Check.CheckAsync(shop.Id, cancellationToken);
        _report.Check("a database that is not there is named, and preparing brings it", said is { Cause: "database-missing", Name: "shop", Remedy: SiteRemedy.Prepare }, Say(said));

        var databases = _services.GetRequiredService<IDatabases>();
        var server = (await databases.ServersAsync(cancellationToken)).Single();
        Require(_report.Check("the database is made", (await databases.MakeAsync(server, "shop", cancellationToken)).IsSuccess));
        said = await Check.CheckAsync(shop.Id, cancellationToken);

        if (_report.Check("a table that is not there is named and can be made", said is { Cause: "tables", Name: "orders", Remedy: SiteRemedy.MakeTables }, Say(said)))
        {
            var before = await File.ReadAllBytesAsync(settings, cancellationToken);
            var made = await _services.GetRequiredService<IProjectPreparation>().MakeTablesAsync(shop.Id, null, cancellationToken);
            said = await Check.CheckAsync(shop.Id, cancellationToken);
            var after = await File.ReadAllBytesAsync(settings, cancellationToken);
            _report.Check("made, the page works and the settings are what they were",
                made.IsSuccess && said is { State: SiteState.Answers } && before.SequenceEqual(after), $"{Say(said)} {Describe(made.Problems)}");
        }

        await File.WriteAllTextAsync(settings, Settings(password: "wrong"), cancellationToken);
        said = await Check.CheckAsync(shop.Id, cancellationToken);
        _report.Check("a wrong password is said with the settings that hold it", said is { Cause: "database-login", Name: "root", In: ".env: DB_USERNAME, DB_PASSWORD", Remedy: SiteRemedy.OpenSettings }, Say(said));

        await File.WriteAllTextAsync(settings, Settings(at: FreePorts(1)[0].ToString()), cancellationToken);
        said = await Check.CheckAsync(shop.Id, cancellationToken);
        _report.Check("a wrong port is said with the settings that hold it", said is { Cause: "database-place", In: ".env: DB_HOST, DB_PORT" }, Say(said));

        await File.WriteAllTextAsync(settings, Settings(), cancellationToken);
        await _control.StopAsync(_installed.Single(subject => subject.Installation.PackageId.Value == "mariadb"), cancellationToken);
        said = await Check.CheckAsync(shop.Id, cancellationToken);

        if (_report.Check("a database server that is stopped is named and can be started", said is { Cause: "database-stopped", Remedy: SiteRemedy.Fix { What: ProblemFix.StartOther } }, Say(said)))
        {
            var mended = await Fixes.ApplyAsync(((SiteRemedy.Fix)said!.Remedy!).What, null, cancellationToken);
            said = await Check.CheckAsync(shop.Id, cancellationToken);
            _report.Check("started, the page works again", mended.IsSuccess && said is { State: SiteState.Answers }, $"{Say(said)} {Describe(mended.Problems)}");
        }
    }

    private async Task StartAsync(Project project, CancellationToken cancellationToken)
    {
        var started = await Projects.StartAsync(project.Id, cancellationToken);
        Require(started.IsSuccess || _report.Check($"{project.Name}: starts", false, Describe(started.Problems)));
    }

    /// <summary>PHP looks at a file again only after a moment, unless it is another one.</summary>
    private static async Task PageAsync(Project project, string text, CancellationToken cancellationToken)
    {
        await File.WriteAllTextAsync(Path.Combine(project.Location, "index.php"), text, cancellationToken);
        await Task.Delay(TimeSpan.FromSeconds(3), cancellationToken);
    }

    private async Task<Project> AddAsync(string name, string kind, CancellationToken cancellationToken, params (string File, string Text)[] files)
    {
        var folder = Path.Combine(_paths.DataDirectory, "sites", name);

        foreach (var (file, text) in files)
        {
            var path = Path.Combine(folder, file);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await File.WriteAllTextAsync(path, text, cancellationToken);
        }

        var known = await Projects.IdentifyTypeAsync(folder, cancellationToken);
        Require(known.Type?.Value == kind || _report.Check($"{name}: is recognised", false, known.Type?.Value ?? "no kind"));
        var project = (await Projects.RegisterAsync(new ProjectRegistrationRequest { Name = name, Location = folder, Type = known.Type!.Value }, cancellationToken)).Value!;
        var given = await _services.GetRequiredService<IProjectEnvironmentSetup>().SetUpAsync(project.Id, cancellationToken);
        Require(given.IsSuccess || _report.Check($"{name}: is given what it runs on", false, Describe(given.Problems)));

        return project;
    }

    private static string Say(SiteFinding? finding) => finding is null
        ? "nothing"
        : $"{finding.State} {finding.Status} {finding.Cause} {finding.Name} {finding.In} {finding.Message} {finding.File}:{finding.Line} {finding.Remedy}";
}
