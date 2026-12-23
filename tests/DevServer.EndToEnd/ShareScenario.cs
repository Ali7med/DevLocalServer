using System.Diagnostics;
using System.Net;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.EnvironmentManager;
using DevServer.Core.Modules.ProjectManager;
using DevServer.Core.Modules.ServiceManager;
using DevServer.Core.Results;
using Microsoft.Extensions.DependencyInjection;

namespace DevServer.EndToEnd;

/// <summary>
/// A site is opened to others and closed again (CR-73). Everything but Cloudflare's own servers is real: a
/// small program stands in for theirs, so that a run of the tests never puts this computer on the internet.
/// </summary>
internal sealed class ShareScenario(RunPaths paths, ProcessGroup processes, Report report)
    : Scenario(paths, processes, report, services => services.AddSingleton<IDeclaredTunnelSource, StandIn>())
{
    private const string Name = "e2e-quiet-river.trycloudflare.com";

    /// <summary>Answers as the real program does: first without a name, then with one, then ready.</summary>
    private const string Program =
        """
        <?php
        $since = microtime(true) - (float) getenv('E2E_STARTED');
        header('Content-Type: application/json');
        if ($_SERVER['REQUEST_URI'] === '/quicktunnel') {
            echo '{"hostname":"' . ($since > 1 ? 'e2e-quiet-river.trycloudflare.com' : '') . '"}';
        } elseif ($_SERVER['REQUEST_URI'] === '/ready') {
            http_response_code($since > 2 ? 200 : 503);
        } elseif ($_SERVER['REQUEST_URI'] === '/end') {
            exec('taskkill /F /PID ' . getmypid());
        }
        """;

    private const string Page = "<?php echo json_encode(['site' => basename(__DIR__), 'https' => $_SERVER['HTTPS'] ?? 'off', 'host' => $_SERVER['HTTP_HOST'], 'home' => defined('WP_HOME') ? WP_HOME : '']);";

    private int _port;

    public override async Task ExecuteAsync(CancellationToken cancellationToken)
    {
        await LoadAsync(cancellationToken);

        // The real program comes and is what its declaration says. It is asked for its options only.
        var real = await InstallAsync("cloudflared", cancellationToken, hasService: false);
        var declared = new Packages.Declarations.DeclaredTunnelSource(_services.GetRequiredService<Packages.Declarations.PackageCatalogProvider>()).Tunnel(real.Installation)!;
        var help = await SayAsync(declared.Executable, "tunnel", "--help");
        _report.Check("the real program knows every option it is given",
            declared.Arguments.Where(argument => argument.StartsWith("--", StringComparison.Ordinal)).All(option => help.Contains(option, StringComparison.Ordinal)) &&
                File.Exists(declared.Arguments[declared.Arguments.ToList().IndexOf("--config") + 1]),
            string.Join(" ", declared.Arguments));

        var ports = FreePorts(3).Select(port => port.ToString()).ToArray();
        var folder = Path.Combine(_paths.DataDirectory, "default");
        Directory.CreateDirectory(folder);
        await File.WriteAllTextAsync(Path.Combine(folder, "index.php"), Page, cancellationToken);
        var php = await InstallAsync("php", cancellationToken, changed: new Dictionary<string, string> { ["port"] = ports[0] });
        var program = Path.Combine(_paths.DataDirectory, "program.php");
        await File.WriteAllTextAsync(program, Program, cancellationToken);
        StandIn.Declared = new DeclaredTunnel(
            Path.Combine(php.Installation.InstallRoot, "php.exe"), ["-n", "-S", DeclaredTunnel.ControlPlaceholder, program], declared.NamePath, declared.NamePattern, declared.ReadyPath);

        foreach (var (server, port) in new[] { ("nginx", ports[1]), ("apache", ports[2]) })
        {
            _port = int.Parse(port);
            var web = await InstallAsync(server, cancellationToken, changed: new Dictionary<string, string>
            {
                ["port"] = port, ["documentRoot"] = folder, ["runtimeAddress"] = $"127.0.0.1:{ports[0]}",
            });
            await CheckAsync(server, php, web, cancellationToken);
            await _control.StopAsync(web, cancellationToken);
        }
    }

    private async Task CheckAsync(string server, ServiceSubject php, ServiceSubject web, CancellationToken cancellationToken)
    {
        var projects = _services.GetRequiredService<IProjectOperations>();
        var sharing = _services.GetRequiredService<ISharedSites>();
        var shared = await ProjectAsync($"{server} shop", server, php, web, wordpress: false, cancellationToken);
        var secret = await ProjectAsync($"{server} secret", server, php, web, wordpress: false, cancellationToken);
        var blog = await ProjectAsync($"{server} blog", server, php, web, wordpress: true, cancellationToken);
        await projects.StartAsync(secret, cancellationToken);

        Environment.SetEnvironmentVariable("E2E_STARTED", Now());
        var clock = Stopwatch.StartNew();
        var address = await sharing.ShareAsync(shared, null, cancellationToken);
        Require(_report.Check($"{server}: a site gets a public address", address.Value == new Uri($"https://{Name}/"), $"{Seconds(clock)} {address.Value} {Describe(address.Problems)}"));

        var visit = await VisitAsync(Name, cancellationToken);
        _report.Check($"{server}: a visitor sees that site, and the page knows it is https",
            visit.Contains($"\"site\":\"{server} shop\"", StringComparison.Ordinal) && visit.Contains("\"https\":\"on\"", StringComparison.Ordinal) && visit.Contains(Name, StringComparison.Ordinal), visit);
        _report.Check($"{server}: at its own address it is as before", (await VisitAsync($"{server}-shop.localhost", cancellationToken, https: false)).Contains("\"https\":\"off\"", StringComparison.Ordinal));

        await sharing.StopAsync(shared, cancellationToken);
        visit = await VisitAsync(Name, cancellationToken);
        _report.Check($"{server}: after the end the name leads to no project", !visit.Contains($"{server} shop", StringComparison.Ordinal) && !visit.Contains("secret", StringComparison.Ordinal) && sharing.Shared.Count == 0, visit);
        _report.Check($"{server}: and the site itself still answers", (await VisitAsync($"{server}-shop.localhost", cancellationToken, https: false)).Contains($"{server} shop", StringComparison.Ordinal));

        Environment.SetEnvironmentVariable("E2E_STARTED", Now());
        await sharing.ShareAsync(blog, null, cancellationToken);
        visit = await VisitAsync(Name, cancellationToken);
        _report.Check($"{server}: WordPress is told the public address",
            visit.Contains($"\"home\":\"https:\\/\\/{Name}\"", StringComparison.Ordinal) && (await VisitAsync($"{server}-blog.localhost", cancellationToken, https: false)).Contains("\"home\":\"\"", StringComparison.Ordinal), visit);

        // The connection is lost: its program ends by itself.
        var ended = new TaskCompletionSource();
        sharing.Changed += (_, _) => ended.TrySetResult();
        var name = Path.Combine(php.Installation.InstallRoot, "php.exe");
        foreach (var process in Process.GetProcessesByName("php").Where(process => process.MainModule?.FileName == name))
        {
            process.Kill();
        }

        await Task.WhenAny(ended.Task, Task.Delay(TimeSpan.FromSeconds(5), cancellationToken));
        var status = await projects.StatusAsync(blog, cancellationToken);
        var clean = false;

        // The web server starts again to forget the name, and Apache takes its time.
        for (clock.Restart(); !clean && clock.Elapsed < TimeSpan.FromSeconds(20); await Task.Delay(500, cancellationToken))
        {
            try
            {
                status = await projects.StatusAsync(blog, cancellationToken);
                clean = status.Value?.Status == ProjectStatus.Running && !(await VisitAsync(Name, cancellationToken)).Contains("blog", StringComparison.Ordinal);
            }
            catch (HttpRequestException)
            {
            }
        }

        _report.Check($"{server}: a lost connection is noticed, and the site goes on without the name",
            ended.Task.IsCompleted && sharing.Shared.Count == 0 && clean, $"{Seconds(clock)} {status.Value?.Status}");
        await projects.StopAsync(blog, cancellationToken);
    }

    private static string Now() => (DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0).ToString(System.Globalization.CultureInfo.InvariantCulture);

    private async Task<ProjectId> ProjectAsync(string name, string server, ServiceSubject php, ServiceSubject web, bool wordpress, CancellationToken cancellationToken)
    {
        var folder = Path.Combine(_paths.DataDirectory, "sites", name);
        Directory.CreateDirectory(folder);
        await File.WriteAllTextAsync(Path.Combine(folder, "index.php"), Page, cancellationToken);

        if (wordpress)
        {
            await File.WriteAllTextAsync(Path.Combine(folder, "wp-config.php"), "<?php", cancellationToken);
        }

        var projects = _services.GetRequiredService<IProjectOperations>();
        var kind = await projects.IdentifyTypeAsync(folder, cancellationToken);
        var project = (await projects.RegisterAsync(new ProjectRegistrationRequest { Name = name, Location = folder, Type = kind.Type!.Value }, cancellationToken)).Value!;
        var environments = _services.GetRequiredService<IEnvironmentOperations>();
        var environment = (await environments.ListAsync(cancellationToken)).FirstOrDefault(candidate => candidate.Name == server) ??
            (await environments.CreateAsync(new CreateEnvironmentRequest
            {
                Name = server,
                Supplies = [.. new[] { php, web }.Select(subject => new SuppliedPackage { PackageId = subject.Installation.PackageId, Version = subject.Installation.Version })],
            }, cancellationToken)).Value!;
        await projects.AssignEnvironmentAsync(project.Id, environment.Id, cancellationToken);

        return project.Id;
    }

    /// <summary>What reaches this computer when somebody opens the public address.</summary>
    private async Task<string> VisitAsync(string host, CancellationToken cancellationToken, bool https = true)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"http://127.0.0.1:{_port}/");
        request.Headers.Host = https ? host : $"{host}:{_port}";

        if (https)
        {
            request.Headers.Add("X-Forwarded-Proto", "https");
        }

        using var answer = await _http.SendAsync(request, cancellationToken);
        return await answer.Content.ReadAsStringAsync(cancellationToken);
    }

    private static async Task<string> SayAsync(string program, params string[] arguments)
    {
        using var process = Process.Start(new ProcessStartInfo(program, arguments) { RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true })!;
        var error = process.StandardError.ReadToEndAsync();
        var text = await process.StandardOutput.ReadToEndAsync();
        await process.WaitForExitAsync();

        return text + await error;
    }

    private sealed class StandIn : IDeclaredTunnelSource
    {
        public static DeclaredTunnel? Declared { get; set; }

        public IReadOnlyList<PackageId> Tools() => [Id("cloudflared")];

        public DeclaredTunnel? Tunnel(InstallationRecord record) => Declared;
    }
}
