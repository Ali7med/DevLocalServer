using System.Diagnostics;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.ProjectManager;
using Microsoft.Extensions.DependencyInjection;

namespace DevServer.EndToEnd;

/// <summary>
/// A new Laravel for Rust project from nothing: its tools, its database, its address, and a change
/// to its code while it runs (CR-80).
/// </summary>
internal sealed class RustScenario(RunPaths paths, ProcessGroup processes, Report report, string database)
    : Scenario(paths, processes, report)
{
    /// <summary>What is said for a project that keeps its data in a file.</summary>
    public const string NoServer = "none";

    private IProjectCreator Creator => _services.GetRequiredService<IProjectCreator>();

    private IProjectOperations Projects => _services.GetRequiredService<IProjectOperations>();

    public override async Task ExecuteAsync(CancellationToken cancellationToken)
    {
        // Beside the downloads, so that a run neither leaves gigabytes in the user's folder nor
        // fetches 400 libraries again.
        Environment.SetEnvironmentVariable("CARGO_HOME", Path.Combine(_paths.DefaultDownloadDirectory, "cargo-home"));

        await LoadAsync(cancellationToken);
        var kind = (await Creator.KindsAsync(cancellationToken)).Single(candidate => candidate.Type.Value == "laravel-rust");
        var early = await CreateAsync("Too early", kind.Type, cancellationToken);
        _report.Check("without the packages it says which are needed",
            early.Value is { Project: null, Missing.Count: 5 }, string.Join("; ", early.Value?.Missing.Select(group => string.Join(" or ", group)) ?? []));

        var ports = FreePorts(3).Select(port => port.ToString()).ToArray();
        var pages = Path.Combine(_paths.DataDirectory, "default");
        Directory.CreateDirectory(pages);
        await InstallAsync("w64devkit", cancellationToken, hasService: false);
        var rust = await InstallAsync("rust", cancellationToken, hasService: false);
        await InstallAsync("laravel-cli", cancellationToken, hasService: false);
        await InstallAsync("node", cancellationToken, hasService: false);
        await InstallAsync("php", cancellationToken, changed: new Dictionary<string, string> { ["port"] = ports[0] });
        await InstallAsync("nginx", cancellationToken, changed: new Dictionary<string, string>
        {
            ["port"] = ports[1], ["documentRoot"] = pages, ["runtimeAddress"] = $"127.0.0.1:{ports[0]}",
        });
        var server = database == NoServer
            ? null
            : await InstallAsync(database, cancellationToken, changed: new Dictionary<string, string> { ["port"] = ports[2] });

        _report.Check("Rust's four parts are one", new[] { "bin/rustc.exe", "bin/cargo.exe", "lib/rustlib/x86_64-pc-windows-gnu/lib", "lib/rustlib/x86_64-pc-windows-gnu/bin/self-contained/dlltool.exe" }
            .All(part => Path.Exists(Path.Combine(rust.Installation.InstallRoot, part))) && !Directory.Exists(Path.Combine(rust.Installation.InstallRoot, "share")));

        var clock = Stopwatch.StartNew();
        var made = await CreateAsync("2nd Rust & Co", kind.Type, cancellationToken);
        Require(_report.Check("create: laravel-rust", made.Value is { Project: not null }, $"{Seconds(clock)} {Describe(made.Problems)}"));
        var project = made.Value!.Project!;
        var folder = project.Location;

        _report.Check("it is in the project's folder and has a name Cargo accepts",
            Path.GetFileName(folder) == "2nd-rust-co" && (await File.ReadAllTextAsync(Path.Combine(folder, "Cargo.toml"), cancellationToken)).Contains("name = \"site-2nd-rust-co\"", StringComparison.Ordinal) &&
                !Directory.Exists(Path.Combine(folder, "site-2nd-rust-co")), folder);

        var settings = await File.ReadAllLinesAsync(Path.Combine(folder, ".env"), cancellationToken);
        var expected = database switch
        {
            NoServer => "DATABASE_URL=\"sqlite://storage/app/database.sqlite?mode=rwc\"",
            "postgresql" => $"DATABASE_URL=postgres://postgres@127.0.0.1:{ports[2]}/project_2nd_rust_co",
            _ => $"DATABASE_URL={database}://root@127.0.0.1:{ports[2]}/project_2nd_rust_co",
        };
        _report.Check("its settings name its database, its address and a key of its own",
            settings.Any(line => line == expected || line == expected.Replace("project_", string.Empty, StringComparison.Ordinal)) && settings.Any(line => line.StartsWith("APP_KEY=base64:", StringComparison.Ordinal)) &&
                settings.Any(line => line.StartsWith("APP_URL=http://2nd-rust-co", StringComparison.Ordinal)),
            string.Join(" ", settings.Where(line => line.StartsWith("DATABASE_", StringComparison.Ordinal) || line.StartsWith("APP_URL", StringComparison.Ordinal) || line.StartsWith("DB_CONN", StringComparison.Ordinal))));

        if (server is not null)
        {
            var databases = _services.GetRequiredService<IDatabases>();
            var found = await databases.ServerAsync(server.Installation.PackageId, server.Installation.Version, cancellationToken);
            var names = await databases.ListAsync(found!, cancellationToken);
            _report.Check("its database is on the server", made.Value.Database is { } name && names.Value!.Contains(name), $"{made.Value.Database}: {string.Join(", ", names.Value ?? [])}");
        }

        var tables = await TypeAsync(project.Id, "laravel migrate:status", cancellationToken);
        _report.Check("and its tables are made, as its terminal says", tables.Contains("create_users_table", StringComparison.Ordinal) && !tables.Contains("Pending", StringComparison.OrdinalIgnoreCase), tables);

        clock.Restart();
        var started = await Projects.StartAsync(project.Id, cancellationToken);
        var address = (await _services.GetRequiredService<IProjectSites>().AddressesAsync(cancellationToken))[project.Id];
        var (status, page) = await GetAsync(address, cancellationToken);
        Require(_report.Check("it answers at its address",
            started is { IsSuccess: true, Problems.Count: 0 } && status == 200 && page.Contains("resources/js/app.tsx", StringComparison.Ordinal) && page.Contains("http://localhost:", StringComparison.Ordinal),
            $"{address} {status} after {Seconds(clock)} {Describe(started.Problems)}"));

        var logs = _services.GetRequiredService<ILogFiles>();
        var log = logs.OfService(ServiceName.ForProject(project.Id, ProjectProcess.App)).Path;
        _report.Check("a worker for its queue runs with it",
            await WaitAsync(async () => (await logs.ReadAsync(log, 0, cancellationToken))?.Lines.Any(line => line.Contains("Processing jobs", StringComparison.Ordinal)) == true, 60));

        // What a developer does all day.
        var routes = Path.Combine(folder, "src", "routes", "web.rs");
        var code = await File.ReadAllTextAsync(routes, cancellationToken);
        await File.WriteAllTextAsync(routes, code.Replace(
            "    route.fallback",
            "    route.get(\"/look\", async || format!(\"{} from Rust\", 6 * 7));\n\n    route.fallback", StringComparison.Ordinal), cancellationToken);
        clock.Restart();
        var seen = new List<int>();
        var changed = await WaitAsync(async () =>
        {
            var (now, body) = await GetAsync(new Uri(address, "/look"), cancellationToken);
            seen.Add(now);
            return now == 200 && body == "42 from Rust";
        }, 120);
        _report.Check("a change to its code is compiled and served by itself", changed, $"{Seconds(clock)}, {string.Join(" ", seen.Distinct())}");

        clock.Restart();
        var stopped = await Projects.StopAsync(project.Id, cancellationToken);
        var left = Left(folder);
        _report.Check("it stops, and nothing of it runs on", stopped.IsSuccess && left.Count == 0, $"{Seconds(clock)} {string.Join(", ", left)} {Describe(stopped.Problems)}");
    }

    public override async Task CleanUpAsync()
    {
        foreach (var project in await Projects.ListAsync())
        {
            await _services.GetRequiredService<IProjectProcesses>().StopAsync(project.Id);
        }

        await base.CleanUpAsync();
    }

    /// <summary>The programs that were built in this folder, or fetched into it, and still run.</summary>
    private static List<string> Left(string folder)
    {
        var left = new List<string>();

        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                try
                {
                    if (process.MainModule?.FileName.StartsWith(folder, StringComparison.OrdinalIgnoreCase) == true)
                    {
                        left.Add($"{process.ProcessName} {process.Id}");
                    }
                }
                catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
                {
                    // Another user's, or gone while it was looked at.
                }
            }
        }

        return left;
    }

    private Task<Core.Results.OperationResult<NewProject>> CreateAsync(string name, ProjectType type, CancellationToken cancellationToken) =>
        Creator.CreateAsync(
            new NewProjectRequest { Name = name, Parent = Path.Combine(_paths.DataDirectory, "my sites"), Type = type }, null, cancellationToken);
}
