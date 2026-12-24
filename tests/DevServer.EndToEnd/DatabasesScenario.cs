using System.Diagnostics;
using System.IO.Compression;
using DevServer.Core.Abstractions;
using DevServer.Core.Modules.ServiceManager;
using DevServer.Core.Results;
using Microsoft.Extensions.DependencyInjection;

namespace DevServer.EndToEnd;

/// <summary>A database on each server is backed up, changed and restored (CR-66).</summary>
internal sealed class DatabasesScenario(RunPaths paths, ProcessGroup processes, Report report)
    : Scenario(paths, processes, report)
{
    private const string Words = "مرحبا يا بغداد — \"quotes\", 'more', `ticks`, \\ and 🌙";

    private IDatabases Databases => _services.GetRequiredService<IDatabases>();

    private IDatabaseBackups Backups => _services.GetRequiredService<IDatabaseBackups>();

    private IDatabaseCommands Commands => _services.GetRequiredService<IDatabaseCommands>();

    public override async Task ExecuteAsync(CancellationToken cancellationToken)
    {
        await LoadAsync(cancellationToken);

        foreach (var package in new[] { "mysql", "mariadb", "postgresql" })
        {
            var port = FreePorts(1)[0].ToString();
            var subject = await InstallAsync(package, cancellationToken, changed: new Dictionary<string, string> { ["port"] = port });
            var started = await _control.StartAsync(
                new ServiceStartRequest { Subject = subject, RequestedBy = ServiceRequester.Person }, cancellationToken);
            Require(_report.Check($"{package}: start", started.IsRunning, Describe(started.Problems)));

            await CheckAsync(package, subject, cancellationToken);
            await _control.StopAsync(subject, cancellationToken);
        }

        _report.Check("nothing is due while no server runs", await Backups.RunDueAsync(cancellationToken) is null);
    }

    private async Task CheckAsync(string package, ServiceSubject subject, CancellationToken cancellationToken)
    {
        var server = (await Databases.ServerAsync(subject.Installation.PackageId, subject.Installation.Version, cancellationToken))!;
        var first = await ListAsync(server, cancellationToken);
        var made = await Databases.CreateAsync(server, "My Shop", cancellationToken);
        var second = await Databases.CreateAsync(server, "My Shop", cancellationToken);
        var now = await ListAsync(server, cancellationToken);

        Require(_report.Check($"{package}: databases are made and listed",
            made.Value == "my_shop" && second.Value == "my_shop_2" && now.Contains("my_shop") && now.Contains("my_shop_2") &&
                !now.Any(name => server.Declared.Own.Contains(name)),
            $"{string.Join(", ", first)} -> {string.Join(", ", now)} {Describe(made.Problems)}"));

        // About 25 MB, more than any buffer on the way.
        var text = new string('x', 1000);
        var rows = string.Join(",\n", Enumerable.Range(2, 25).Select(number => $"({number}, '{text}')"));
        await SqlAsync(server, "my_shop",
            $"CREATE TABLE notes (id INT PRIMARY KEY, body TEXT); INSERT INTO notes VALUES (1, '{Words.Replace("'", "''").Replace("\\", package == "postgresql" ? "\\" : "\\\\")}');\n" +
            $"CREATE TABLE big (id INT, body TEXT);\n" + string.Concat(Enumerable.Repeat($"INSERT INTO big VALUES {rows};\n", 1000)), cancellationToken);

        var clock = Stopwatch.StartNew();
        var backup = await Backups.BackUpAsync(server, "my_shop", cancellationToken);
        Require(_report.Check($"{package}: backup", backup.Value is { SizeInBytes: > 1000 }, $"{Seconds(clock)}, {backup.Value?.SizeInBytes} bytes {Describe(backup.Problems)}"));

        await SqlAsync(server, "my_shop", "DROP TABLE notes; CREATE TABLE later (id INT);", cancellationToken);
        clock.Restart();
        var restored = await Backups.RestoreAsync(server, backup.Value!, cancellationToken);
        var after = await ReadAsync(server, "my_shop", cancellationToken);
        Require(_report.Check($"{package}: restore gives back every row and every letter",
            restored.IsSuccess && after.Contains("مرحبا يا بغداد", StringComparison.Ordinal) && after.Contains("🌙", StringComparison.Ordinal) &&
                !after.Contains("later", StringComparison.Ordinal) && after.Length > 24_000_000,
            $"{Seconds(clock)}, {after.Length} characters {Describe(restored.Problems)}"));

        _report.Check($"{package}: what was replaced is kept",
            (await Backups.ListAsync(cancellationToken)).Any(entry => entry.Reason == BackupReason.BeforeRestore && entry.Database == "my_shop"));

        // What the database itself was made with, which the text of a dump does not hold.
        var odd = (await Databases.CreateAsync(server, "Odd", cancellationToken)).Value!;
        await SqlAsync(server, odd, "CREATE TABLE plain (id INT);" +
            (package == "postgresql" ? "" : $" ALTER DATABASE {odd} CHARACTER SET latin1 COLLATE latin1_german2_ci;"), cancellationToken);
        var oddBackup = (await Backups.BackUpAsync(server, odd, cancellationToken)).Value!;
        var oddRestored = await Backups.RestoreAsync(server, oddBackup, cancellationToken);
        var oddNote = await Commands.NoteAsync(oddBackup.File, cancellationToken);
        await ReadAsync(server, odd, cancellationToken);
        _report.Check($"{package}: a restore keeps the database's own character set and sort order",
            oddRestored is { IsSuccess: true, Problems.Count: 0 } && oddNote is not null &&
                oddNote == await Commands.NoteAsync(Path.Combine(_paths.DataDirectory, "read.sql.gz"), cancellationToken), oddNote ?? "nothing was kept");
        await Databases.RemoveAsync(server, odd, cancellationToken);

        // One that ends early, and one whose text the server refuses.
        var cut = Copy(backup.Value!, "2020-01-01 000000Z asked.sql.gz", bytes => bytes[..(bytes.Length / 2)]);
        var refused = await Backups.RestoreAsync(server, cut, cancellationToken);
        _report.Check($"{package}: a damaged backup is refused before anything is touched",
            refused.Problems[0].Code == ProblemCodes.DatabaseFileUnreadable && await ReadAsync(server, "my_shop", cancellationToken) == after, Describe(refused.Problems));

        var wrong = Copy(backup.Value!, "2020-01-01 000001Z asked.sql.gz", _ => Pack("CREATE TABLE half (id INT);\nTHIS IS NOT SQL;\n"));
        var undone = await Backups.RestoreAsync(server, wrong, cancellationToken);
        var kept = await ReadAsync(server, "my_shop", cancellationToken);
        _report.Check($"{package}: a restore that fails is undone",
            undone.Problems[0].Code == ProblemCodes.DatabaseRestoreUndone && Rows(kept) == Rows(after) && !kept.Contains("half", StringComparison.Ordinal),
            undone.Problems[0].Code);

        // Once the database is gone, its backup brings it back.
        await Databases.RemoveAsync(server, "my_shop", cancellationToken);
        var back = await Backups.RestoreAsync(server, backup.Value!, cancellationToken);
        _report.Check($"{package}: a database that was removed comes back",
            back.IsSuccess && Rows(await ReadAsync(server, "my_shop", cancellationToken)) == Rows(after), Describe(back.Problems));

        var due = await Backups.RunDueAsync(cancellationToken);
        var again = await Backups.RunDueAsync(cancellationToken);
        _report.Check($"{package}: the schedule backs up what has no backup yet, once",
            due is { Failed.Count: 0 } && due.Made == now.Count - 1 && again is null, $"{due?.Made} made {Describe(due?.Failed ?? [])}");
    }

    private async Task<IReadOnlyList<string>> ListAsync(DatabaseServer server, CancellationToken cancellationToken)
    {
        var listed = await Databases.ListAsync(server, cancellationToken);
        Require(listed.IsSuccess || _report.Check("the databases can be listed", false, Describe(listed.Problems)));
        return listed.Value!;
    }

    private async Task SqlAsync(DatabaseServer server, string database, string sql, CancellationToken cancellationToken)
    {
        var file = Path.Combine(_paths.DataDirectory, "work.sql");
        await File.WriteAllTextAsync(file, sql, cancellationToken);
        var done = await Databases.LoadAsync(server, database, file, cancellationToken);
        Require(done.IsSuccess || _report.Check("SQL runs", false, Describe(done.Problems)));
    }

    private async Task<string> ReadAsync(DatabaseServer server, string database, CancellationToken cancellationToken)
    {
        var file = Path.Combine(_paths.DataDirectory, "read.sql.gz");
        var saved = await Databases.SaveAsync(server, database, file, cancellationToken);
        Require(saved.IsSuccess || _report.Check("the database can be read", false, Describe(saved.Problems)));
        await using var packed = new GZipStream(File.OpenRead(file), CompressionMode.Decompress);
        using var reader = new StreamReader(packed);
        var text = await reader.ReadToEndAsync(cancellationToken);

        // The hour it was written, and PostgreSQL's random key.
        return string.Join('\n', text.Split('\n').Where(line =>
            !line.StartsWith("-- Dump completed", StringComparison.Ordinal) && !line.StartsWith("\\restrict", StringComparison.Ordinal) && !line.StartsWith("\\unrestrict", StringComparison.Ordinal)));
    }

    private static int Rows(string dump) => dump.Split("xxxxxxxxxx'").Length + dump.Split("بغداد").Length;

    private static DatabaseBackup Copy(DatabaseBackup backup, string name, Func<byte[], byte[]> change)
    {
        var file = Path.Combine(Path.GetDirectoryName(backup.File)!, name);
        File.WriteAllBytes(file, change(File.ReadAllBytes(backup.File)));
        return backup with { File = file };
    }

    private static byte[] Pack(string text)
    {
        using var stream = new MemoryStream();

        using (var packed = new GZipStream(stream, CompressionMode.Compress))
        {
            packed.Write(System.Text.Encoding.UTF8.GetBytes(text));
        }

        return stream.ToArray();
    }
}
