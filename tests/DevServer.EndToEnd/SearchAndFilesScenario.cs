using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Text.Json;
using DevServer.Core.Abstractions;
using DevServer.Core.Modules.ServiceManager;
using Microsoft.Extensions.DependencyInjection;

namespace DevServer.EndToEnd;

/// <summary>A site searches, keeps files as on Amazon S3, and WordPress is made from the command line (CR-81).</summary>
internal sealed class SearchAndFilesScenario(RunPaths paths, ProcessGroup processes, Report report)
    : Scenario(paths, processes, report)
{
    private const string Page =
        """
        <?php
        function ask($method, $url, $body = null, $options = []) {
            $curl = curl_init($url);
            curl_setopt_array($curl, $options + [CURLOPT_CUSTOMREQUEST => $method, CURLOPT_RETURNTRANSFER => true, CURLOPT_TIMEOUT => 30]);
            if ($body !== null) { curl_setopt($curl, CURLOPT_POSTFIELDS, $body); }
            $text = curl_exec($curl);
            return [curl_getinfo($curl, CURLINFO_RESPONSE_CODE), $text === false ? curl_error($curl) : $text];
        }
        $search = 'http://127.0.0.1:' . (int) $_GET['search'];
        $files = 'http://127.0.0.1:' . (int) $_GET['files'] . '/uploads';
        $json = [CURLOPT_HTTPHEADER => ['Content-Type: application/json', 'Authorization: Bearer SEARCH-KEY']];
        $key = [CURLOPT_AWS_SIGV4 => 'aws:amz:us-east-1:s3', CURLOPT_USERPWD => 'devserver:devserver'];
        $wrong = [CURLOPT_AWS_SIGV4 => 'aws:amz:us-east-1:s3', CURLOPT_USERPWD => 'devserver:other-secret'];
        if (isset($_GET['write'])) {
            $task = json_decode(ask('POST', "$search/indexes/shop/documents", json_encode([['id' => 1, 'name' => 'keyboard'], ['id' => 2, 'name' => 'لوحة مفاتيح']]), $json)[1]);
            for ($i = 0; $i < 100 && !in_array($state = json_decode(ask('GET', "$search/tasks/$task->taskUid", null, $json)[1])->status, ['succeeded', 'failed']); $i++) { usleep(100000); }
            $made = ask('PUT', $files, '', $key)[0];
            $put = ask('PUT', "$files/%D8%B5%D9%88%D8%B1%D8%A9.txt", str_repeat('مرحبا', 1000), $key)[0];
        }
        $found = fn ($word) => json_decode(ask('POST', "$search/indexes/shop/search", json_encode(['q' => $word]), $json)[1])->hits[0]->id ?? null;
        [$code, $text] = ask('GET', "$files/%D8%B5%D9%88%D8%B1%D8%A9.txt", null, $key);
        echo json_encode(['typo' => $found('keybord'), 'arabic' => $found('مفاتيح'), 'file' => $code, 'same' => $text === str_repeat('مرحبا', 1000),
            'stranger' => ask('GET', "$search/indexes/shop/documents", null, [CURLOPT_HTTPHEADER => ['Origin: https://somebody.example']])[0],
            'nobody' => ask('GET', "$files/%D8%B5%D9%88%D8%B1%D8%A9.txt")[0], 'wrong' => ask('GET', $files, null, $wrong)[0],
            'write' => [$state ?? '', $made ?? '', $put ?? '']]);
        """;

    public override async Task ExecuteAsync(CancellationToken cancellationToken)
    {
        await LoadAsync(cancellationToken);

        var ports = FreePorts(6).Select(port => port.ToString()).ToArray();
        var search = await InstallAsync("meilisearch", cancellationToken, changed: Port(ports[0]));
        var files = await InstallAsync("rustfs", cancellationToken, changed: new Dictionary<string, string> { ["port"] = ports[1], ["filesPort"] = ports[2] });
        var php = await InstallAsync("php", cancellationToken, "8.5.9", Port(ports[3]));
        var folder = Path.Combine(_paths.DataDirectory, "my site");
        Directory.CreateDirectory(folder);
        var key = search.ConfigurationValues["key"];
        _report.Check("the search has a key of its own", key.Length == 32 && key.All(char.IsAsciiLetterOrDigit), $"{key.Length} letters");
        await File.WriteAllTextAsync(Path.Combine(folder, "index.php"), Page.Replace("SEARCH-KEY", key, StringComparison.Ordinal), cancellationToken);
        var nginx = await InstallAsync("nginx", cancellationToken, changed: new Dictionary<string, string>
        {
            ["port"] = ports[4], ["documentRoot"] = folder, ["runtimeAddress"] = $"127.0.0.1:{ports[3]}",
        });

        foreach (var subject in new[] { search, files, php, nginx })
        {
            await StartAsync(subject, cancellationToken);
        }

        var open = IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners()
            .Where(listener => ports[..3].Contains(listener.Port.ToString())).ToList();
        _report.Check("they listen on this computer only", open.Count == 3 && open.All(listener => IPAddress.IsLoopback(listener.Address)), string.Join(", ", open));

        var address = $"http://127.0.0.1:{ports[4]}/?search={ports[0]}&files={ports[2]}";
        await CheckAsync("a page searches and keeps a file", $"{address}&write=1", cancellationToken);

        await CheckPageAsync("the search page opens", $"http://127.0.0.1:{ports[0]}/", cancellationToken);
        await CheckPageAsync("the page of the file store opens", $"http://127.0.0.1:{ports[1]}/rustfs/console/", cancellationToken);

        foreach (var subject in new[] { search, files })
        {
            var clock = Stopwatch.StartNew();
            await _control.StopAsync(subject, cancellationToken);
            _report.Note($"{subject.Installation.PackageId.Value} stopped in {Seconds(clock)}");
            await StartAsync(subject, cancellationToken);
        }

        await CheckAsync("everything is there after a stop and a start", address, cancellationToken);

        foreach (var subject in new[] { search, files })
        {
            using var process = Running(subject);
            _report.Note($"{process.ProcessName} uses {process.WorkingSet64 / 1024 / 1024} MB");
            process.Kill();
            await process.WaitForExitAsync(cancellationToken);
            await _control.StopAsync(subject, cancellationToken);
            await StartAsync(subject, cancellationToken);
        }

        await CheckAsync("and after a crash", address, cancellationToken);
        await CheckWordPressAsync(php, ports[5], cancellationToken);
    }

    /// <summary>WordPress from nothing with <c>wp</c> alone, as in a terminal.</summary>
    private async Task CheckWordPressAsync(ServiceSubject php, string port, CancellationToken cancellationToken)
    {
        var tool = await InstallAsync("wp-cli", cancellationToken, hasService: false);
        var database = await InstallAsync("mariadb", cancellationToken, changed: Port(port));
        await StartAsync(database, cancellationToken);

        var folder = Path.Combine(_paths.DataDirectory, "مدونة wp");
        Directory.CreateDirectory(folder);
        var path = string.Join(';', tool.Installation.InstallRoot, php.Installation.InstallRoot, Path.Combine(database.Installation.InstallRoot, "bin"), Environment.SystemDirectory);

        await WpAsync("wp runs", "WP-CLI 3", "--version");
        await WpAsync("wp brings WordPress", "Success", "core", "download");
        await WpAsync("wp writes its settings", "Success", "config", "create", "--dbname=blog", "--dbuser=root", $"--dbhost=127.0.0.1:{port}", "--skip-check");

        // WP-CLI 3.0.1 cannot start a database client whose path has a space in it. Its makers have mended that for the next one.
        if (path.Contains(' ', StringComparison.Ordinal))
        {
            var databases = _services.GetRequiredService<IDatabases>();
            var server = await databases.ServerAsync(database.Installation.PackageId, database.Installation.Version, cancellationToken);
            Require((await databases.CreateAsync(server!, "blog", cancellationToken)).IsSuccess);
            _report.Note("wp db is not tried: use --root with a folder without a space");
        }
        else
        {
            await WpAsync("wp makes its database", "Success", "db", "create");
        }

        await WpAsync("wp installs it", "Success", "core", "install", "--url=http://blog.localhost", "--title=مدونة", "--admin_user=tester", "--admin_password=e2e-only-Passw0rd!", "--admin_email=tester@example.test", "--skip-email");
        await WpAsync("wp reads what it wrote", "مدونة", "option", "get", "blogname");

        async Task WpAsync(string name, string expected, params string[] arguments)
        {
            var clock = Stopwatch.StartNew();
            var start = new ProcessStartInfo(Path.Combine(tool.Installation.InstallRoot, "wp.bat"), arguments)
            {
                WorkingDirectory = folder, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true,
                StandardOutputEncoding = System.Text.Encoding.UTF8, StandardErrorEncoding = System.Text.Encoding.UTF8,
            };
            start.Environment["PATH"] = path;
            start.Environment.TryAdd("WP_CLI_CACHE_DIR", Path.Combine(_paths.DataDirectory, "wp cache"));
            using var process = Process.Start(start)!;
            var output = process.StandardOutput.ReadToEndAsync(cancellationToken);
            var problems = process.StandardError.ReadToEndAsync(cancellationToken);
            await process.WaitForExitAsync(cancellationToken);
            var said = $"{await output}{await problems}".Trim();
            Require(_report.Check(name, process.ExitCode == 0 && said.Contains(expected, StringComparison.Ordinal), $"{Seconds(clock)} {said[..Math.Min(said.Length, 400)]}"));
        }
    }

    private async Task CheckAsync(string name, string address, CancellationToken cancellationToken)
    {
        var body = await _http.GetStringAsync(new Uri(address), cancellationToken);
        var right = false;

        try
        {
            var page = JsonDocument.Parse(body).RootElement;
            right = page.GetProperty("typo").GetInt32() == 1 && page.GetProperty("arabic").GetInt32() == 2 &&
                page.GetProperty("file").GetInt32() == 200 && page.GetProperty("same").GetBoolean() &&
                page.GetProperty("stranger").GetInt32() == 401 && page.GetProperty("nobody").GetInt32() == 403 && page.GetProperty("wrong").GetInt32() == 403;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or KeyNotFoundException)
        {
        }

        Require(_report.Check(name, right, body[..Math.Min(body.Length, 500)]));
    }

    private async Task CheckPageAsync(string name, string address, CancellationToken cancellationToken)
    {
        using var answer = await _http.GetAsync(new Uri(address), cancellationToken);
        var body = await answer.Content.ReadAsStringAsync(cancellationToken);
        _report.Check(name, answer.IsSuccessStatusCode && body.Contains("<html", StringComparison.OrdinalIgnoreCase), $"{(int)answer.StatusCode} {answer.RequestMessage?.RequestUri} {body.Length}");
    }

    private async Task StartAsync(ServiceSubject subject, CancellationToken cancellationToken)
    {
        var clock = Stopwatch.StartNew();
        var started = await _control.StartAsync(new ServiceStartRequest { Subject = subject, RequestedBy = ServiceRequester.Person }, cancellationToken);
        Require(_report.Check($"{subject.Installation.PackageId.Value} {subject.Installation.Version}: start", started.IsRunning && started.Problems.Count == 0, $"{Seconds(clock)} {Describe(started.Problems)}"));
    }

    /// <summary>The server's own process. Only one of this run, never one the user has open.</summary>
    private static Process Running(ServiceSubject subject) => Process.GetProcessesByName(subject.Installation.PackageId.Value)
        .First(process => process.MainModule!.FileName.StartsWith(subject.Installation.InstallRoot, StringComparison.OrdinalIgnoreCase));

    private static Dictionary<string, string> Port(string port) => new() { ["port"] = port };
}
