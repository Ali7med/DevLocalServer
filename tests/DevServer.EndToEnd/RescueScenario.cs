using System.Text;
using DevServer.Core.Abstractions;
using DevServer.Core.Modules.ServiceManager;
using DevServer.Core.Results;
using Microsoft.Extensions.DependencyInjection;

namespace DevServer.EndToEnd;

/// <summary>
/// The files of a real server are damaged in the ways a power cut damages them, and its databases are brought back with
/// the button that is offered (CR-108).
/// </summary>
internal sealed class RescueScenario(RunPaths paths, ProcessGroup processes, Report report, string database)
    : Scenario(paths, processes, report)
{
    private const string Words = "مرحبا يا بغداد 🌙";

    private IDatabases Databases => _services.GetRequiredService<IDatabases>();

    private IDatabaseRescue Rescue => _services.GetRequiredService<IDatabaseRescue>();

    public override async Task ExecuteAsync(CancellationToken cancellationToken)
    {
        await LoadAsync(cancellationToken);

        if (database == "mysql")
        {
            await CheckAsync(
                "mysql",
                [
                    ("a page of the shared file", data => Smash(Path.Combine(data, "ibdata1"), 5 * 16384, 16384), []),
                    ("the log of changes is gone", data => Directory.Delete(Path.Combine(data, "#innodb_redo"), recursive: true), []),
                ],
                cancellationToken);
            return;
        }

        await CheckAsync(
            "mariadb",
            [
                ("the tables of the server itself", data => { foreach (var name in new[] { "db.MAI", "global_priv.MAI", "plugin.MAI" }) { Smash(Path.Combine(data, "mysql", name), 0, 4096); } }, []),
                ("the shared file is gone", data => File.Delete(Path.Combine(data, "ibdata1")), []),
                ("the shared file is gone and a table is broken", data =>
                {
                    File.Delete(Path.Combine(data, "ibdata1"));
                    Smash(Path.Combine(data, "shop", "notes.ibd"), 3 * 16384, 2 * 16384);
                }, ["notes"]),
            ],
            cancellationToken);
    }

    /// <summary>The first damage is done to a server whose account the user gave a password (CR-109).</summary>
    private async Task GivePasswordAsync(ServiceSubject subject, CancellationToken cancellationToken)
    {
        var server = (await Databases.ServerAsync(subject.Installation.PackageId, subject.Installation.Version, cancellationToken))!;
        var file = Path.Combine(_paths.DataDirectory, "password.sql");
        await File.WriteAllTextAsync(file, "ALTER USER 'root'@'localhost' IDENTIFIED BY 'secret';", cancellationToken);
        var given = await Databases.LoadAsync(server, "shop", file, cancellationToken);
        await _services.GetRequiredService<IDatabaseConnections>().SaveAsync(
            new DatabaseConnection { PackageId = server.PackageId, Id = server.ConnectionId, User = "root", Password = "secret", BacksUp = false }, cancellationToken);
        var listed = await Databases.ListAsync((await Databases.ServerAsync(server.PackageId, server.Version, cancellationToken))!, cancellationToken);
        Require(_report.Check("the account has a password", given.IsSuccess && listed.IsSuccess, Describe([.. given.Problems, .. listed.Problems])));
    }

    private async Task CheckAsync(string package, (string Name, Action<string> Damage, string[] Lost)[] ways, CancellationToken cancellationToken)
    {
        var port = FreePorts(1)[0].ToString();
        var subject = await InstallAsync(package, cancellationToken, changed: new Dictionary<string, string> { ["port"] = port });
        var data = subject.Installation.DataDirectory!;
        await StartAsync(package, subject, cancellationToken);
        await FillAsync(package, subject, cancellationToken);

        _report.Check($"{package}: a healthy server is not called damaged", !await Rescue.IsDamagedAsync(subject, cancellationToken));

        await GivePasswordAsync(subject, cancellationToken);

        foreach (var (name, damage, lost) in ways)
        {
            await _control.StopAsync(subject, cancellationToken);
            damage(data);
            var failed = await _control.StartAsync(new ServiceStartRequest { Subject = subject, RequestedBy = ServiceRequester.Person }, cancellationToken);

            if (failed.IsRunning)
            {
                // It comes up, and ends a moment later.
                await Task.Delay(TimeSpan.FromSeconds(3), cancellationToken);
                failed = await _control.StatusAsync(subject, cancellationToken);
            }

            var fix = await _services.GetRequiredService<IProblemFixes>().FindAsync(failed.Problems, new ProblemContext { Service = subject }, cancellationToken);
            Require(_report.Check($"{package}, {name}: it does not start, and a rescue is offered", !failed.IsRunning && fix is ProblemFix.Rescue, $"{fix?.GetType().Name} {Describe(failed.Problems)}"));

            var before = Inside(data);
            var result = await Rescue.RescueAsync(subject, null, cancellationToken);
            Require(_report.Check($"{package}, {name}: the databases are read", result.Value is not null, Describe(result.Problems)));
            var rescued = result.Value!;

            // One of them comes with an example of its own.
            string[] whole = [.. new[] { "blog", "my-shop", "shop", "test" }.Where(name => (name != "test" || package == "mariadb") && (name != "shop" || lost.Length == 0))];

            _report.Check($"{package}, {name}: every one is back, or says what is missing",
                rescued.Whole.Order().SequenceEqual(whole) && rescued.Lost.Count == 0 && rescued.Parts.SelectMany(part => part.LostTables).SequenceEqual(lost),
                $"whole {string.Join(' ', rescued.Whole)}; parts {string.Join(' ', rescued.Parts.Select(part => $"{part.Database} without {string.Join(' ', part.LostTables)}"))}; lost {string.Join(' ', rescued.Lost)}");

            _report.Check($"{package}, {name}: the password that is gone with the accounts is forgotten",
                _services.GetRequiredService<IDatabaseConnections>().Current is [{ User: "root", Password: "", BacksUp: false }]);
            var server = (await Databases.ServerAsync(subject.Installation.PackageId, subject.Installation.Version, cancellationToken))!;
            var shop = await TextAsync(server, "shop", cancellationToken);
            var other = await TextAsync(server, "my-shop", cancellationToken);
            _report.Check($"{package}, {name}: it runs, with every letter",
                server.IsRunning && other.Contains(Words, StringComparison.Ordinal) && shop.Contains("(7)", StringComparison.Ordinal) && shop.Contains(Words, StringComparison.Ordinal) == (lost.Length == 0));
            _report.Check($"{package}, {name}: the damaged files are kept as they were",
                Inside(rescued.Folder).SequenceEqual(before) && !Directory.EnumerateDirectories(Path.GetDirectoryName(data)!, "*rescue*").Any());
            _report.Check($"{package}, {name}: what was read is among the backups",
                (await _services.GetRequiredService<IDatabaseBackups>().ListAsync(cancellationToken)).Count(backup => backup.Reason == BackupReason.Rescued && backup.PackageId == subject.Installation.PackageId) >= 3);
        }

        // Cut off between the two moves: the next start of the application puts the files back.
        await _control.StopAsync(subject, cancellationToken);
        var aside = data + " damaged by a run";
        Directory.Move(data, aside);
        Directory.CreateDirectory(data);
        await File.WriteAllTextAsync(
            Path.Combine(_paths.DataDirectory, "unfinished-rescue.json"),
            System.Text.Json.JsonSerializer.Serialize(new[] { new { data, aside, package = subject.Installation.PackageId.Value, version = subject.Installation.Version } }), cancellationToken);
        await Rescue.UndoUnfinishedAsync(cancellationToken);
        await StartAsync(package, subject, cancellationToken);
        var again = (await Databases.ServerAsync(subject.Installation.PackageId, subject.Installation.Version, cancellationToken))!;
        _report.Check($"{package}: one that was cut off is undone", !Directory.Exists(aside) && (await TextAsync(again, "my-shop", cancellationToken)).Contains(Words, StringComparison.Ordinal));
        await _control.StopAsync(subject, cancellationToken);
    }

    private async Task StartAsync(string package, ServiceSubject subject, CancellationToken cancellationToken)
    {
        var started = await _control.StartAsync(new ServiceStartRequest { Subject = subject, RequestedBy = ServiceRequester.Person }, cancellationToken);
        Require(_report.Check($"{package}: start", started.IsRunning, Describe(started.Problems)));
    }

    private async Task FillAsync(string package, ServiceSubject subject, CancellationToken cancellationToken)
    {
        var server = (await Databases.ServerAsync(subject.Installation.PackageId, subject.Installation.Version, cancellationToken))!;
        var rows = string.Join(',', Enumerable.Range(0, 3000).Select(_ => $"('{new string('x', 150)}')"));

        foreach (var (name, text) in new[]
        {
            ("shop", $"CREATE TABLE notes (id INT AUTO_INCREMENT PRIMARY KEY, body VARCHAR(200)) DEFAULT CHARSET=utf8mb4;\nINSERT INTO notes (body) VALUES ('{Words}');\nINSERT INTO notes (body) VALUES {rows};\nCREATE TABLE numbers (a INT);\nINSERT INTO numbers VALUES (7);\n"),
            ("blog", "CREATE TABLE posts (a INT);\nINSERT INTO posts VALUES (1);\n"),
            ("my-shop", $"CREATE TABLE notes (body VARCHAR(200)) DEFAULT CHARSET=utf8mb4;\nINSERT INTO notes VALUES ('{Words}');\n"),
        })
        {
            var file = Path.Combine(_paths.DataDirectory, $"{package}-{name}.sql");
            await File.WriteAllTextAsync(file, text, new UTF8Encoding(false), cancellationToken);
            var made = await Databases.MakeAsync(server, name, cancellationToken);
            var loaded = await Databases.LoadAsync(server, name, file, cancellationToken);
            Require(_report.Check($"{package}: {name} is filled", made.IsSuccess && loaded.IsSuccess, Describe([.. made.Problems, .. loaded.Problems])));
        }
    }

    private async Task<string> TextAsync(DatabaseServer server, string database, CancellationToken cancellationToken)
    {
        var file = Path.Combine(_paths.DataDirectory, $"{Guid.NewGuid():N}.sql");
        var saved = await Databases.SaveAsync(server, database, file, cancellationToken);

        return saved.IsSuccess ? await File.ReadAllTextAsync(file, cancellationToken) : string.Empty;
    }

    private static string[] Inside(string folder) =>
        [.. Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Select(file => $"{Path.GetRelativePath(folder, file)} {new FileInfo(file).Length}").Order(StringComparer.Ordinal)];

    private static void Smash(string file, long at, int length)
    {
        using var stream = new FileStream(file, FileMode.Open, FileAccess.Write);
        stream.Position = at;
        stream.Write([.. Enumerable.Repeat((byte)0xA5, length)]);
    }
}
