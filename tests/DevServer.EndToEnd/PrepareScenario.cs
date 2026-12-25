using System.Diagnostics;
using System.Text.Json;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.ProjectManager;
using DevServer.Core.Results;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace DevServer.EndToEnd;

/// <summary>
/// Projects as a repository holds them are prepared with one press, and what they write themselves is found and read.
/// Their libraries are folders beside them, so with the packages in the cache nothing is fetched from the internet.
/// </summary>
internal sealed class PrepareScenario(RunPaths paths, ProcessGroup processes, Report report, string root)
    : Scenario(paths, processes, report)
{
    /// <summary>Does what Laravel's own does here: a key into the line that waits for it, and a table.</summary>
    private const string Artisan =
        """
        <?php
        require __DIR__ . '/vendor/autoload.php';
        $env = settings(__DIR__);

        if ($argv[1] === 'key:generate') {
            if (file_exists(__DIR__ . '/slow')) { echo "waiting\n"; sleep(60); }
            $text = file_get_contents(__DIR__ . '/.env');
            if (!preg_match('/^APP_KEY=/m', $text)) { echo "No APP_KEY variable was found\n"; exit(1); }
            file_put_contents(__DIR__ . '/.env', preg_replace('/^APP_KEY=.*$/m', 'APP_KEY=base64:' . base64_encode(random_bytes(32)), $text));
        } elseif ($argv[1] === 'migrate') {
            database($env)->exec('CREATE TABLE orders (id INT PRIMARY KEY)');
        }
        """;

    private const string Framework =
        """
        <?php
        function settings(string $folder): array {
            $env = [];
            foreach (file($folder . '/.env') as $line) {
                if (preg_match('/^(\w+)=(.*)$/', trim($line), $found)) { $env[$found[1]] = trim($found[2], '"'); }
            }
            return $env;
        }
        function database(array $env): PDO {
            return new PDO("mysql:host={$env['DB_HOST']};port={$env['DB_PORT']};dbname={$env['DB_DATABASE']}", $env['DB_USERNAME'], $env['DB_PASSWORD']);
        }
        """;

    private const string Page =
        """
        <?php
        $root = dirname(__DIR__);
        require $root . '/vendor/autoload.php';
        $env = settings($root);

        if (parse_url($_SERVER['REQUEST_URI'], PHP_URL_PATH) === '/fail') {
            $day = date('Y-m-d');
            @mkdir($root . '/storage/logs', 0777, true);
            file_put_contents($root . "/storage/logs/laravel-$day.log",
                "[$day 10:00:00] local.ERROR: No price for the order {\"exception\":\"[object] (RuntimeException(code: 0): No price for the order at Order.php:5)\n[stacktrace]\n#0 {main}\n\"} \n", FILE_APPEND);
            http_response_code(500);
            exit;
        }

        echo 'orders ', database($env)->query('SELECT COUNT(*) FROM orders')->fetchColumn(), str_starts_with($env['APP_KEY'], 'base64:') ? ' with a key' : ' without a key';
        """;

    private IProjectOperations Projects => _services.GetRequiredService<IProjectOperations>();

    private IProjectPreparation Preparation => _services.GetRequiredService<IProjectPreparation>();

    private IProjectLogs ProjectLogs => _services.GetRequiredService<IProjectLogs>();

    private IProjectActivity Activity => _services.GetRequiredService<IProjectActivity>();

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
        await InstallAsync("composer", cancellationToken, hasService: false);

        var shop = await CheckLaravelAsync(cancellationToken);
        await CheckLogsAsync(shop, cancellationToken);
        await CheckWordPressAsync(cancellationToken);

        // Last, so that the rest is known also where Node.js is neither kept nor reachable.
        await InstallAsync("node", cancellationToken, hasService: false);
        await CheckNodeAsync(cancellationToken);

        foreach (var project in await Projects.ListAsync(cancellationToken))
        {
            await Projects.StopAsync(project.Id, cancellationToken);
        }
    }

    public override async Task CleanUpAsync()
    {
        foreach (var project in await Projects.ListAsync())
        {
            await _services.GetRequiredService<IProjectProcesses>().StopAsync(project.Id);
        }

        await base.CleanUpAsync();
    }

    private async Task<Project> CheckLaravelAsync(CancellationToken cancellationToken)
    {
        var shop = await AddAsync("Shop", "laravel", cancellationToken,
            ("artisan", Artisan),
            ("composer.json", """
                {
                  "name": "e2e/shop",
                  "require": { "laravel/framework": "^13.0" },
                  "repositories": [{ "type": "path", "url": "framework", "options": { "symlink": false } }, { "packagist.org": false }]
                }
                """),
            ("framework/composer.json", """{ "name": "laravel/framework", "version": "13.0.0", "autoload": { "files": ["helpers.php"] } }"""),
            ("framework/helpers.php", Framework),
            (".env.example", "APP_NAME=Laravel\nAPP_KEY=\nAPP_URL=http://localhost\nDB_CONNECTION=mysql\nDB_HOST=127.0.0.1\nDB_PORT=3306\nDB_DATABASE=laravel\nDB_USERNAME=root\nDB_PASSWORD=\n"),
            ("public/index.php", Page),
            ("slow", string.Empty));

        var before = await Preparation.LookAsync(shop.Id, cancellationToken);
        Require(_report.Check("a clone says what it lacks",
            before is { IsKnown: true, IsReady: false, CanPrepare: true } &&
                before.Needs.Select(need => need.Kind).SequenceEqual([ProjectNeedKind.Folder, ProjectNeedKind.Settings, ProjectNeedKind.Database]), Say(before)));

        // Stopped while its key is made: the settings are there by then.
        var stopped = Preparation.PrepareAsync(shop.Id, null, cancellationToken);
        var waiting = await WaitAsync(() => Task.FromResult(stopped.IsCompleted || Activity.Current is [{ Detail: "waiting" }]), seconds: 120);
        Require(waiting && !stopped.IsCompleted || _report.Check("it comes as far as its key", false, stopped.IsCompleted ? Describe((await stopped).Problems) : "nothing happened"));
        var early = await Projects.StartAsync(shop.Id, cancellationToken);
        _report.Check("it is not started while it is prepared", early.Problems is [{ Code: ProblemCodes.ProjectBeingMade }], Describe(early.Problems));

        var clock = Stopwatch.StartNew();
        Activity.Stop(Activity.Current.Single().Id);
        var result = await stopped;
        var between = await Preparation.LookAsync(shop.Id, cancellationToken);
        _report.Check("stopped, it says that its key and its database are still missing",
            result.IsCancelled && Activity.Current.Count == 0 && between.Needs.Select(need => need.Kind).SequenceEqual([ProjectNeedKind.Key, ProjectNeedKind.Database]), $"{Seconds(clock)} {Say(between)}");

        File.Delete(Path.Combine(shop.Location, "slow"));
        clock.Restart();
        var prepared = await Preparation.PrepareAsync(shop.Id, null, cancellationToken);
        var started = await Projects.StartAsync(shop.Id, cancellationToken);
        var after = await Preparation.LookAsync(shop.Id, cancellationToken);
        var address = (await _services.GetRequiredService<IProjectSites>().AddressesAsync(cancellationToken))[shop.Id];
        var (status, body) = await GetAsync(address, cancellationToken);
        Require(_report.Check("prepared again it is ready, and its page works",
            prepared.Value?.DatabaseMade is { Length: > 0 } && after.IsReady && started.IsSuccess && status == 200 && body == "orders 0 with a key",
            $"{Seconds(clock)} {status} {body} {Say(after)} {Describe(prepared.Problems)} {Describe(started.Problems)}"));

        // As the user has it from now on.
        var settings = Path.Combine(shop.Location, ".env");
        await File.AppendAllTextAsync(settings, "# mine\r\nMAIL_HOST=smtp.example.test\n", cancellationToken);
        var mine = await File.ReadAllBytesAsync(settings, cancellationToken);
        Directory.Delete(Path.Combine(shop.Location, "vendor"), recursive: true);
        prepared = await Preparation.PrepareAsync(shop.Id, null, cancellationToken);
        (_, body) = await GetAsync(address, cancellationToken);
        var now = await File.ReadAllBytesAsync(settings, cancellationToken);
        _report.Check("again it brings only what is gone, and leaves settings, key and database alone",
            prepared.Value is { DatabaseMade: null } && body == "orders 0 with a key" && now.SequenceEqual(mine), $"{body} {Describe(prepared.Problems)}");

        return shop;
    }

    private async Task CheckLogsAsync(Project shop, CancellationToken cancellationToken)
    {
        var none = await ProjectLogs.OfAsync(shop, cancellationToken);
        _report.Check("a log that is not there yet is listed", none is [{ State: ProjectLogState.NotYet }], string.Join(", ", none.Select(log => log.Name)));

        var address = (await _services.GetRequiredService<IProjectSites>().AddressesAsync(cancellationToken))[shop.Id];
        var old = Path.Combine(shop.Location, "storage", "logs", "laravel-2020-01-01.log");
        Directory.CreateDirectory(Path.GetDirectoryName(old)!);
        await File.WriteAllTextAsync(old, "[2020-01-01 00:00:00] local.ERROR: long ago\n", cancellationToken);
        File.SetLastWriteTimeUtc(old, new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        await GetAsync(new Uri(address, "/fail"), cancellationToken);

        // What the Logs page lists, and how it reads it.
        var logs = await ProjectLogs.OfAsync(shop, cancellationToken);
        var read = logs is [{ IsThere: true } log] ? await _services.GetRequiredService<ILogFiles>().ReadAsync(log.Path, 0, cancellationToken) : null;
        _report.Check("the newest of its logs has the error of its own code",
            logs is [{ Name: var name }] && !name.Contains("2020", StringComparison.Ordinal) && read?.Lines.Any(line => line.Contains("No price for the order", StringComparison.Ordinal)) == true,
            $"{string.Join(", ", logs.Select(entry => entry.Name))}, {read?.Lines.Count} lines");

        await using var client = await McpClient.CreateAsync(
            new StdioClientTransport(new StdioClientTransportOptions
            {
                Name = "DevServer",
                Command = Path.Combine(AppContext.BaseDirectory, "Mcp", "DevServer.Mcp.exe"),
                Arguments = ["--folder", root],
                WorkingDirectory = shop.Location,
            }), cancellationToken: cancellationToken);
        var said = await AskAsync(client, "devserver_read_log", new() { ["project"] = "Shop", ["contains"] = "price" }, cancellationToken);
        _report.Check("an AI tool reads the same", said.Contains("No price for the order", StringComparison.Ordinal) && said.Contains("storage", StringComparison.Ordinal), said);
        var page = await AskAsync(client, "devserver_open_page", new() { ["project"] = "Shop", ["path"] = "/fail" }, cancellationToken);
        _report.Check("and is told with the page that failed", JsonDocument.Parse(page).RootElement.GetProperty("newErrors").EnumerateArray().Any(line => line.GetString()!.Contains("No price", StringComparison.Ordinal)), page);

        // A repository can hold a link to anywhere.
        var elsewhere = Path.Combine(_paths.DataDirectory, "elsewhere");
        Directory.CreateDirectory(elsewhere);
        await File.WriteAllTextAsync(Path.Combine(elsewhere, "secret.log"), "secret", cancellationToken);
        Directory.Delete(Path.Combine(shop.Location, "storage", "logs"), recursive: true);

        using (var link = Process.Start(new ProcessStartInfo("cmd.exe", ["/c", "mklink", "/J", Path.Combine(shop.Location, "storage", "logs"), elsewhere]) { CreateNoWindow = true, RedirectStandardOutput = true })!)
        {
            await link.WaitForExitAsync(cancellationToken);
        }

        said = await AskAsync(client, "devserver_read_log", new() { ["project"] = "Shop" }, cancellationToken);
        _report.Check("a link out of the project is not followed",
            File.Exists(Path.Combine(shop.Location, "storage", "logs", "secret.log")) && (await ProjectLogs.OfAsync(shop, cancellationToken)).All(entry => !entry.IsThere) && !said.Contains("secret", StringComparison.Ordinal), said);
        Directory.Delete(Path.Combine(shop.Location, "storage", "logs"));
    }

    private async Task CheckNodeAsync(CancellationToken cancellationToken)
    {
        var front = await AddAsync("Front", "node", cancellationToken,
            ("package.json", """{ "name": "front", "version": "1.0.0", "private": true, "scripts": { "start": "node server.js" }, "dependencies": { "greeter": "file:greeter" } }"""),
            ("package-lock.json", """
                {
                  "name": "front", "version": "1.0.0", "lockfileVersion": 3, "requires": true,
                  "packages": {
                    "": { "name": "front", "version": "1.0.0", "dependencies": { "greeter": "file:greeter" } },
                    "greeter": { "version": "1.0.0" },
                    "node_modules/greeter": { "resolved": "greeter", "link": true }
                  }
                }
                """),
            ("greeter/package.json", """{ "name": "greeter", "version": "1.0.0", "main": "index.js" }"""),
            ("greeter/index.js", "module.exports = () => 'hello from a library';"),
            ("server.js", "require('http').createServer((request, response) => response.end(require('greeter')())).listen(process.env.PORT, '127.0.0.1');"));

        var before = await Preparation.LookAsync(front.Id, cancellationToken);
        var clock = Stopwatch.StartNew();
        var prepared = await Preparation.PrepareAsync(front.Id, null, cancellationToken);
        var after = await Preparation.LookAsync(front.Id, cancellationToken);
        _report.Check("a Node.js project gets what its lock file names",
            before.Needs is [{ Kind: ProjectNeedKind.Folder, Name: "node_modules" }] && prepared.IsSuccess && after.IsReady, $"{Seconds(clock)} {Say(before)} / {Say(after)} {Describe(prepared.Problems)}");

        var started = await Projects.StartAsync(front.Id, cancellationToken);
        var address = (await _services.GetRequiredService<IProjectSites>().AddressesAsync(cancellationToken))[front.Id];
        var body = string.Empty;
        await WaitAsync(async () => (body = (await GetAsync(address, cancellationToken)).Body) == "hello from a library", seconds: 20);
        _report.Check("and answers with it", started.IsSuccess && body == "hello from a library", $"{address} {body} {Describe(started.Problems)}");
    }

    /// <summary>Only the files that matter here. What reads the settings stands in for WordPress.</summary>
    private async Task CheckWordPressAsync(CancellationToken cancellationToken)
    {
        var blog = await AddAsync("Blog", "wordpress", cancellationToken,
            ("wp-load.php", "<?php require __DIR__ . '/wp-config.php';"),
            ("wp-includes/version.php", "<?php $wp_version = '7.0';"),
            ("index.php", "<?php require __DIR__ . '/wp-load.php';"),
            ("wp-config.php", "<?php\r\n// The settings of my blog, with 'WP_DEBUG' off.\r\ndefine( 'DB_NAME', 'elsewhere' );\r\ndefine( 'WP_DEBUG', false );\r\n\r\nif ( ! defined( 'ABSPATH' ) ) {\r\n\tdefine( 'ABSPATH', __DIR__ . '/' );\r\n}\r\n\r\nrequire_once ABSPATH . 'wp-settings.php';\r\n"),
            ("wp-settings.php", """
                <?php
                if (WP_DEBUG && defined('WP_DEBUG_LOG') && WP_DEBUG_LOG) {
                    @mkdir(__DIR__ . '/wp-content');
                    ini_set('log_errors', '1');
                    ini_set('error_log', __DIR__ . '/wp-content/debug.log');
                }
                error_log('The menu is empty');
                echo 'blog ', WP_DEBUG ? 'debug' : 'quiet', defined('WP_DEBUG_DISPLAY') && !WP_DEBUG_DISPLAY ? ' hidden' : '';
                """));
        await Projects.StartAsync(blog.Id, cancellationToken);
        var address = (await _services.GetRequiredService<IProjectSites>().AddressesAsync(cancellationToken))[blog.Id];
        var (_, quiet) = await GetAsync(address, cancellationToken);
        var off = await ProjectLogs.OfAsync(blog, cancellationToken);
        _report.Check("WordPress writes no log until it is told to, and that is said", quiet == "blog quiet" && off is [{ State: ProjectLogState.Off, SetIn: "wp-config.php" }], $"{quiet} {string.Join(", ", off.SelectMany(log => log.Off))}");

        var turned = await ProjectLogs.TurnOnAsync(blog, cancellationToken);
        var body = string.Empty;

        // PHP looks at a changed file again after a moment.
        await WaitAsync(async () => (body = (await GetAsync(address, cancellationToken)).Body) == "blog debug hidden", seconds: 10);
        var on = await ProjectLogs.OfAsync(blog, cancellationToken);
        var read = on is [{ IsThere: true } log] ? await _services.GetRequiredService<ILogFiles>().ReadAsync(log.Path, 0, cancellationToken) : null;
        _report.Check("turned on, the site still works and its log has what it says",
            turned.IsSuccess && body == "blog debug hidden" && read?.Lines.Any(line => line.Contains("The menu is empty", StringComparison.Ordinal)) == true, $"{body} {read?.Lines.Count} lines {Describe(turned.Problems)}");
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

    private static async Task<string> AskAsync(McpClient client, string tool, Dictionary<string, object?> arguments, CancellationToken cancellationToken) =>
        string.Concat((await client.CallToolAsync(tool, arguments, cancellationToken: cancellationToken)).Content.OfType<TextContentBlock>().Select(block => block.Text));

    private static string Say(ProjectReadiness readiness) =>
        string.Join(", ", readiness.Needs.Concat(readiness.Unseen).Select(need => $"{need.Kind} {need.Name}".Trim()));
}
