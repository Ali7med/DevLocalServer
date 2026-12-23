using System.Diagnostics;
using System.Net;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.ProjectManager;
using DevServer.Core.Modules.ServiceManager;
using Microsoft.Extensions.DependencyInjection;

namespace DevServer.EndToEnd;

/// <summary>
/// A new Laravel and a new WordPress project from nothing, each with a database of its own (CR-65).
/// </summary>
internal sealed class NewProjectScenario(RunPaths paths, ProcessGroup processes, Report report, string database)
    : Scenario(paths, processes, report)
{
    private IProjectCreator Creator => _services.GetRequiredService<IProjectCreator>();

    private IProjectOperations Projects => _services.GetRequiredService<IProjectOperations>();

    private IDatabases Databases => _services.GetRequiredService<IDatabases>();

    private string Parent => Path.Combine(_paths.DataDirectory, "my sites");

    public override async Task ExecuteAsync(CancellationToken cancellationToken)
    {
        await LoadAsync(cancellationToken);

        var kinds = await Creator.KindsAsync(cancellationToken);
        Require(_report.Check("three kinds can be made", kinds.Count == 3, string.Join(", ", kinds.Select(kind => kind.Name))));

        var early = await CreateAsync("Too early", kinds[0].Type, cancellationToken);
        _report.Check(
            "without the packages it says which are needed, and makes nothing",
            early.Value is { Project: null, Missing.Count: > 1 } && !Directory.Exists(Parent),
            string.Join("; ", early.Value?.Missing.Select(group => string.Join(" or ", group)) ?? []));

        var ports = FreePorts(5).Select(port => port.ToString()).ToArray();
        var folder = Path.Combine(_paths.DataDirectory, "default");
        Directory.CreateDirectory(folder);

        await InstallAsync("php", cancellationToken, changed: Port(ports[0]));
        await InstallAsync("nginx", cancellationToken, changed: new Dictionary<string, string>
        {
            ["port"] = ports[1], ["documentRoot"] = folder, ["runtimeAddress"] = $"127.0.0.1:{ports[0]}",
        });
        var server = await InstallAsync(database, cancellationToken, changed: Port(ports[2]));
        await InstallAsync("composer", cancellationToken, hasService: false);
        await InstallAsync("mailpit", cancellationToken, changed: new Dictionary<string, string>
        {
            ["port"] = ports[3], ["mailPort"] = ports[4],
        });

        await CheckLaravelAsync(kinds.Single(kind => kind.Name == "Laravel").Type, server, ports[2], ports[4], cancellationToken);

        // WordPress knows MySQL and MariaDB only.
        if (database != "postgresql")
        {
            await CheckWordPressAsync(kinds.Single(kind => kind.Name == "WordPress").Type, server, cancellationToken);
        }

        await CheckTakenAwayAsync(kinds[0].Type, server, cancellationToken);

        foreach (var project in await Projects.ListAsync(cancellationToken))
        {
            await Projects.StopAsync(project.Id, cancellationToken);
        }
    }

    private async Task CheckLaravelAsync(
        ProjectType type,
        ServiceSubject server,
        string databasePort,
        string mailPort,
        CancellationToken cancellationToken)
    {
        // A name with a space, a sign and a quote: it goes into the folder, the database and the settings.
        var made = await MakeAsync("Ali's Shop & Co", type, cancellationToken);
        var folder = made.Project!.Location;

        _report.Check("its folder and its database have plain names",
            Path.GetFileName(folder) == "ali-s-shop-co" && made.Database == "ali_s_shop_co", $"{folder}, {made.Database}");

        var settings = await File.ReadAllLinesAsync(Path.Combine(folder, ".env"), cancellationToken);
        _report.Check("its settings name its database and Mailpit, and it has a key",
            settings.Contains($"DB_PORT={databasePort}") && settings.Contains("DB_DATABASE=ali_s_shop_co") &&
                settings.Contains($"MAIL_PORT={mailPort}") && settings.Contains("MAIL_MAILER=smtp") && settings.Any(line => line.StartsWith("APP_KEY=base64:", StringComparison.Ordinal)) &&
                settings.Contains("APP_NAME=\"Ali's Shop & Co\"") && settings.Count(line => line.StartsWith("DB_HOST=", StringComparison.Ordinal)) == 1,
            string.Join(" ", settings.Where(line => line.StartsWith("DB_", StringComparison.Ordinal) || line.StartsWith("APP_", StringComparison.Ordinal)).Where(line => !line.StartsWith("APP_KEY", StringComparison.Ordinal))));

        await CheckPageAsync("the new Laravel project", made.Project, "Laravel", cancellationToken);
        _report.Check("Laravel made its tables there", await HasContentAsync(server, made.Database!, "migrations", cancellationToken), made.Database!);
        await CheckDumpsAsync(made.Project, cancellationToken);
        await CheckVisitedAsync("a visitor of the shared Laravel project gets links that work", made.Project, "links", "/products", cancellationToken);
    }

    /// <summary>
    /// The project as somebody elsewhere opens it (CR-73): under a public name, and over https up to here.
    /// Its links have to lead there and not to a name only this computer knows.
    /// </summary>
    private async Task CheckVisitedAsync(string name, Project project, string path, string expected, CancellationToken cancellationToken)
    {
        const string Public = "e2e-quiet-river.trycloudflare.com";
        var names = _services.GetRequiredService<IPublicNames>();
        names.Set(project.Id, Public);
        await Projects.StartAsync(project.Id, cancellationToken);
        var origin = await _services.GetRequiredService<IProjectSites>().OriginAsync(project.Id, cancellationToken);
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(origin!, path));
        request.Headers.Host = Public;
        request.Headers.Add("X-Forwarded-Proto", "https");
        using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(60) };
        using var answer = await client.SendAsync(request, cancellationToken);
        var body = await answer.Content.ReadAsStringAsync(cancellationToken);
        _report.Check(name, answer.StatusCode == HttpStatusCode.OK && body.Contains($"https://{Public}{expected}", StringComparison.Ordinal),
            $"{(int)answer.StatusCode} {answer.Headers.Location} {string.Join(" ", System.Text.RegularExpressions.Regex.Matches(body, "https?://[a-z0-9.-]+").Select(match => match.Value).Distinct().Take(6))}");
        names.Remove(project.Id);
        await Projects.StartAsync(project.Id, cancellationToken);
    }

    /// <summary>
    /// What Laravel's own code shows: a function, a method that calls it from a library, and a view. Left
    /// on, so that WordPress is made and used with it too (CR-72).
    /// </summary>
    private async Task CheckDumpsAsync(Project project, CancellationToken cancellationToken)
    {
        var dumps = _services.GetRequiredService<IDumps>();
        await dumps.TurnOnAsync(cancellationToken);
        var routes = Path.Combine(project.Location, "routes", "web.php");
        var view = Path.Combine(project.Location, "resources", "views", "look.blade.php");
        await File.WriteAllTextAsync(view, "<p>the view</p>\n@dump($cities)\n", cancellationToken);
        await File.AppendAllTextAsync(routes,
            """

            Route::get('/look', function () {
                dump(new App\Models\User(['name' => 'علي']));
                collect(['Baghdad'])->dump();
                Illuminate\Support\Facades\DB::table('users')->where('id', 5)->dump();

                return view('look', ['cities' => ['Basra']]);
            });
            Route::get('/stop', fn () => dd(now()));
            Route::get('/links', fn () => url('/products'));
            """, cancellationToken);
        var lines = await File.ReadAllLinesAsync(routes, cancellationToken);
        var first = Array.FindIndex(lines, line => line.Contains("dump(new", StringComparison.Ordinal)) + 1;

        var address = (await _services.GetRequiredService<IProjectSites>().AddressesAsync(cancellationToken))[project.Id];
        var page = await _http.GetStringAsync(new Uri(address, "look"), cancellationToken);
        await Task.Delay(500, cancellationToken);
        var caught = dumps.Caught.Reverse().ToList();
        _report.Check("dump() in Laravel is caught, and the page stays as it is",
            page.Trim() == "<p>the view</p>" && caught.Count >= 4 &&
                caught[0].File == routes && caught[0].Line == first && caught[0].Values[0].Text.Contains("App\\Models\\User", StringComparison.Ordinal) && caught[0].Values[0].Text.Contains("علي", StringComparison.Ordinal) &&
                caught[1].File == routes && caught[1].Line == first + 1 && caught[1].Values[0].Text.Contains("Baghdad", StringComparison.Ordinal) &&
                caught[2].File == routes && caught[2].Line == first + 2 && caught[2].Values.Any(value => value.Text.Contains("select * from", StringComparison.Ordinal)) &&
                Path.GetFullPath(caught[^1].File) == view && caught[^1].Values[0].Text.Contains("Basra", StringComparison.Ordinal),
            $"{page.Trim()} {string.Join(" | ", caught.Select(one => $"{Path.GetFileName(one.File)}:{one.Line} {one.Values.FirstOrDefault()?.Text.ReplaceLineEndings(" ")[..Math.Min(60, one.Values[0].Text.ReplaceLineEndings(" ").Length)]}"))}");

        dumps.Clear();
        using var stopped = await _http.GetAsync(new Uri(address, "stop"), cancellationToken);
        await Task.Delay(300, cancellationToken);
        _report.Check("dd() in Laravel is caught and ends the page",
            dumps.Caught is [{ Ended: true }] && (await stopped.Content.ReadAsStringAsync(cancellationToken)).StartsWith("Stopped by dd()", StringComparison.Ordinal),
            $"{(int)stopped.StatusCode} {dumps.Caught.FirstOrDefault()?.Values[0].Text.ReplaceLineEndings(" ")}");
    }

    private async Task CheckWordPressAsync(ProjectType type, ServiceSubject server, CancellationToken cancellationToken)
    {
        var made = await MakeAsync("مدونتي", type, cancellationToken);
        var settings = await File.ReadAllTextAsync(Path.Combine(made.Project!.Location, "wp-config.php"), cancellationToken);

        _report.Check("an Arabic name keeps its folder, and the database gets a plain one",
            Path.GetFileName(made.Project.Location) == "مدونتي" && made.Database == "project", $"{made.Project.Location}, {made.Database}");
        _report.Check("its keys are its own", !settings.Contains("put your unique phrase here", StringComparison.Ordinal), "");

        await CheckPageAsync("the new WordPress site asks for its title", made.Project, "language", cancellationToken);

        // What the person does next in the browser.
        var address = (await _services.GetRequiredService<IProjectSites>().AddressesAsync(cancellationToken))[made.Project.Id];
        using var answer = await _http.PostAsync(
            new Uri(address, "wp-admin/install.php?step=2"),
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["weblog_title"] = "Test", ["user_name"] = "tester", ["admin_password"] = "e2e-only-Passw0rd!", ["admin_password2"] = "e2e-only-Passw0rd!",
                ["pw_weak"] = "1", ["admin_email"] = "tester@example.test", ["language"] = "",
            }),
            cancellationToken);
        await CheckPageAsync("the finished WordPress site", made.Project, "wp-content", cancellationToken);
        await CheckVisitedAsync("a visitor of the shared WordPress site gets links that work", made.Project, "", "/wp-", cancellationToken);
        await CheckPageAsync("and at home it is as before", made.Project, "wp-content", cancellationToken);
        _report.Check("WordPress made its tables there", await HasContentAsync(server, made.Database!, "wp_posts", cancellationToken), made.Database!);
    }

    /// <summary>Stopped in the middle, nothing of it stays.</summary>
    private async Task CheckTakenAwayAsync(ProjectType type, ServiceSubject server, CancellationToken cancellationToken)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var before = await DatabasesAsync(server, cancellationToken);
        var request = new NewProjectRequest { Name = "Unfinished", Parent = Parent, Type = type };
        var result = await Creator.CreateAsync(request, new StopAt(NewProjectStage.Finishing, stop), stop.Token);
        var after = await DatabasesAsync(server, cancellationToken);

        _report.Check("a project stopped in the middle leaves nothing",
            result.IsCancelled && !Directory.Exists(Path.Combine(Parent, "unfinished")) && before.SequenceEqual(after) &&
                (await Projects.ListAsync(cancellationToken)).All(project => project.Name != "Unfinished"),
            $"{result.Status}, databases: {string.Join(", ", after)}");

        var taken = await CreateAsync("Ali's Shop & Co", type, cancellationToken);
        _report.Check("a folder that is in use is refused and kept",
            taken.Problems.Any(problem => problem.Code == Core.Results.ProblemCodes.ProjectFolderTaken) &&
                File.Exists(Path.Combine(Parent, "ali-s-shop-co", "artisan")), Describe(taken.Problems));
    }

    private async Task<NewProject> MakeAsync(string name, ProjectType type, CancellationToken cancellationToken)
    {
        var clock = Stopwatch.StartNew();
        var result = await CreateAsync(name, type, cancellationToken);

        Require(_report.Check($"create: {type.Value}", result.Value is { Project: not null, Database: not null },
            $"{Seconds(clock)} {Describe(result.Problems)}"));

        return result.Value!;
    }

    private Task<Core.Results.OperationResult<NewProject>> CreateAsync(string name, ProjectType type, CancellationToken cancellationToken) =>
        Creator.CreateAsync(new NewProjectRequest { Name = name, Parent = Parent, Type = type }, null, cancellationToken);

    private async Task CheckPageAsync(string name, Project project, string expected, CancellationToken cancellationToken)
    {
        var started = await Projects.StartAsync(project.Id, cancellationToken);
        var address = (await _services.GetRequiredService<IProjectSites>().AddressesAsync(cancellationToken))[project.Id];
        using var answer = await _http.GetAsync(address, cancellationToken);
        var body = await answer.Content.ReadAsStringAsync(cancellationToken);

        Require(_report.Check(name,
            started.IsSuccess && answer.StatusCode == HttpStatusCode.OK && body.Contains(expected, StringComparison.OrdinalIgnoreCase),
            $"{address} {(int)answer.StatusCode} {Describe(started.Problems)}"));
    }

    private async Task<IReadOnlyList<string>> DatabasesAsync(ServiceSubject server, CancellationToken cancellationToken)
    {
        var found = await Databases.ServerAsync(server.Installation.PackageId, server.Installation.Version, cancellationToken);
        var listed = await Databases.ListAsync(found!, cancellationToken);
        Require(listed.IsSuccess || _report.Check("the databases can be listed", false, Describe(listed.Problems)));
        return listed.Value!;
    }

    private async Task<bool> HasContentAsync(ServiceSubject server, string database, string table, CancellationToken cancellationToken)
    {
        var found = await Databases.ServerAsync(server.Installation.PackageId, server.Installation.Version, cancellationToken);
        var file = Path.Combine(_paths.DataDirectory, $"{database}.sql.gz");
        var saved = await Databases.SaveAsync(found!, database, file, cancellationToken);

        if (!saved.IsSuccess)
        {
            _report.Note(Describe(saved.Problems));
            return false;
        }

        await using var packed = new System.IO.Compression.GZipStream(File.OpenRead(file), System.IO.Compression.CompressionMode.Decompress);
        using var reader = new StreamReader(packed);
        return (await reader.ReadToEndAsync(cancellationToken)).Contains(table, StringComparison.Ordinal);
    }

    private static Dictionary<string, string> Port(string port) => new() { ["port"] = port };

    private sealed class StopAt(NewProjectStage stage, CancellationTokenSource stop) : IProgress<NewProjectProgress>
    {
        public void Report(NewProjectProgress value)
        {
            if (value.Stage == stage)
            {
                stop.Cancel();
            }
        }
    }
}
