using System.Diagnostics;
using System.Net;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.EnvironmentManager;
using DevServer.Core.Modules.ProjectManager;
using DevServer.Core.Modules.ServiceManager;
using DevServer.Core.Results;
using Microsoft.Extensions.DependencyInjection;

namespace DevServer.EndToEnd;

/// <summary>
/// Three projects at their own addresses: two PHP versions behind one nginx, and one project
/// behind Apache (CR-53).
/// </summary>
internal sealed class SitesScenario(RunPaths paths, ProcessGroup processes, Report report)
    : Scenario(paths, processes, report)
{
    private const string OlderBranch = "8.3.";

    /// <summary>Says which project and which PHP answered, and what was asked for.</summary>
    private const string Page =
        """
        <?php
        if (isset($_GET['sleep'])) { sleep((int) $_GET['sleep']); }
        echo json_encode([
            'project' => '{NAME}',
            'php' => PHP_VERSION,
            'path' => $_SERVER['REQUEST_URI'],
            'uploaded' => $_FILES['file']['size'] ?? 0,
            'authorization' => $_SERVER['HTTP_AUTHORIZATION'] ?? '',
            'https' => $_SERVER['HTTPS'] ?? '',
        ]);
        """;

    /// <summary>What WordPress writes for its page addresses.</summary>
    private const string Rewrite =
        """
        RewriteEngine On
        RewriteBase /
        RewriteRule ^index\.php$ - [L]
        RewriteCond %{REQUEST_FILENAME} !-f
        RewriteCond %{REQUEST_FILENAME} !-d
        RewriteRule . /index.php [L]
        """;

    private IProjectOperations Projects => _services.GetRequiredService<IProjectOperations>();

    private IProjectSites Sites => _services.GetRequiredService<IProjectSites>();

    public override async Task ExecuteAsync(CancellationToken cancellationToken)
    {
        await LoadAsync(cancellationToken);

        var defaultFolder = Write(Path.Combine(_paths.DataDirectory, "default"), "index.php", "default");
        var ports = FreePorts(4).Select(port => port.ToString()).ToArray();

        // The browser's own ports when nothing here uses them, since those are what a user gets.
        var probe = _services.GetRequiredService<IPortProbe>();

        if (!await probe.IsInUseAsync(80, cancellationToken) && !await probe.IsInUseAsync(443, cancellationToken))
        {
            ports[2] = "80";
        }

        Dictionary<string, string> Server(string port) => new()
        {
            ["port"] = port,
            ["documentRoot"] = defaultFolder,
            ["runtimeAddress"] = $"127.0.0.1:{ports[0]}",
        };

        var newer = await InstallAsync("php", cancellationToken, changed: new Dictionary<string, string> { ["port"] = ports[0] });
        var older = await InstallAsync("php", cancellationToken, OlderBranch, new Dictionary<string, string> { ["port"] = ports[1] });
        var nginx = await InstallAsync("nginx", cancellationToken, changed: Server(ports[2]));
        var apache = await InstallAsync("apache", cancellationToken, changed: Server(ports[3]));

        await InstallAsync("composer", cancellationToken, hasService: false);

        // The shapes of a Laravel and a WordPress project, and a name no address can hold.
        var work = Path.Combine(_paths.DataDirectory, "my projects");
        var shop = Path.Combine(work, "shop");
        Write(Path.Combine(shop, "public"), "index.php", "shop");
        File.WriteAllText(Path.Combine(shop, ".env"), "SECRET=1");
        File.WriteAllText(Path.Combine(shop, "artisan"), "#!/usr/bin/env php");
        File.WriteAllText(Path.Combine(shop, "composer.json"), """{ "require": { "laravel/framework": "^13.0" } }""");
        var arabic = Write(Path.Combine(work, "متجر"), "index.php", "arabic");
        var blog = Write(Path.Combine(work, "blog"), "index.php", "blog");
        File.WriteAllText(Path.Combine(blog, ".htaccess"), Rewrite);
        Directory.CreateDirectory(Path.Combine(blog, ".git"));
        File.WriteAllText(Path.Combine(blog, ".git", "config"), "SECRET=1");

        // The way the application does it: the folder says what it is, and nobody makes an environment.
        var shopId = await RegisterAsRecognisedAsync("Shop", shop, "Laravel", cancellationToken);
        var given = await _services.GetRequiredService<IProjectEnvironmentSetup>().SetUpAsync(shopId, cancellationToken);
        var expected = $"PHP {newer.Installation.Version}, nginx {nginx.Installation.Version}";
        Require(_report.Check(
            "Shop is given an environment by itself, with the newest PHP",
            given.Value?.EnvironmentName == expected,
            given.Value?.EnvironmentName ?? Describe(given.Problems)));

        var nginxOlder = await EnvironmentAsync("nginx, older PHP", cancellationToken, older, nginx);
        var apacheOlder = await EnvironmentAsync("Apache, older PHP", cancellationToken, older, apache);

        var arabicId = await RegisterAsync("متجر", arabic, nginxOlder, cancellationToken);
        var blogId = await RegisterAsync("My Blog", blog, apacheOlder, cancellationToken);

        var addresses = await Sites.AddressesAsync(cancellationToken);
        _report.Check(
            "every project has an address",
            addresses.Count == 3 &&
                addresses[shopId].Host == "shop.localhost" &&
                addresses[blogId].Host == "my-blog.localhost" &&
                addresses[arabicId].Host.StartsWith("site-", StringComparison.Ordinal),
            string.Join(", ", addresses.Values));

        await StartAsync("Shop", shopId, cancellationToken);
        await StartAsync("the Arabic project, while Shop runs", arabicId, cancellationToken);
        await StartAsync("My Blog", blogId, cancellationToken);

        var newerVersion = newer.Installation.Version;
        var olderVersion = older.Installation.Version;

        await CheckAsync("Shop answers from its public folder on the newer PHP", addresses[shopId], "shop", newerVersion, cancellationToken);
        await CheckAsync("the Arabic project answers on the older PHP, same nginx", addresses[arabicId], "arabic", olderVersion, cancellationToken);
        await CheckAsync("My Blog answers through Apache", addresses[blogId], "blog", olderVersion, cancellationToken);

        await CheckSharedServicesAsync(shopId, arabicId, blogId, addresses, (nginx, apache, newer, older), cancellationToken);

        await CheckAsync("page address, nginx", new Uri(addresses[shopId], "products/5?color=red"), "shop", newerVersion, cancellationToken, "/products/5?color=red");
        await CheckAsync("page address, Apache with .htaccess", new Uri(addresses[blogId], "2026/hello/?a=1"), "blog", olderVersion, cancellationToken, "/2026/hello/?a=1");

        await CheckAsync("the folder chosen at install still answers, nginx", new Uri($"http://localhost:{ports[2]}/"), "default", newerVersion, cancellationToken);
        await CheckAsync("the folder chosen at install still answers, Apache", new Uri($"http://localhost:{ports[3]}/"), "default", newerVersion, cancellationToken);

        await CheckHiddenAsync(new Uri(addresses[shopId], ".env"), cancellationToken);
        await CheckHiddenAsync(new Uri(addresses[blogId], ".htaccess"), cancellationToken);
        await CheckHiddenAsync(new Uri(addresses[blogId], ".git/config"), cancellationToken);

        await CheckUploadAsync("nginx", addresses[shopId], cancellationToken);
        await CheckUploadAsync("Apache", addresses[blogId], cancellationToken);
        await CheckSlowPageAsync(addresses[shopId], cancellationToken);
        await CheckResolvesAsync(addresses[shopId], cancellationToken);

        await CheckTerminalAsync("Shop's terminal", shopId, newerVersion, cancellationToken);
        await CheckTerminalAsync("the Arabic project's terminal", arabicId, olderVersion, cancellationToken);

        // Another PHP version for one project, and nothing else.
        var moved = await _services.GetRequiredService<IProjectEnvironmentSetup>().UseRuntimeAsync(shopId, olderVersion, cancellationToken);
        Require(_report.Check("Shop is moved to the older PHP", moved.IsSuccess, moved.Value?.EnvironmentName ?? Describe(moved.Problems)));
        await StartAsync("Shop after changing its PHP version", shopId, cancellationToken);
        await CheckAsync("Shop now runs on the older PHP", addresses[shopId], "shop", olderVersion, cancellationToken);
        await CheckAsync("the Arabic project is unaffected", addresses[arabicId], "arabic", olderVersion, cancellationToken);

        await CheckShortNamesAsync(shopId, blogId, addresses, cancellationToken);
        await CheckHttpsAsync(shopId, blogId, olderVersion, cancellationToken);

        // Workers share one OPcache, and Windows may place it where a worker cannot. Once is not proof.
        for (var round = 1; round <= 5; round++)
        {
            var restarted = await _control.RestartAsync(
                new ServiceStartRequest { Subject = older, RequestedBy = ServiceRequester.Person }, cancellationToken);

            var answers = await Task.WhenAll(Enumerable.Range(0, 24).Select(_ => TryGetAsync(addresses[arabicId], cancellationToken)));
            _report.Check(
                $"PHP restart {round} of 5, 24 requests at once",
                restarted.IsRunning && answers.All(answer => answer.Status == HttpStatusCode.OK),
                $"{restarted.State}, {answers.Count(answer => answer.Status == HttpStatusCode.OK)} answered");
        }

        foreach (var subject in new[] { nginx, apache, newer, older })
        {
            var stopped = await _control.StopAsync(subject, cancellationToken);
            _report.Check($"stop: {subject.Installation.PackageId.Value} {subject.Installation.Version}", !stopped.IsRunning, $"{stopped.State} {Describe(stopped.Problems)}");
        }
    }

    /// <summary>
    /// Both web servers answer to name.test as well (CR-70). Windows is not told, because that needs
    /// a person to agree, so the name is given with the request.
    /// </summary>
    private async Task CheckShortNamesAsync(
        ProjectId shop,
        ProjectId blog,
        IReadOnlyDictionary<ProjectId, Uri> addresses,
        CancellationToken cancellationToken)
    {
        var settings = _services.GetRequiredService<IApplicationSettingsService>();
        await settings.UpdateAsync(current => current with { ShortSiteNames = true }, cancellationToken);

        foreach (var (id, name, project) in new[] { (shop, "shop.test", "shop"), (blog, "my-blog.test", "blog") })
        {
            var started = await Projects.StartAsync(id, cancellationToken);
            using var request = new HttpRequestMessage(HttpMethod.Get, new UriBuilder(addresses[id]) { Host = "127.0.0.1" }.Uri);
            request.Headers.Host = name;
            using var answer = await _http.SendAsync(request, cancellationToken);
            var body = await answer.Content.ReadAsStringAsync(cancellationToken);
            _report.Check($"{project} answers to {name} too", started.IsSuccess && body.Contains($"\"project\":\"{project}\"", StringComparison.Ordinal), $"{(int)answer.StatusCode} {Describe(started.Problems)}");
        }

        _report.Check("an address Windows does not know is not offered",
            (await Sites.AddressesAsync(cancellationToken)).Values.All(address => address.Host.EndsWith(".localhost", StringComparison.Ordinal)));
    }

    /// <summary>Stopping one Project leaves what the others need, and the last one leaves nothing (CR-48).</summary>
    private async Task CheckSharedServicesAsync(
        ProjectId shop,
        ProjectId arabic,
        ProjectId blog,
        IReadOnlyDictionary<ProjectId, Uri> addresses,
        (ServiceSubject Nginx, ServiceSubject Apache, ServiceSubject Newer, ServiceSubject Older) services,
        CancellationToken cancellationToken)
    {
        async Task StopAsync(string name, ProjectId id, bool nginx, bool apache, bool newer, bool older)
        {
            var result = await Projects.StopAsync(id, cancellationToken);
            var running = new List<bool>();

            foreach (var subject in new[] { services.Nginx, services.Apache, services.Newer, services.Older })
            {
                running.Add((await _control.StatusAsync(subject, cancellationToken)).IsRunning);
            }

            var kept = result.Problems.FirstOrDefault(problem => problem.Code == ProblemCodes.ProjectServicesKept);
            _report.Check(
                name,
                result.IsSuccess && running.SequenceEqual([nginx, apache, newer, older]) && kept is not null == (nginx || apache || newer || older),
                $"nginx, Apache, newer PHP, older PHP: {string.Join(", ", running)}. Kept for {kept?.Component}: {kept?.Detail}");
        }

        await StopAsync("stopping My Blog stops Apache and keeps the PHP it shared", blog, nginx: true, apache: false, newer: true, older: true);
        await CheckAsync("the Arabic project still answers", addresses[arabic], "arabic", services.Older.Installation.Version, cancellationToken);

        await StopAsync("stopping Shop stops its PHP and keeps nginx", shop, nginx: true, apache: false, newer: false, older: true);
        await CheckAsync("the Arabic project answers after Shop stopped", addresses[arabic], "arabic", services.Older.Installation.Version, cancellationToken);

        await StopAsync("stopping the last project stops everything", arabic, nginx: false, apache: false, newer: false, older: false);

        await StartAsync("Shop again", shop, cancellationToken);
        await StartAsync("the Arabic project again", arabic, cancellationToken);
        await StartAsync("My Blog again", blog, cancellationToken);
    }

    /// <summary>What typing <c>php</c> and <c>composer</c> finds in a Project's folder.</summary>
    private async Task CheckTerminalAsync(string name, ProjectId project, string version, CancellationToken cancellationToken)
    {
        var tools = (await _services.GetRequiredService<IProjectTools>().ForAsync(project, cancellationToken)).Value!;

        async Task<string> TypeAsync(string command)
        {
            var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"))
            {
                Arguments = $"/D /C {command}",
                WorkingDirectory = tools.Location,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                RedirectStandardInput = true,
            };

            start.Environment["PATH"] = string.Join(
                Path.PathSeparator, tools.Tools.Select(tool => tool.Directory).Append(Environment.GetEnvironmentVariable("PATH")));

            using var process = Process.Start(start)!;
            process.StandardInput.Close();
            var error = process.StandardError.ReadToEndAsync(cancellationToken);
            var output = await process.StandardOutput.ReadToEndAsync(cancellationToken);
            await process.WaitForExitAsync(cancellationToken);
            return (output + await error).Trim();
        }

        var php = await TypeAsync("php -r \"echo PHP_VERSION;\"");
        _report.Check($"{name} runs its own PHP", php == version, php);

        var composer = await TypeAsync("composer --version --no-ansi --no-interaction");
        _report.Check(
            $"{name} runs Composer on that PHP",
            composer.Contains("Composer version", StringComparison.Ordinal) && composer.Contains($"PHP version {version}", StringComparison.Ordinal),
            composer.ReplaceLineEndings(" "));
    }

    public override async Task CleanUpAsync()
    {
        // The authority's key is in Windows' key store, outside the folder this run deletes.
        await _services.GetRequiredService<ILocalHttps>().TurnOffAsync();
        await base.CleanUpAsync();
    }

    private async Task CheckHttpsAsync(ProjectId shop, ProjectId blog, string version, CancellationToken cancellationToken)
    {
        var https = _services.GetRequiredService<ILocalHttps>();
        var on = await https.TurnOnAsync(cancellationToken);
        Require(_report.Check("HTTPS: turned on", on.IsSuccess && https.IsOn, Describe(on.Problems)));

        await StartAsync("Shop with HTTPS", shop, cancellationToken);
        await StartAsync("My Blog with HTTPS", blog, cancellationToken);
        var addresses = await Sites.AddressesAsync(cancellationToken);

        // Trusts this run's authority and nothing else, so an answer proves the whole chain.
        using var authority = X509CertificateLoader.LoadCertificateFromFile(Path.Combine(_paths.DataDirectory, "https", "authority.cer"));
        using var trusting = new HttpClient(new SocketsHttpHandler
        {
            SslOptions =
            {
                CertificateChainPolicy = new X509ChainPolicy
                {
                    TrustMode = X509ChainTrustMode.CustomRootTrust,
                    RevocationMode = X509RevocationMode.NoCheck,
                    CustomTrustStore = { authority },
                },
            },
        });

        foreach (var (name, project, id) in new[] { ("nginx", "shop", shop), ("Apache", "blog", blog) })
        {
            string detail;
            var passed = false;

            try
            {
                var answer = Parse(await trusting.GetStringAsync(new Uri(addresses[id], "page/1"), cancellationToken));
                detail = $"{addresses[id]} {answer}";
                passed = addresses[id].Scheme == Uri.UriSchemeHttps &&
                    answer?.GetProperty("project").GetString() == project &&
                    answer?.GetProperty("php").GetString() == version &&
                    answer?.GetProperty("https").GetString() == "on";
            }
            catch (HttpRequestException ex)
            {
                detail = $"{addresses[id]} {ex.Message}";
            }

            _report.Check($"HTTPS: a trusted answer through {name}, and PHP knows it is HTTPS", passed, detail);

            var stranger = await TryGetAsync(addresses[id], cancellationToken);
            _report.Check($"HTTPS: {name} is refused where the authority is not trusted", stranger.Status == 0, stranger.Body);

            var plain = new UriBuilder(addresses[id]) { Scheme = "http", Port = addresses[id].Port - 363 }.Uri;
            await CheckAsync($"HTTPS: the http address still answers, {name}", plain, project, version, cancellationToken);
        }

        var off = await https.TurnOffAsync(cancellationToken: cancellationToken);
        await StartAsync("Shop after turning HTTPS off", shop, cancellationToken);
        addresses = await Sites.AddressesAsync(cancellationToken);
        _report.Check("HTTPS: turned off again", off.IsSuccess && addresses[shop].Scheme == Uri.UriSchemeHttp, addresses[shop].ToString());
        await CheckAsync("Shop answers without HTTPS", addresses[shop], "shop", version, cancellationToken);
    }

    private static string Write(string folder, string file, string name)
    {
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, file), Page.Replace("{NAME}", name));
        return folder;
    }

    private async Task<EnvironmentId> EnvironmentAsync(string name, CancellationToken cancellationToken, params ServiceSubject[] supplies)
    {
        var created = await _services.GetRequiredService<IEnvironmentOperations>().CreateAsync(
            new CreateEnvironmentRequest
            {
                Name = name,
                Supplies = [.. supplies.Select(subject => new SuppliedPackage
                {
                    PackageId = subject.Installation.PackageId,
                    Version = subject.Installation.Version,
                })],
            },
            cancellationToken);

        Require(created.IsSuccess || _report.Check($"environment: {name}", false, Describe(created.Problems)));
        return created.Value!.Id;
    }

    private async Task<ProjectId> RegisterAsync(string name, string location, EnvironmentId environment, CancellationToken cancellationToken)
    {
        var registered = await Projects.RegisterAsync(
            new ProjectRegistrationRequest
            {
                Name = name,
                Location = location,
                Type = ProjectType.TryCreate("php", out var type) ? type.Value : default,
            },
            cancellationToken);

        Require(registered.IsSuccess || _report.Check($"register: {name}", false, Describe(registered.Problems)));
        await AssignAsync(registered.Value!.Id, environment, cancellationToken);
        return registered.Value.Id;
    }

    private async Task<ProjectId> RegisterAsRecognisedAsync(string name, string location, string kind, CancellationToken cancellationToken)
    {
        var recognised = await Projects.IdentifyTypeAsync(location, cancellationToken);
        Require(_report.Check($"{name} is recognised as {kind}", recognised.TypeName == kind, recognised.TypeName ?? "not recognised"));

        var registered = await Projects.RegisterAsync(
            new ProjectRegistrationRequest { Name = name, Location = location, Type = recognised.Type!.Value }, cancellationToken);

        Require(registered.IsSuccess || _report.Check($"register: {name}", false, Describe(registered.Problems)));
        return registered.Value!.Id;
    }

    private async Task AssignAsync(ProjectId project, EnvironmentId environment, CancellationToken cancellationToken)
    {
        var assigned = await Projects.AssignEnvironmentAsync(project, environment, cancellationToken);
        Require(assigned.IsSuccess || _report.Check("assign an environment", false, Describe(assigned.Problems)));
    }

    private async Task StartAsync(string name, ProjectId project, CancellationToken cancellationToken)
    {
        var clock = Stopwatch.StartNew();
        var started = await Projects.StartAsync(project, cancellationToken);
        Require(_report.Check($"start: {name}", started.IsSuccess && started.Problems.Count == 0, $"{Seconds(clock)} {Describe(started.Problems)}"));
    }

    private async Task CheckAsync(
        string name, Uri address, string project, string version, CancellationToken cancellationToken, string? path = null)
    {
        var (status, body) = await TryGetAsync(address, cancellationToken);
        var answer = Parse(body);

        _report.Check(
            name,
            status == HttpStatusCode.OK && answer?.GetProperty("project").GetString() == project &&
                answer?.GetProperty("php").GetString() == version &&
                (path is null || answer?.GetProperty("path").GetString() == path),
            $"{address} {(int)status} {body[..Math.Min(body.Length, 200)]}");
    }

    private async Task CheckHiddenAsync(Uri address, CancellationToken cancellationToken)
    {
        var (status, body) = await TryGetAsync(address, cancellationToken);

        _report.Check(
            $"{address.AbsolutePath} is not given out",
            status is HttpStatusCode.Forbidden or HttpStatusCode.NotFound && !body.Contains("SECRET", StringComparison.Ordinal),
            $"{(int)status}");
    }

    private async Task CheckUploadAsync(string server, Uri address, CancellationToken cancellationToken)
    {
        const int size = 20_000_000;
        using var form = new MultipartFormDataContent { { new ByteArrayContent(new byte[size]), "file", "photo.bin" } };
        using var request = new HttpRequestMessage(HttpMethod.Post, address) { Content = form };
        request.Headers.Authorization = new("Basic", "dGVzdA==");
        using var response = await _http.SendAsync(request, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        var answer = Parse(body);

        _report.Check(
            $"a 20 MB upload and a sign-in header reach PHP, {server}",
            answer?.GetProperty("uploaded").GetInt32() == size && answer?.GetProperty("authorization").GetString() == "Basic dGVzdA==",
            $"{(int)response.StatusCode} {body[..Math.Min(body.Length, 200)]}");
    }

    private async Task CheckSlowPageAsync(Uri address, CancellationToken cancellationToken)
    {
        var slow = Enumerable.Range(0, 3).Select(_ => TryGetAsync(new Uri(address, "?sleep=4"), cancellationToken)).ToArray();
        await Task.Delay(500, cancellationToken);

        var clock = Stopwatch.StartNew();
        var quick = await TryGetAsync(address, cancellationToken);
        var waited = clock.Elapsed;
        await Task.WhenAll(slow);

        _report.Check(
            "a page answers while three slow ones run",
            quick.Status == HttpStatusCode.OK && waited < TimeSpan.FromSeconds(2),
            $"{waited.TotalMilliseconds:F0} ms");
    }

    /// <summary>Whether programs that are not browsers find the name. Reported and not required (CR-50).</summary>
    private async Task CheckResolvesAsync(Uri address, CancellationToken cancellationToken)
    {
        try
        {
            var found = await Dns.GetHostAddressesAsync(address.Host, cancellationToken);
            _report.Note($"{address.Host} resolves to {string.Join(", ", found.Select(ip => ip.ToString()))} for .NET");
        }
        catch (System.Net.Sockets.SocketException ex)
        {
            _report.Note($"{address.Host} does not resolve for .NET: {ex.Message}");
        }
    }

    private async Task<(HttpStatusCode Status, string Body)> TryGetAsync(Uri address, CancellationToken cancellationToken)
    {
        try
        {
            using var response = await _http.GetAsync(address, cancellationToken);
            return (response.StatusCode, await response.Content.ReadAsStringAsync(cancellationToken));
        }
        catch (HttpRequestException ex)
        {
            return (0, ex.Message);
        }
    }

    private static JsonElement? Parse(string body)
    {
        try
        {
            return JsonDocument.Parse(body).RootElement.Clone();
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
