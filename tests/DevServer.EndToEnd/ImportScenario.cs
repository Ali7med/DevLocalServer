using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.ProjectManager;
using DevServer.Core.Modules.ServiceManager;
using DevServer.Core.Results;
using Microsoft.Extensions.DependencyInjection;

namespace DevServer.EndToEnd;

/// <summary>
/// Sites and databases are brought over from a real XAMPP, and from a folder laid out as Laragon's
/// around a real MySQL (CR-67).
/// </summary>
internal sealed class ImportScenario(RunPaths paths, ProcessGroup processes, Report report, string original)
    : Scenario(paths, processes, report)
{
    private const string Words = "أهلاً يا بغداد 🌙";

    private IProjectImporter Importer => _services.GetRequiredService<IProjectImporter>();

    private IDatabases Databases => _services.GetRequiredService<IDatabases>();

    private IProjectOperations Projects => _services.GetRequiredService<IProjectOperations>();

    private string Parent => Path.Combine(_paths.DataDirectory, "my sites");

    public override async Task ExecuteAsync(CancellationToken cancellationToken)
    {
        await LoadAsync(cancellationToken);

        // A copy, because the test writes sites and databases into it first.
        var xampp = Path.Combine(_paths.DataDirectory, "old tools", "xampp");
        CopyFolder(original, xampp);

        var ports = FreePorts(4).Select(port => port.ToString()).ToArray();
        var folder = Path.Combine(_paths.DataDirectory, "default");
        Directory.CreateDirectory(folder);

        await InstallAsync("php", cancellationToken, changed: new Dictionary<string, string> { ["port"] = ports[0] });
        await InstallAsync("nginx", cancellationToken, changed: new Dictionary<string, string>
        {
            ["port"] = ports[1], ["documentRoot"] = folder, ["runtimeAddress"] = $"127.0.0.1:{ports[0]}",
        });

        // One that was filled by an earlier run, kept with --keep, saves two minutes.
        if (!Directory.Exists(Path.Combine(xampp, "htdocs", "blog")))
        {
            await FillAsync(xampp, cancellationToken);
        }

        var early = (await Importer.LookAsync(xampp, cancellationToken))!;
        Require(_report.Check("the old tool is recognised, with its sites and databases",
            early.Tool.Name == "XAMPP" && early.Sites.Select(site => site.Name).Order().SequenceEqual(["blog", "notes", "photos"]) &&
                early.Databases.Order().SequenceEqual(["blog", "shop-db", "test"]),
            $"{string.Join(", ", early.Sites.Select(site => $"{site.Name} {site.Type?.Name ?? "?"} {site.Database}"))}; {string.Join(", ", early.Databases)}"));
        _report.Check("a folder that is not one is not taken for one", await Importer.LookAsync(folder, cancellationToken) is null);

        var none = await Importer.ImportAsync(Everything(early), null, cancellationToken);
        _report.Check("without a database server it says which are needed",
            none.Value is { MissingServer.Count: 2, Sites.Count: 0 } && !Directory.Exists(Parent), string.Join(", ", none.Value?.MissingServer ?? []));

        var maria = await InstallAsync("mariadb", cancellationToken, changed: new Dictionary<string, string> { ["port"] = ports[2] });
        await CheckAsync("XAMPP", xampp, maria, cancellationToken);

        var mysql = await InstallAsync("mysql", cancellationToken, changed: new Dictionary<string, string> { ["port"] = ports[3] });
        var laragon = await LayOutLaragonAsync(mysql, cancellationToken);
        await CheckLaragonAsync(laragon, mysql, cancellationToken);

        foreach (var project in await Projects.ListAsync(cancellationToken))
        {
            await Projects.StopAsync(project.Id, cancellationToken);
        }

        await _control.StopAsync(mysql, cancellationToken);
    }

    private async Task CheckAsync(string name, string folder, ServiceSubject target, CancellationToken cancellationToken)
    {
        using (var running = await StartOldAsync(Path.Combine(folder, "mysql", "bin", "mysqld.exe"), Path.Combine(folder, "mysql", "data"), cancellationToken))
        {
            var refused = await Importer.ImportAsync(Everything((await Importer.LookAsync(folder, cancellationToken))!), null, cancellationToken);
            _report.Check($"{name}: refused while its server runs, and nothing is copied",
                refused.Problems.Any(problem => problem.Code == ProblemCodes.ImportToolRunning) && !Directory.Exists(Parent), Describe(refused.Problems));
            await StopOldAsync(running, Path.Combine(folder, "mysql", "bin", "mysqladmin.exe"), cancellationToken);
        }

        var before = Fingerprint(folder);
        var source = (await Importer.LookAsync(folder, cancellationToken))!;
        var clock = Stopwatch.StartNew();
        var result = await Importer.ImportAsync(Everything(source), null, cancellationToken);

        Require(_report.Check($"{name}: everything that can be is brought over",
            result.Value is { Failures.Count: 0, Sites.Count: 2, Databases.Count: 3 },
            $"{Seconds(clock)}; {string.Join(", ", result.Value?.Databases.Select(entry => $"{entry.Original} -> {entry.Name}") ?? [])}; " +
            $"{string.Join("; ", result.Value?.Failures.Select(failure => $"{failure.Name} {Describe(failure.Problems)}") ?? [])} {Describe(result.Problems)}"));

        _report.Check($"{name}: not one file of it changed", Fingerprint(folder) == before);
        _report.Check($"{name}: no copy of its databases is left",
            !Directory.Exists(Path.Combine(_paths.DataDirectory, "import")) || !Directory.EnumerateFileSystemEntries(Path.Combine(_paths.DataDirectory, "import")).Any());

        var server = (await Databases.ServerAsync(target.Installation.PackageId, target.Installation.Version, cancellationToken))!;
        var text = await ReadAsync(server, result.Value!.Databases.Single(entry => entry.Original == "shop-db").Name, cancellationToken);
        _report.Check($"{name}: rows, letters, a view and a procedure came along",
            text.Contains(Words, StringComparison.Ordinal) && text.Contains("cheap", StringComparison.Ordinal) && text.Contains("raise_price", StringComparison.Ordinal) && text.Contains("old_engine", StringComparison.Ordinal));

        _report.Check($"{name}: the event that did not come along is named",
            result.Value.LeftOut.Any(missing => missing is { Name: "shop-db", Kind: ImportOmissionKind.Events } && missing.Items.SequenceEqual(["nightly"])),
            string.Join("; ", result.Value.LeftOut.Select(missing => $"{missing.Name} {missing.Kind} {string.Join(", ", missing.Items)}")));

        var blog = result.Value.Sites.Single(site => site.Project.Name == "blog");
        _report.Check($"{name}: the blog knows its new database", blog.KnowsDatabase);

        var started = await Projects.StartAsync(blog.Project.Id, cancellationToken);
        var address = (await _services.GetRequiredService<IProjectSites>().AddressesAsync(cancellationToken))[blog.Project.Id];
        using var answer = await _http.GetAsync(address, cancellationToken);
        var body = await answer.Content.ReadAsStringAsync(cancellationToken);
        _report.Check($"{name}: the WordPress site works at its new address, with its own title",
            started.IsSuccess && answer.StatusCode == HttpStatusCode.OK && body.Contains("Baghdad Blog", StringComparison.Ordinal) && body.Contains(address.Host, StringComparison.Ordinal),
            $"{address} {(int)answer.StatusCode} {Describe(started.Problems)}");

        var again = await Importer.ImportAsync(Everything(source) with { Sites = [], Databases = ["blog"] }, null, cancellationToken);
        _report.Check($"{name}: brought over twice, the first one stays",
            again.Value?.Databases.SingleOrDefault()?.Name == "blog_2", again.Value?.Databases.SingleOrDefault()?.Name ?? Describe(again.Problems));
    }

    private async Task CheckLaragonAsync(string folder, ServiceSubject target, CancellationToken cancellationToken)
    {
        var before = Fingerprint(folder);
        var source = (await Importer.LookAsync(folder, cancellationToken))!;
        var result = await Importer.ImportAsync(Everything(source), null, cancellationToken);
        var shop = result.Value?.Sites.SingleOrDefault();
        var settings = shop is null ? "" : await File.ReadAllTextAsync(Path.Combine(shop.Project.Location, ".env"), cancellationToken);
        var now = result.Value?.Databases.SingleOrDefault();

        _report.Check("Laragon: its site and its MySQL database are brought over",
            source.Tool.Name == "Laragon" && result.Value is { Failures.Count: 0 } && now is { Original: "laravel_shop", Name: "laravel_shop" } && shop is { KnowsDatabase: true },
            $"{string.Join("; ", result.Value?.Failures.Select(failure => $"{failure.Name} {Describe(failure.Problems)}") ?? [])} {Describe(result.Problems)}");
        _report.Check("Laragon: the settings name the new server and keep what is the user's",
            settings.Contains("DB_PORT=" + (await Databases.ServerAsync(target.Installation.PackageId, target.Installation.Version, cancellationToken))!.Declared.Port, StringComparison.Ordinal) &&
                settings.Contains("APP_NAME=Mine", StringComparison.Ordinal) && settings.Contains("APP_KEY=base64:secret", StringComparison.Ordinal) && settings.Contains("MAIL_HOST=smtp.example.test", StringComparison.Ordinal),
            settings.Replace("\n", " ").Replace("\r", ""));
        _report.Check("Laragon: not one file of it changed", Fingerprint(folder) == before);
    }

    private static string Fingerprint(string folder)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

        foreach (var file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            hash.AppendData(System.Text.Encoding.UTF8.GetBytes($"{file} {new FileInfo(file).Length} {File.GetLastWriteTimeUtc(file).Ticks}"));

            // A server can change a file and leave its time. Nothing else here could.
            if (file.Contains(Path.DirectorySeparatorChar + "data" + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            {
                hash.AppendData(SHA256.HashData(File.ReadAllBytes(file)));
            }
        }

        return Convert.ToHexString(hash.GetHashAndReset());
    }

    private ImportRequest Everything(ImportSource source) =>
        new() { Source = source, Sites = source.Sites, Databases = source.Databases, Parent = Parent };

    /// <summary>What somebody who used XAMPP would have: a finished WordPress, a page, and a shop's database.</summary>
    private async Task FillAsync(string xampp, CancellationToken cancellationToken)
    {
        var sites = Path.Combine(xampp, "htdocs");
        var blog = Path.Combine(sites, "blog");
        Directory.CreateDirectory(blog);

        var builder = _services.GetRequiredService<IProjectBuilder>();
        var recipe = (await _services.GetRequiredService<IProjectCreator>().KindsAsync(cancellationToken)).Single(kind => kind.Name == "WordPress").Create!;
        Require((await builder.WorkAsync(new ProjectToolset { Location = blog, Tools = [] }, recipe.Fetch[0], null, cancellationToken)).IsSuccess ||
            _report.Check("WordPress for the old tool", false));

        Directory.CreateDirectory(Path.Combine(sites, "notes"));
        await File.WriteAllTextAsync(Path.Combine(sites, "notes", "index.html"), "<h1>notes</h1>", cancellationToken);
        Directory.CreateDirectory(Path.Combine(sites, "photos"));
        await File.WriteAllTextAsync(Path.Combine(sites, "photos", "cat.txt"), "a cat", cancellationToken);

        var programs = Path.Combine(xampp, "mysql", "bin");
        var port = FreePorts(1)[0];
        using var server = await StartOldAsync(Path.Combine(programs, "mysqld.exe"), Path.Combine(xampp, "mysql", "data"), cancellationToken, port);
        await SqlAsync(Path.Combine(programs, "mysql.exe"), port,
            $"""
            CREATE DATABASE `shop-db`; CREATE DATABASE blog; USE `shop-db`;
            CREATE TABLE goods (id INT PRIMARY KEY, name VARCHAR(100), price INT) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;
            CREATE TABLE old_engine (id INT) ENGINE=MyISAM;
            INSERT INTO goods VALUES (1, '{Words}', 5), (2, 'it''s', 50);
            CREATE VIEW cheap AS SELECT * FROM goods WHERE price < 10;
            CREATE PROCEDURE raise_price(IN by_how_much INT) UPDATE goods SET price = price + by_how_much;
            CREATE EVENT nightly ON SCHEDULE EVERY 1 DAY DO DELETE FROM old_engine;
            """, cancellationToken);

        // Its settings as they were there: root, no password, the old server.
        var sample = await File.ReadAllTextAsync(Path.Combine(blog, "wp-config-sample.php"), cancellationToken);
        await File.WriteAllTextAsync(Path.Combine(blog, "wp-config.php"),
            sample.Replace("database_name_here", "blog").Replace("username_here", "root").Replace("password_here", "").Replace("'localhost'", $"'127.0.0.1:{port}'"), cancellationToken);

        // WordPress installs itself without a browser when it is asked in its own words.
        var install = Path.Combine(blog, "e2e-install.php");
        await File.WriteAllTextAsync(install,
            "<?php $_SERVER['HTTP_HOST'] = 'localhost'; $_SERVER['REQUEST_URI'] = '/blog/'; define('WP_INSTALLING', true); require __DIR__ . '/wp-load.php'; require ABSPATH . 'wp-admin/includes/upgrade.php'; " +
            "wp_install('Baghdad Blog', 'tester', 'tester@example.test', true, '', 'e2e-only-Passw0rd!'); update_option('siteurl', 'http://localhost/blog'); update_option('home', 'http://localhost/blog'); echo 'INSTALLED';", cancellationToken);
        var php = _installed.Single(entry => entry.Installation.PackageId.Value == "php").Installation.InstallRoot;
        var said = await RunAsync(Path.Combine(php, "php.exe"), [install], null, cancellationToken);
        File.Delete(install);

        Require(_report.Check("a finished WordPress in the old tool", said.Contains("INSTALLED", StringComparison.Ordinal), said[..Math.Min(said.Length, 300)]));

        await StopOldAsync(server, Path.Combine(programs, "mysqladmin.exe"), cancellationToken, port);
    }

    private async Task<string> LayOutLaragonAsync(ServiceSubject mysql, CancellationToken cancellationToken)
    {
        var root = Path.Combine(_paths.DataDirectory, "old tools", "laragon");
        var programs = Path.Combine(root, "bin", "mysql", "mysql-8.4.3-winx64");
        var data = Path.Combine(root, "data", "mysql-8.4");
        CopyFolder(Path.Combine(mysql.Installation.InstallRoot, "bin"), Path.Combine(programs, "bin"));
        CopyFolder(Path.Combine(mysql.Installation.InstallRoot, "share"), Path.Combine(programs, "share"));
        Directory.CreateDirectory(Path.Combine(root, "data"));
        await File.WriteAllTextAsync(Path.Combine(root, "laragon.exe"), "", cancellationToken);
        await File.WriteAllTextAsync(Path.Combine(programs, "my.ini"), $"[mysqld]\r\nport=3306\r\ndatadir=\"{data.Replace('\\', '/')}\"\r\n", cancellationToken);

        var server = Path.Combine(programs, "bin", "mysqld.exe");
        await RunAsync(server, ["--no-defaults", "--initialize-insecure", $"--datadir={data}"], null, cancellationToken);
        var port = FreePorts(1)[0];
        using var running = await StartOldAsync(server, data, cancellationToken, port);
        await SqlAsync(Path.Combine(programs, "bin", "mysql.exe"), port,
            $"CREATE DATABASE laravel_shop; USE laravel_shop; CREATE TABLE users (name VARCHAR(50)); INSERT INTO users VALUES ('{Words}');", cancellationToken);
        await StopOldAsync(running, Path.Combine(programs, "bin", "mysqladmin.exe"), cancellationToken, port);

        var shop = Path.Combine(root, "www", "shop");
        Directory.CreateDirectory(shop);
        await File.WriteAllTextAsync(Path.Combine(shop, "artisan"), "#!/usr/bin/env php", cancellationToken);
        await File.WriteAllTextAsync(Path.Combine(shop, "composer.json"), """{ "require": { "laravel/framework": "^13.0" } }""", cancellationToken);
        await File.WriteAllTextAsync(Path.Combine(shop, ".env"),
            "APP_NAME=Mine\nAPP_KEY=base64:secret\nAPP_URL=http://shop.test\nDB_CONNECTION=mysql\nDB_HOST=127.0.0.1\nDB_PORT=3306\nDB_DATABASE=laravel_shop\nDB_USERNAME=root\nDB_PASSWORD=\nMAIL_HOST=smtp.example.test\n", cancellationToken);

        return root;
    }

    private static void CopyFolder(string from, string to)
    {
        foreach (var file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(to, Path.GetRelativePath(from, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }
    }

    private static async Task<Process> StartOldAsync(string server, string data, CancellationToken cancellationToken, int port = 0)
    {
        port = port == 0 ? FreePorts(1)[0] : port;
        var start = new ProcessStartInfo(server) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true };

        foreach (var argument in new[] { "--no-defaults", $"--datadir={data}", $"--port={port}", "--bind-address=127.0.0.1", "--console" })
        {
            start.ArgumentList.Add(argument);
        }

        var process = Process.Start(start)!;
        var ready = new TaskCompletionSource();
        process.ErrorDataReceived += (_, said) =>
        {
            if (said.Data?.Contains("ready for connections", StringComparison.Ordinal) == true)
            {
                ready.TrySetResult();
            }
        };
        process.BeginErrorReadLine();
        Ports[process.Id] = port;

        if (await Task.WhenAny(ready.Task, process.WaitForExitAsync(cancellationToken), Task.Delay(TimeSpan.FromMinutes(1), cancellationToken)) == ready.Task)
        {
            return process;
        }

        throw new InvalidOperationException($"{server} did not start");
    }

    private static readonly Dictionary<int, int> Ports = [];

    private static async Task StopOldAsync(Process process, string admin, CancellationToken cancellationToken, int port = 0)
    {
        // Asked while it is still starting, it forgets that it was asked.
        for (var attempt = 0; attempt < 12 && !process.HasExited; attempt++)
        {
            await RunAsync(admin, ["--no-defaults", "--host=127.0.0.1", $"--port={(port == 0 ? Ports[process.Id] : port)}", "--user=root", "--connect-timeout=5", "shutdown"], null, cancellationToken);

            try
            {
                await process.WaitForExitAsync(cancellationToken).WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);
            }
            catch (TimeoutException)
            {
                // Once more.
            }
        }

        Require(process.HasExited || new Report().Check("the old server ends", false));
    }

    private async Task SqlAsync(string client, int port, string sql, CancellationToken cancellationToken)
    {
        var said = await RunAsync(client, ["--no-defaults", "--host=127.0.0.1", $"--port={port}", "--user=root", "--default-character-set=utf8mb4"], sql, cancellationToken);
        Require(said.Trim().Length == 0 || _report.Check("SQL on the old server", false, said));
    }

    private static async Task<string> RunAsync(string program, string[] arguments, string? input, CancellationToken cancellationToken)
    {
        var start = new ProcessStartInfo(program)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
        };

        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var errors = process.StandardError.ReadToEndAsync(cancellationToken);

        if (input is not null)
        {
            await process.StandardInput.BaseStream.WriteAsync(System.Text.Encoding.UTF8.GetBytes(input), cancellationToken);
        }

        process.StandardInput.Close();
        await process.WaitForExitAsync(cancellationToken);
        return await output + await errors;
    }

    private async Task<string> ReadAsync(DatabaseServer server, string database, CancellationToken cancellationToken)
    {
        var file = Path.Combine(_paths.DataDirectory, "read.sql.gz");
        await Databases.SaveAsync(server, database, file, cancellationToken);
        await using var packed = new System.IO.Compression.GZipStream(File.OpenRead(file), System.IO.Compression.CompressionMode.Decompress);
        using var reader = new StreamReader(packed);
        return await reader.ReadToEndAsync(cancellationToken);
    }
}
