using System.Diagnostics;
using System.Net.WebSockets;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.EnvironmentManager;
using DevServer.Core.Modules.ProjectManager;
using DevServer.Core.Modules.VersionManager;
using DevServer.Core.Results;
using Microsoft.Extensions.DependencyInjection;

namespace DevServer.EndToEnd;

/// <summary>What is not PHP: each project on the Node.js version it asks for (CR-77).</summary>
internal sealed class AppsScenario(RunPaths paths, ProcessGroup processes, Report report)
    : Scenario(paths, processes, report)
{
    private const string Older = "22.23.2";
    private const string Newer = "24.18.1";

    private IProjectEnvironmentSetup Setup => _services.GetRequiredService<IProjectEnvironmentSetup>();

    public override async Task ExecuteAsync(CancellationToken cancellationToken)
    {
        await LoadAsync(cancellationToken);
        await InstallAsync("node", cancellationToken, Older, hasService: false);
        await InstallAsync("node", cancellationToken, Newer, hasService: false);
        _report.Check("both versions are there", (await _services.GetRequiredService<IVersionManager>().InstalledAsync(Id("node"), cancellationToken)).Count == 2);

        var ports = FreePorts(3).Select(port => port.ToString()).ToArray();
        await InstallAsync("php", cancellationToken, changed: new Dictionary<string, string> { ["port"] = ports[2] });
        await InstallAsync("nginx", cancellationToken, changed: new Dictionary<string, string>
        {
            ["port"] = ports[0], ["documentRoot"] = _paths.DataDirectory, ["runtimeAddress"] = $"127.0.0.1:{ports[2]}",
        });

        var old = await AddAsync("old shop", cancellationToken, (".nvmrc", "v22\n"));
        var current = await AddAsync("متجر جديد", cancellationToken);
        await CheckAsync("the version a project asks for in .nvmrc is used", old, Older, cancellationToken);
        await CheckAsync("the newest where it asks for none", current, Newer, cancellationToken);

        var moved = await Setup.UseRuntimeAsync(current, Id("node"), Older, cancellationToken);
        _report.Check("a project is moved to the other version", moved.IsSuccess, Describe(moved.Problems));
        await CheckAsync("and its terminal follows", current, Older, cancellationToken);

        await RunAsync("nginx", "shop nginx", "127.0.0.1", cancellationToken);

        await RunViteAsync(cancellationToken);

        // Another program answers on ::1, as many do that are told "localhost".
        await RunAsync("nginx", "shop six", "::1", cancellationToken);

        await RemoveAsync(_installed.Single(subject => subject.Installation.PackageId == Id("nginx")));
        _installed.RemoveAll(subject => subject.Installation.PackageId == Id("nginx"));
        await InstallAsync("apache", cancellationToken, changed: new Dictionary<string, string>
        {
            ["port"] = ports[1], ["documentRoot"] = _paths.DataDirectory, ["runtimeAddress"] = $"127.0.0.1:{ports[2]}",
        });
        await RunAsync("apache", "shop apache", "127.0.0.1", cancellationToken);
    }

    public override async Task CleanUpAsync()
    {
        foreach (var project in await _services.GetRequiredService<IProjectOperations>().ListAsync())
        {
            await _services.GetRequiredService<IProjectProcesses>().StopAsync(project.Id);
        }

        await base.CleanUpAsync();
    }

    private const string Server =
        """
        const http = require('http'), crypto = require('crypto'), fs = require('fs');
        const server = http.createServer((request, response) => {
          if (request.url === '/end') { response.end('ending'); setTimeout(() => process.exit(3), 100); return; }
          if (request.url === '/slowly') { response.write('first'); setTimeout(() => response.end('last'), 1500); return; }
          response.setHeader('content-type', 'application/json');
          response.end(JSON.stringify({ node: process.version, host: request.headers.host, proto: request.headers['x-forwarded-proto'], url: request.url, id: process.pid }));
        });
        // The smallest thing a browser takes for a live connection.
        server.on('upgrade', (request, socket) => {
          const key = crypto.createHash('sha1').update(request.headers['sec-websocket-key'] + '258EAFA5-E914-47DA-95CA-C5AB0DC85B11').digest('base64');
          socket.write(`HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: ${key}\r\n\r\n`);
          socket.write(Buffer.concat([Buffer.from([0x81, 5]), Buffer.from('hello')]));
        });
        setTimeout(() => server.listen(process.env.PORT, 'WHERE', () => console.log('listening on ' + process.env.PORT)), 5000);
        process.on('SIGINT', () => { fs.writeFileSync('ended.txt', 'asked to end'); process.exit(0); });
        """;

    private async Task RunAsync(string server, string name, string where, CancellationToken cancellationToken)
    {
        var projects = _services.GetRequiredService<IProjectOperations>();
        var processes = _services.GetRequiredService<IProjectProcesses>();
        var project = await AddAsync(name, cancellationToken,
            ("package.json", """{ "name": "app", "version": "1.0.0", "private": true, "scripts": { "dev": "node server.js" } }"""),
            ("server.js", Server.Replace("WHERE", where, StringComparison.Ordinal)),
            ("worker.js", "let n = 0; setInterval(() => console.log('worked ' + ++n), 300);"));
        var folder = (await projects.GetAsync(project, cancellationToken)).Value!.Location;
        await processes.SaveAsync(project, null, "Worker", "node worker.js", cancellationToken);

        var clock = Stopwatch.StartNew();
        var starting = projects.StartAsync(project, cancellationToken);
        var address = (await _services.GetRequiredService<IProjectSites>().AddressesAsync(cancellationToken))[project];
        var seen = new List<int>();
        var early = await WaitAsync(async () =>
        {
            var (code, page) = await GetAsync(address, cancellationToken);
            seen.Add(code);
            return code == 200 || (code == 503 && page.Contains("looks again by itself", StringComparison.Ordinal));
        }, 30) && seen[^1] == 503;
        var started = await starting;
        var listed = await processes.ListAsync(project, cancellationToken);
        Require(_report.Check($"{name}: starts, with a worker beside it",
            started is { IsSuccess: true, Problems.Count: 0 } && listed.Count == 2 && listed.All(process => process.IsRunning), $"{Seconds(clock)} {string.Join(", ", listed.Select(process => $"{process.Id} {process.IsRunning}"))} {Describe(started.Problems)}"));
        _report.Check($"{name}: until it answers its address says that it starts", early, string.Join(", ", seen));

        clock.Restart();
        var (status, body) = await GetAsync(new Uri(address, "/a/b?c=1"), cancellationToken);
        Require(_report.Check($"{name}: its address leads to it through {server}",
            status == 200 && clock.Elapsed < TimeSpan.FromSeconds(1) && body.Contains($"\"host\":\"{address.Authority}\"", StringComparison.Ordinal) && body.Contains("\"url\":\"/a/b?c=1\"", StringComparison.Ordinal) &&
                body.Contains("\"proto\":\"http\"", StringComparison.Ordinal) && body.Contains($"\"node\":\"v{Newer}\"", StringComparison.Ordinal), $"{address} {status} {Seconds(clock)} {body}"));

        using (var live = new ClientWebSocket())
        {
            var heard = string.Empty;

            try
            {
                await live.ConnectAsync(new UriBuilder(address) { Scheme = "ws" }.Uri, cancellationToken);
                var buffer = new byte[32];
                var got = await live.ReceiveAsync(buffer, cancellationToken).WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);
                heard = System.Text.Encoding.UTF8.GetString(buffer, 0, got.Count);
            }
            catch (Exception ex) when (ex is WebSocketException or TimeoutException)
            {
                heard = ex.Message;
            }

            _report.Check($"{name}: a live connection reaches it", heard == "hello", heard);
        }

        using (var answer = await _http.GetAsync(new Uri(address, "/slowly"), HttpCompletionOption.ResponseHeadersRead, cancellationToken))
        {
            clock.Restart();
            var first = new byte[16];
            var count = await (await answer.Content.ReadAsStreamAsync(cancellationToken)).ReadAsync(first, cancellationToken);
            _report.Check($"{name}: what it says bit by bit is not held back", count == 5 && clock.Elapsed < TimeSpan.FromSeconds(1), $"{count} letters after {Seconds(clock)}");
        }

        var logs = _services.GetRequiredService<ILogFiles>();
        var said = await logs.ReadAsync(logs.OfService(ServiceName.ForProject(project, listed.Single(process => process.IsOwn).Id)).Path, 0, cancellationToken);
        _report.Check($"{name}: what the worker says is kept", said?.Lines.Any(line => line == "worked 3") == true, $"{said?.Lines.Count} lines");

        // Long enough at work to be started again, as declared.
        await Task.Delay(TimeSpan.FromSeconds(11), cancellationToken);
        await GetAsync(new Uri(address, "/end"), cancellationToken);
        await Task.Delay(500, cancellationToken);
        _report.Check($"{name}: after a crash it is started again",
            await WaitAsync(async () => (await GetAsync(address, cancellationToken)).Status == 200, 15) &&
                (await projects.StatusAsync(project, cancellationToken)).Value?.Status == ProjectStatus.Running);

        var https = _services.GetRequiredService<ILocalHttps>();
        await https.TurnOnAsync(cancellationToken);
        await projects.StartAsync(project, cancellationToken);
        var secure = (await _services.GetRequiredService<IProjectSites>().AddressesAsync(cancellationToken))[project];

        // Whether the certificate is to be trusted is what the run for sites is about.
        using (var trusting = new HttpClient(new HttpClientHandler { ServerCertificateCustomValidationCallback = (_, _, _, _) => true }))
        {
            seen.Clear();
            await WaitAsync(async () =>
            {
                try
                {
                    using var answer = await trusting.GetAsync(secure, cancellationToken);
                    seen.Add((int)answer.StatusCode);
                    body = await answer.Content.ReadAsStringAsync(cancellationToken);
                }
                catch (HttpRequestException ex)
                {
                    seen.Add(0);
                    body = ex.Message;
                }

                return seen[^1] == 200;
            }, 10);

            // At the first try: the start says that it answers.
            _report.Check($"{name}: over HTTPS it is told so", secure.Scheme == "https" && seen.Count == 1 && body.Contains("\"proto\":\"https\"", StringComparison.Ordinal),
                $"{secure} {string.Join(", ", seen)} {body[..Math.Min(body.Length, 200)]}");
        }

        await https.TurnOffAsync(cancellationToken: cancellationToken);
        await projects.StartAsync(project, cancellationToken);

        clock.Restart();
        var stopped = await projects.StopAsync(project, cancellationToken);
        listed = await processes.ListAsync(project, cancellationToken);
        _report.Check($"{name}: stops, asked and not killed",
            stopped.IsSuccess && listed.All(process => !process.IsRunning) && File.Exists(Path.Combine(folder, "ended.txt")) && clock.Elapsed < TimeSpan.FromSeconds(8), $"{Seconds(clock)} {Describe(stopped.Problems)}");

        await processes.SaveAsync(project, null, "Broken", "node missing.js", cancellationToken);
        started = await projects.StartAsync(project, cancellationToken);
        _report.Check($"{name}: a command that cannot run is named, with its reason, and the rest runs",
            started is { IsSuccess: true, Problems: [{ Code: ProblemCodes.ProjectProcessFailed, Component: "Broken", Detail: { } reason }] } &&
                reason.Contains("missing.js", StringComparison.Ordinal) && (await GetAsync(address, cancellationToken)).Status == 200, Describe(started.Problems));

        await projects.RemoveAsync(new RemoveProjectRequest { ProjectId = project, DeleteProjectFiles = false }, cancellationToken);
        _report.Check($"{name}: removed, nothing of it runs or is remembered",
            !Directory.EnumerateFiles(Path.Combine(_paths.DataDirectory, "services"), $"*{project.Value}*").Any() && Directory.Exists(folder));
    }

    /// <summary>What most front ends are made with, as it comes: nothing in it knows of DevServer.</summary>
    private async Task RunViteAsync(CancellationToken cancellationToken)
    {
        var projects = _services.GetRequiredService<IProjectOperations>();
        var project = await AddAsync("front", cancellationToken,
            ("package.json", """{ "name": "front", "version": "1.0.0", "private": true, "type": "module", "scripts": { "dev": "vite" }, "devDependencies": { "vite": "^7" } }"""),
            ("index.html", "<!doctype html><title>front</title><script type=\"module\" src=\"/main.js\"></script>"),
            ("main.js", "document.title = 'one';"));
        var folder = (await projects.GetAsync(project, cancellationToken)).Value!.Location;
        await TypeAsync(project, "npm install --no-audit --no-fund --loglevel=error", cancellationToken);
        Require(_report.Check("Vite is fetched", Directory.Exists(Path.Combine(folder, "node_modules", "vite"))));

        var started = await projects.StartAsync(project, cancellationToken);
        var address = (await _services.GetRequiredService<IProjectSites>().AddressesAsync(cancellationToken))[project];
        var (status, page) = await GetAsync(address, cancellationToken);
        _report.Check("a Vite project answers at its address", started.Problems.Count == 0 && status == 200 && page.Contains("/@vite/client", StringComparison.Ordinal), $"{address} {status} {Describe(started.Problems)}");

        // As its page does it: the token is in the program it is given.
        var client = (await GetAsync(new Uri(address, "/@vite/client"), cancellationToken)).Body;
        var token = System.Text.RegularExpressions.Regex.Match(client, "wsToken = \"([^\"]+)\"").Groups[1].Value;
        await GetAsync(new Uri(address, "/main.js"), cancellationToken);
        var heard = new List<string>();

        try
        {
            using var live = new ClientWebSocket();
            live.Options.AddSubProtocol("vite-hmr");
            live.Options.SetRequestHeader("Origin", address.GetLeftPart(UriPartial.Authority));
            await live.ConnectAsync(new Uri($"ws://{address.Authority}/?token={token}"), cancellationToken);
            heard.Add(await HearAsync(live, cancellationToken));
            await File.WriteAllTextAsync(Path.Combine(folder, "main.js"), "document.title = 'two';", cancellationToken);
            heard.Add(await HearAsync(live, cancellationToken));
        }
        catch (Exception ex) when (ex is WebSocketException or TimeoutException)
        {
            heard.Add(ex.Message);
        }

        _report.Check("and a page that is open hears of a change", heard is [{ } first, { } second] && first.Contains("connected", StringComparison.Ordinal) &&
            (second.Contains("full-reload", StringComparison.Ordinal) || second.Contains("update", StringComparison.Ordinal)), string.Join(" | ", heard));
        await projects.StopAsync(project, cancellationToken);
    }

    private static async Task<string> HearAsync(ClientWebSocket live, CancellationToken cancellationToken)
    {
        var buffer = new byte[4096];
        var got = await live.ReceiveAsync(buffer, cancellationToken).WaitAsync(TimeSpan.FromSeconds(8), cancellationToken);
        return System.Text.Encoding.UTF8.GetString(buffer, 0, got.Count);
    }

    private async Task<(int Status, string Body)> GetAsync(Uri address, CancellationToken cancellationToken)
    {
        try
        {
            using var answer = await _http.GetAsync(address, cancellationToken);
            return ((int)answer.StatusCode, await answer.Content.ReadAsStringAsync(cancellationToken));
        }
        catch (HttpRequestException ex)
        {
            return (0, ex.Message);
        }
    }

    private static async Task<bool> WaitAsync(Func<Task<bool>> condition, int seconds)
    {
        for (var clock = Stopwatch.StartNew(); clock.Elapsed < TimeSpan.FromSeconds(seconds);)
        {
            if (await condition())
            {
                return true;
            }

            await Task.Delay(200);
        }

        return false;
    }

    private async Task<ProjectId> AddAsync(string name, CancellationToken cancellationToken, params (string File, string Text)[] files)
    {
        var folder = Path.Combine(_paths.DataDirectory, "sites", name);
        Directory.CreateDirectory(folder);

        foreach (var (file, text) in files.Prepend(("package.json", """{ "name": "app", "version": "1.0.0", "private": true }""")))
        {
            await File.WriteAllTextAsync(Path.Combine(folder, file), text, cancellationToken);
        }

        var projects = _services.GetRequiredService<IProjectOperations>();
        var kind = await projects.IdentifyTypeAsync(folder, cancellationToken);
        var project = (await projects.RegisterAsync(new ProjectRegistrationRequest { Name = name, Location = folder, Type = kind.Type!.Value }, cancellationToken)).Value!;
        var given = await Setup.SetUpAsync(project.Id, cancellationToken);
        Require(given.IsSuccess || _report.Check($"{name}: is given what it runs on", false, Describe(given.Problems)));

        return project.Id;
    }

    private async Task CheckAsync(string name, ProjectId project, string version, CancellationToken cancellationToken)
    {
        var node = await TypeAsync(project, "node -v", cancellationToken);
        var npm = await TypeAsync(project, "npm version --json", cancellationToken);
        var shown = await Setup.RuntimesAsync(project, cancellationToken);
        _report.Check(name, node == $"v{version}" && npm.Contains($"\"node\": \"{version}\"", StringComparison.Ordinal) && shown is [{ Version: { } now }] && now == version, $"{node}, npm on it {npm.Contains(version, StringComparison.Ordinal)}, shown {shown.FirstOrDefault()?.Version}");
    }
}
