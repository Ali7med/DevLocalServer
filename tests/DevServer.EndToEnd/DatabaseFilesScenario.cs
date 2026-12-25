using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using DevServer.Core.Abstractions;
using DevServer.Core.Modules.ServiceManager;
using DevServer.Core.Results;
using Microsoft.Extensions.DependencyInjection;

namespace DevServer.EndToEnd;

/// <summary>Databases are created, filled from files made elsewhere, exported and deleted, on MySQL and MariaDB.</summary>
internal sealed class DatabaseFilesScenario(RunPaths paths, ProcessGroup processes, Report report)
    : Scenario(paths, processes, report)
{
    private const string Words = "مرحبا يا بغداد — it''s; USE `x`; \\\\ and 🌙";

    /// <summary>What a dump of one database called client_shop looks like, made by phpMyAdmin or with --databases.</summary>
    private const string Dump = $"""
        -- phpMyAdmin SQL Dump
        SET SQL_MODE = "NO_AUTO_VALUE_ON_ZERO";
        /*!40101 SET NAMES utf8mb4 */;
        /*!40000 DROP DATABASE IF EXISTS `client_shop`*/;
        CREATE DATABASE /*!32312 IF NOT EXISTS*/ `client_shop` /*!40100 DEFAULT CHARACTER SET utf8mb4 */;
        USE `client_shop`;
        CREATE TABLE `notes` (`id` int NOT NULL AUTO_INCREMENT PRIMARY KEY, `body` text) DEFAULT CHARSET=utf8mb4;
        INSERT INTO `notes` (`body`) VALUES ('{Words}');
        DELIMITER $$
        CREATE PROCEDURE `make` () BEGIN SELECT 1; SELECT 2; END$$
        DELIMITER ;

        """;

    private IDatabases Databases => _services.GetRequiredService<IDatabases>();

    private IDatabaseBackups Backups => _services.GetRequiredService<IDatabaseBackups>();

    public override async Task ExecuteAsync(CancellationToken cancellationToken)
    {
        await LoadAsync(cancellationToken);

        foreach (var package in new[] { "mysql", "mariadb" })
        {
            var port = FreePorts(1)[0].ToString();
            var subject = await InstallAsync(package, cancellationToken, changed: new Dictionary<string, string> { ["port"] = port });
            var started = await _control.StartAsync(
                new ServiceStartRequest { Subject = subject, RequestedBy = ServiceRequester.Person }, cancellationToken);
            Require(_report.Check($"{package}: start", started.IsRunning, Describe(started.Problems)));

            await CheckAsync(package, subject, cancellationToken);
            await _control.StopAsync(subject, cancellationToken);
        }
    }

    private async Task CheckAsync(string package, ServiceSubject subject, CancellationToken cancellationToken)
    {
        var server = (await Databases.ServerAsync(subject.Installation.PackageId, subject.Installation.Version, cancellationToken))!;

        // Somebody's own, whose name the dump mentions.
        await MakeAsync(server, "client_shop", "CREATE TABLE mine (id INT);", cancellationToken);
        var mine = await ReadAsync(server, "client_shop", cancellationToken);

        var made = await Databases.MakeAsync(server, "empty", cancellationToken);
        _report.Check($"{package}: a database is created and is empty",
            made.IsSuccess && (await Databases.IsEmptyAsync(server, "empty", cancellationToken)).Value && !(await Databases.IsEmptyAsync(server, "client_shop", cancellationToken)).Value,
            Describe(made.Problems));

        // The same file as it is, compressed, and in a zip with something else beside it.
        var plain = Write("client.sql", Encoding.UTF8.GetBytes(Dump));
        var packed = Write("client.sql.gz", Pack(Dump));
        var zip = Path.Combine(_paths.DataDirectory, "client.zip");
        File.Delete(zip);

        using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
        {
            archive.CreateEntryFromFile(packed, "readme.txt");
            archive.CreateEntryFromFile(plain, "site/client.sql");
        }

        foreach (var (file, name) in new[] { (plain, "from_sql"), (packed, "from_gz"), (zip, "from_zip") })
        {
            var result = await ImportAsync(server, file, name, DatabaseImportMode.New, cancellationToken);
            var text = result.IsSuccess ? await ReadAsync(server, name, cancellationToken) : string.Empty;
            Require(_report.Check($"{package}: {Path.GetFileName(file)} goes into a new database, with every letter and the procedure",
                result.Problems is [{ Code: ProblemCodes.DatabaseFileFromAnother, Component: "client_shop" }] &&
                    text.Contains("مرحبا يا بغداد — it", StringComparison.Ordinal) && text.Contains("🌙", StringComparison.Ordinal) && text.Contains("PROCEDURE `make`", StringComparison.Ordinal),
                Describe(result.Problems)));
        }

        _report.Check($"{package}: the database the file names is not touched",
            await ReadAsync(server, "client_shop", cancellationToken) == mine);

        // Half way: the first statements succeed.
        var before = await ReadAsync(server, "from_sql", cancellationToken);
        var bad = Write("bad.sql", "DROP TABLE IF EXISTS notes;\nCREATE TABLE half (id INT);\nINSERT INTO nothing VALUES (1);\n"u8.ToArray());

        foreach (var mode in new[] { DatabaseImportMode.Replace, DatabaseImportMode.Add })
        {
            var failed = await ImportAsync(server, bad, "from_sql", mode, cancellationToken);
            _report.Check($"{package}: an import that fails half way is put back, {mode}",
                failed.Problems is [{ Code: ProblemCodes.DatabaseImportPutBack, Detail: { } said }, ..] && said.Contains("line 3", StringComparison.Ordinal) &&
                    await ReadAsync(server, "from_sql", cancellationToken) == before,
                Describe(failed.Problems));
        }

        var gone = await ImportAsync(server, bad, "from_bad", DatabaseImportMode.New, cancellationToken);
        _report.Check($"{package}: a new database is taken away when its import fails",
            gone.Problems[0].Code == ProblemCodes.DatabaseImportUndone && !await IsThereAsync(server, "from_bad", cancellationToken), Describe(gone.Problems));

        // About 100 MB, stopped once the server has begun with it.
        var large = Path.Combine(_paths.DataDirectory, "large.sql");
        var rows = string.Join(",", Enumerable.Range(0, 1000).Select(_ => $"(NULL,'{new string('x', 1000)}')"));
        await using (var writer = new StreamWriter(large))
        {
            await writer.WriteLineAsync("DROP TABLE IF EXISTS notes; CREATE TABLE notes (id INT AUTO_INCREMENT PRIMARY KEY, body TEXT);");

            for (var statement = 0; statement < 100; statement++)
            {
                await writer.WriteLineAsync($"INSERT INTO notes VALUES {rows};");
            }
        }

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var stopped = await Backups.ImportAsync(
            server, new DatabaseImport(large, "from_sql", DatabaseImportMode.Replace),
            new When(progress => progress is { Stage: DatabaseImportStage.Importing } && progress.Read > progress.Total / 5, stop.Cancel), stop.Token);
        _report.Check($"{package}: an import that is stopped is put back",
            stopped.IsCancelled && await ReadAsync(server, "from_sql", cancellationToken) == before && (await Backups.UnfinishedAsync(cancellationToken)).Count == 0,
            Describe(stopped.Problems));

        var clock = Stopwatch.StartNew();
        var whole = await ImportAsync(server, large, "from_large", DatabaseImportMode.New, cancellationToken);
        _report.Check($"{package}: a large file is imported", whole.IsSuccess, $"{new FileInfo(large).Length / 1048576} MB in {Seconds(clock)} {Describe(whole.Problems)}");

        // Out and in again, in both forms.
        foreach (var name in new[] { "out.sql", "out.sql.gz" })
        {
            var file = Path.Combine(_paths.DataDirectory, name);
            var exported = await Backups.ExportAsync(server, "from_sql", file, cancellationToken);
            var again = exported.IsSuccess ? await ImportAsync(server, file, "from_sql", DatabaseImportMode.Replace, cancellationToken) : exported;
            _report.Check($"{package}: {name} is exported and imported again",
                again is { IsSuccess: true, Problems.Count: 0 } && await ReadAsync(server, "from_sql", cancellationToken) == before, Describe(again.Problems));
        }

        foreach (var (what, text, code) in new[]
        {
            ("holds two databases", "USE one;\nCREATE TABLE a (id INT);\nUSE two;\nCREATE TABLE a (id INT);\n", ProblemCodes.DatabaseFileSeveral),
            ("writes into another database by name", "INSERT INTO client_shop.mine VALUES (1);\n", ProblemCodes.DatabaseFileTied),
            ("writes a file of its own", "SELECT 'x' INTO OUTFILE 'x.bat';\n", ProblemCodes.DatabaseFileBeyond),
            ("starts a program", "\\! echo here\nSELECT 1;\n", ProblemCodes.DatabaseFileCommands),
            ("ends in the middle", "INSERT INTO notes (body) VALUES ('one", ProblemCodes.DatabaseFileCutShort),
        })
        {
            var refused = await ImportAsync(server, Write("odd.sql", Encoding.UTF8.GetBytes(text)), "from_sql", DatabaseImportMode.Replace, cancellationToken);
            _report.Check($"{package}: a file that {what} is refused before anything is touched",
                refused.Problems[0].Code == code && await ReadAsync(server, "from_sql", cancellationToken) == before, Describe(refused.Problems));
        }

        var deleted = await Backups.DeleteDatabaseAsync(server, "from_sql", cancellationToken);
        var isGone = !await IsThereAsync(server, "from_sql", cancellationToken);
        var restored = deleted.Value is { } backup ? await Backups.RestoreAsync(server, backup, cancellationToken) : OperationResult.Cancelled();
        _report.Check($"{package}: a deleted database is gone, and its backup brings all of it back",
            deleted.Value?.Reason == BackupReason.BeforeDelete && isGone && restored.IsSuccess && await ReadAsync(server, "from_sql", cancellationToken) == before,
            Describe([.. deleted.Problems, .. restored.Problems]));
    }

    private Task<OperationResult> ImportAsync(
        DatabaseServer server, string file, string database, DatabaseImportMode mode, CancellationToken cancellationToken) =>
        Backups.ImportAsync(server, new DatabaseImport(file, database, mode), cancellationToken: cancellationToken);

    private async Task MakeAsync(DatabaseServer server, string name, string sql, CancellationToken cancellationToken)
    {
        var made = await Databases.MakeAsync(server, name, cancellationToken);
        var filled = await Databases.LoadAsync(server, name, Write("work.sql", Encoding.UTF8.GetBytes(sql)), cancellationToken);
        Require((made.IsSuccess && filled.IsSuccess) || _report.Check($"{name} can be made", false, Describe([.. made.Problems, .. filled.Problems])));
    }

    private async Task<bool> IsThereAsync(DatabaseServer server, string name, CancellationToken cancellationToken) =>
        (await Databases.ListAsync(server, cancellationToken)).Value!.Contains(name);

    private async Task<string> ReadAsync(DatabaseServer server, string database, CancellationToken cancellationToken)
    {
        var file = Path.Combine(_paths.DataDirectory, "read.sql");
        var saved = await Databases.SaveAsync(server, database, file, cancellationToken);
        Require(saved.IsSuccess || _report.Check("the database can be read", false, Describe(saved.Problems)));

        // Without the comments, which hold the hour and the name.
        return string.Join('\n', File.ReadLines(file).Where(line => !line.StartsWith("--", StringComparison.Ordinal)));
    }

    private string Write(string name, byte[] content)
    {
        var file = Path.Combine(_paths.DataDirectory, name);
        File.WriteAllBytes(file, content);

        return file;
    }

    private static byte[] Pack(string text)
    {
        using var stream = new MemoryStream();

        using (var packed = new GZipStream(stream, CompressionMode.Compress))
        {
            packed.Write(Encoding.UTF8.GetBytes(text));
        }

        return stream.ToArray();
    }

    /// <summary>Does something the first time an import is where it says.</summary>
    private sealed class When(Func<DatabaseImportProgress, bool> isThere, Action then) : IProgress<DatabaseImportProgress>
    {
        private bool _isDone;

        public void Report(DatabaseImportProgress value)
        {
            if (!_isDone && isThere(value))
            {
                _isDone = true;
                then();
            }
        }
    }
}
