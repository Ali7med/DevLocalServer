using System.Diagnostics;
using DevServer.Core.Abstractions;
using DevServer.Core.Modules.ServiceManager;
using DevServer.Core.Results;
using Microsoft.Extensions.DependencyInjection;

namespace DevServer.EndToEnd;

/// <summary>
/// The account of a real server is given a password, and the same server is added by its address as one somewhere else
/// would be, with an account that may do everything and one that may not (CR-109).
/// </summary>
internal sealed class ConnectionsScenario(RunPaths paths, ProcessGroup processes, Report report, string database)
    : Scenario(paths, processes, report)
{
    private const string Words = "مرحبا يا بغداد 🌙";

    /// <summary>With what a command line, a settings file and a statement each would take for something else.</summary>
    private const string Password = "p@ss \"w\" $1 #%PATH% ;x";

    private IDatabases Databases => _services.GetRequiredService<IDatabases>();

    private IDatabaseBackups Backups => _services.GetRequiredService<IDatabaseBackups>();

    private IDatabaseConnections Connections => _services.GetRequiredService<IDatabaseConnections>();

    public override async Task ExecuteAsync(CancellationToken cancellationToken)
    {
        await LoadAsync(cancellationToken);
        var port = FreePorts(1)[0];
        var subject = await InstallAsync(database, cancellationToken, changed: new Dictionary<string, string> { ["port"] = $"{port}" });
        var started = await _control.StartAsync(new ServiceStartRequest { Subject = subject, RequestedBy = ServiceRequester.Person }, cancellationToken);
        Require(_report.Check("start", started.IsRunning, Describe(started.Problems)));

        var server = await InstalledAsync(subject, cancellationToken);
        await Databases.MakeAsync(server, "shop", cancellationToken);
        await Databases.MakeAsync(server, "other", cancellationToken);
        await SqlAsync(server, "shop", $"""
            CREATE TABLE notes (body VARCHAR(100)) DEFAULT CHARSET=utf8mb4; INSERT INTO notes VALUES ('{Words}');
            CREATE USER 'limited'@'%' IDENTIFIED BY '{Password}'; GRANT ALL ON shop.* TO 'limited'@'%';
            CREATE USER 'reader'@'%' IDENTIFIED BY '{Password}'; GRANT SELECT, SHOW VIEW, TRIGGER, EVENT ON shop.* TO 'reader'@'%';
            CREATE USER 'boss'@'%' IDENTIFIED BY '{Password}'; GRANT ALL ON *.* TO 'boss'@'%' WITH GRANT OPTION;
            ALTER USER 'root'@'localhost' IDENTIFIED BY '{Password}';
            """, cancellationToken);

        // ----- the installed one
        var refused = await Databases.ListAsync(server, cancellationToken);
        _report.Check("without the password it refuses, and says why",
            refused.Problems is [{ Code: ProblemCodes.DatabaseCommandFailed, Detail: { } said }] && said.Contains("Access denied", StringComparison.Ordinal), Describe(refused.Problems));

        var root = new DatabaseConnection { PackageId = server.PackageId, Id = server.ConnectionId, User = "root", Password = Password };
        var wrong = await Databases.TryAsync(root with { Password = "wrong" }, server, cancellationToken);
        var right = await Databases.TryAsync(root, server, cancellationToken);
        Require(_report.Check("a wrong password is found out before it is saved, and the right one is taken",
            !wrong.IsSuccess && right.Value is { } names && names.Contains("shop"), Describe([.. wrong.Problems, .. right.Problems])));

        Require((await Connections.SaveAsync(root, cancellationToken)).IsSuccess);
        var file = await File.ReadAllTextAsync(Path.Combine(_paths.DataDirectory, "connections.json"), cancellationToken);
        _report.Check("the file does not hold it", file.Contains("root", StringComparison.Ordinal) && !file.Contains("p@ss", StringComparison.Ordinal) && !file.Contains("w\\u0022", StringComparison.Ordinal));

        server = await InstalledAsync(subject, cancellationToken);
        await CheckCopyAsync("installed", server, cancellationToken);
        var due = await Backups.RunDueAsync(cancellationToken);
        _report.Check("the schedule goes on with the password", due is { Made: > 0, Failed.Count: 0 }, Describe(due?.Failed ?? []));

        // ----- the same one by its address
        var kinds = await Databases.KindsAsync(cancellationToken);
        _report.Check("a connection can be added for what is installed", kinds.Count == 5 && kinds.Where(kind => kind is { IsInstalled: true, IsOutside: false }).ToArray() is [{ Port: 3306, User: "root" }], string.Join(", ", kinds));
        var boss = new DatabaseConnection
        {
            PackageId = server.PackageId, Id = "connection-boss", IsAdded = true, Name = "Boss", Host = "127.0.0.1", Port = port, User = "boss", Password = Password, BacksUp = false,
        };

        foreach (var connection in new[]
        {
            boss,
            boss with { Id = "connection-limited", Name = "Limited", User = "limited" },
            boss with { Id = "connection-reader", Name = "Reader", User = "reader" },
            boss with { Id = "connection-nobody", Name = "Nobody", Port = FreePorts(1)[0] },
        })
        {
            await Connections.SaveAsync(connection, cancellationToken);
        }

        var clock = Stopwatch.StartNew();
        var added = await Databases.AddedAsync(cancellationToken);
        Require(_report.Check("the added ones are there, and the one at a wrong address does not answer",
            added.Select(one => one.IsRunning).SequenceEqual([true, true, true, false]) && added.All(one => one.IsAdded), Seconds(clock)));
        _report.Check("nothing that is done by itself gets to see them", (await Databases.ServersAsync(cancellationToken)).Count == 1);

        await CheckCopyAsync("added", added[0], cancellationToken);
        var limited = added[1];
        var listed = await Databases.ListAsync(limited, cancellationToken);
        _report.Check("an account sees what it may", listed.Value is ["shop"] or ["shop", "test"], $"{string.Join(", ", listed.Value ?? [])} {Describe(listed.Problems)}");

        foreach (var one in added.Skip(1).Take(2))
        {
            var saved = await Backups.BackUpAsync(one, "shop", cancellationToken);
            _report.Check($"{one.Connection!.User}: an account without rights to the server itself can make a backup", saved.Value is { SizeInBytes: > 100 }, Describe(saved.Problems));

            var restored = await Backups.RestoreAsync(one, saved.Value!, cancellationToken);
            _report.Check($"{one.Connection.User}: it replaces nothing it could not make again",
                restored.Problems is [{ Code: ProblemCodes.DatabaseMayNotCreate }, ..] && (await ReadAsync(added[0], cancellationToken)).Contains(Words, StringComparison.Ordinal),
                Describe(restored.Problems));
        }

        // From one server to another: a backup of an added one, on the one of this computer.
        var copy = (await Backups.ListAsync(cancellationToken)).First(backup => backup.Version == "connection-limited" && backup.Reason == BackupReason.Asked);
        await Databases.RemoveAsync(server, "shop", cancellationToken);
        var brought = await Backups.RestoreAsync(server, copy, cancellationToken);
        _report.Check("a backup of an added one can be restored on the one of this computer",
            brought.IsSuccess && (await ReadAsync(server, cancellationToken)).Contains(Words, StringComparison.Ordinal), Describe(brought.Problems));

        _report.Check("the schedule leaves those alone that are not to be saved",
            await Backups.RunDueAsync(cancellationToken) is null or { Made: <= 1 } && !(await Backups.ListAsync(cancellationToken)).Any(backup => backup.Version.StartsWith("connection-", StringComparison.Ordinal) && backup.Reason == BackupReason.Scheduled));

        await Connections.RemoveAsync(root, cancellationToken);
        _report.Check("without it everything is as after the installation", !(await Databases.ListAsync(await InstalledAsync(subject, cancellationToken), cancellationToken)).IsSuccess);
        await _control.StopAsync(subject, cancellationToken);
    }

    private async Task<DatabaseServer> InstalledAsync(ServiceSubject subject, CancellationToken cancellationToken) =>
        (await Databases.ServerAsync(subject.Installation.PackageId, subject.Installation.Version, cancellationToken))!;

    /// <summary>Saved, emptied, brought back, taken out and read in.</summary>
    private async Task CheckCopyAsync(string name, DatabaseServer server, CancellationToken cancellationToken)
    {
        var saved = await Backups.BackUpAsync(server, "shop", cancellationToken);
        Require(_report.Check($"{name}: backup", saved.Value is not null, Describe(saved.Problems)));
        await SqlAsync(server, "shop", "DELETE FROM notes;", cancellationToken);
        var restored = await Backups.RestoreAsync(server, saved.Value!, cancellationToken);
        _report.Check($"{name}: restore", restored.IsSuccess && (await ReadAsync(server, cancellationToken)).Contains(Words, StringComparison.Ordinal), Describe(restored.Problems));

        var file = Path.Combine(_paths.DataDirectory, $"{name}.sql");
        var exported = await Backups.ExportAsync(server, "shop", file, cancellationToken);
        var imported = await Backups.ImportAsync(server, new DatabaseImport(file, $"from_{name}", DatabaseImportMode.New), null, cancellationToken);
        _report.Check($"{name}: a file goes out and in", exported.IsSuccess && imported.IsSuccess, Describe([.. exported.Problems, .. imported.Problems]));
        var deleted = await Backups.DeleteDatabaseAsync(server, $"from_{name}", cancellationToken);
        _report.Check($"{name}: a database is deleted, and nothing of ours is left",
            deleted.IsSuccess && (await Databases.ListAsync(server, cancellationToken)).Value!.All(one => one is "shop" or "other" or "test"), Describe(deleted.Problems));
    }

    private async Task SqlAsync(DatabaseServer server, string name, string sql, CancellationToken cancellationToken)
    {
        var file = Path.Combine(_paths.DataDirectory, "work.sql");
        await File.WriteAllTextAsync(file, sql, cancellationToken);
        var done = await Databases.LoadAsync(server, name, file, cancellationToken);
        Require(done.IsSuccess || _report.Check("SQL runs", false, Describe(done.Problems)));
    }

    private async Task<string> ReadAsync(DatabaseServer server, CancellationToken cancellationToken)
    {
        var file = Path.Combine(_paths.DataDirectory, "read.sql");
        var saved = await Databases.SaveAsync(server, "shop", file, cancellationToken);
        return saved.IsSuccess ? await File.ReadAllTextAsync(file, cancellationToken) : Describe(saved.Problems);
    }
}
