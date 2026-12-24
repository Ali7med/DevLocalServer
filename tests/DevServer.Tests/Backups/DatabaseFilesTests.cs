using System.IO.Compression;
using System.Text;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Results;
using DevServer.Infrastructure.Databases;
using DevServer.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DevServer.Tests.Backups;

/// <summary>The files that hold backups, and the programs that write and read them (CR-66).</summary>
public sealed class DatabaseFilesTests : IDisposable
{
    private static readonly PackageId Acme = PackageId.TryCreate("acme", out var id) ? id.Value : default;
    private static readonly DateTimeOffset Noon = new(2026, 12, 23, 12, 0, 5, TimeSpan.Zero);

    private readonly TemporaryDirectory _directory = new();
    private readonly DatabaseBackupFiles _files = new(NullLogger<DatabaseBackupFiles>.Instance);
    private readonly DatabaseCommands _commands = new(NullLogger<DatabaseCommands>.Instance);

    public void Dispose() => _directory.Dispose();

    private static void Write(string file, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        using var packed = new GZipStream(File.Create(file), CompressionLevel.Fastest);
        packed.Write(Encoding.UTF8.GetBytes(text));
    }

    [Fact]
    public async Task A_backup_says_in_its_path_everything_about_itself()
    {
        var file = _files.PathFor(_directory.Path, Acme, "8.4.13", "my shop.v2", Noon, BackupReason.Scheduled);
        Write(file, "data");
        var second = _files.PathFor(_directory.Path, Acme, "8.4.13", "my shop.v2", Noon, BackupReason.Scheduled);
        Write(second, "data");
        File.WriteAllText(Path.Combine(_directory.Path, "notes.sql.gz"), "not one of ours");
        File.WriteAllText(Path.Combine(Path.GetDirectoryName(file)!, "mine.sql.gz"), "not one of ours");

        Assert.NotEqual(file, second);

        var found = await _files.ListAsync(_directory.Path);

        Assert.Equal(2, found.Count);
        Assert.All(found, backup =>
        {
            Assert.Equal((Acme, "8.4.13", "my shop.v2", Noon, BackupReason.Scheduled),
                (backup.PackageId, backup.Version, backup.Database, backup.TakenAt, backup.Reason));
            Assert.True(backup.SizeInBytes > 0);
        });
    }

    [Fact]
    public async Task A_folder_that_is_not_there_holds_no_backups() =>
        Assert.Empty(await _files.ListAsync(Path.Combine(_directory.Path, "nothing")));

    [Fact]
    public async Task A_backup_that_was_cut_short_or_changed_is_not_whole()
    {
        var file = _directory.File("a.sql.gz");
        var text = string.Concat(Enumerable.Range(0, 20000).Select(number => $"row {number}\n"));
        Write(file, text);
        Assert.True(await _files.IsWholeAsync(file));

        var bytes = await File.ReadAllBytesAsync(file);
        await File.WriteAllBytesAsync(file, bytes[..^20]);
        Assert.False(await _files.IsWholeAsync(file));

        await File.WriteAllTextAsync(file, "this is no backup at all, only text");
        Assert.False(await _files.IsWholeAsync(file));

        Write(file, string.Empty);
        Assert.False(await _files.IsWholeAsync(file));
        Assert.False(await _files.IsWholeAsync(_directory.File("missing")));
    }

    private DatabaseCommandRequest Program(string script, params string[] arguments)
    {
        var file = _directory.File("program.bat");
        File.WriteAllText(file, "@echo off\r\n" + script);
        return new DatabaseCommandRequest(new DatabaseCommand(file, arguments), new Dictionary<string, string> { ["GREETING"] = "hello" });
    }

    [Fact]
    public async Task What_a_program_writes_is_saved_and_given_back()
    {
        var file = Path.Combine(_directory.Path, "deep", "er", "saved.sql.gz");

        Assert.True((await _commands.SaveAsync(Program("echo %GREETING% %1\r\n", "world"), file)).IsSuccess);
        Assert.Equal("hello world", (await _commands.RunAsync(Program("echo %GREETING% %1\r\n", "world"))).Value!.Trim());

        // findstr copies what it is given to a file.
        var copy = _directory.File("copy.txt");
        Assert.True((await _commands.LoadAsync(Program($"findstr \"^\" > \"{copy}\"\r\n"), file)).IsSuccess);
        Assert.Equal("hello world", File.ReadAllText(copy).Trim());

        var plain = _directory.File("plain.sql");
        File.WriteAllText(plain, "plain text\r\n");
        Assert.True((await _commands.LoadAsync(Program($"findstr \"^\" > \"{copy}\"\r\n"), plain)).IsSuccess);
        Assert.Equal("plain text", File.ReadAllText(copy).Trim());
    }

    [Theory]
    [InlineData("")]
    [InlineData("/*M!999999\\- enable the sandbox mode */ \n")]
    public async Task A_note_stays_with_the_file_and_never_reaches_the_program(string firstLine)
    {
        var written = _directory.File("written.txt");
        File.WriteAllText(written, firstLine + "hello\n");
        var file = _directory.File("noted.sql.gz");
        var copy = _directory.File("copy.txt");

        Assert.True((await _commands.SaveAsync(Program($"type \"{written}\"\r\n"), file, "charset=utf8mb4; collation=utf8mb4_bin")).IsSuccess);

        Assert.Equal("charset=utf8mb4; collation=utf8mb4_bin", await _commands.NoteAsync(file));
        Assert.True(await _files.IsWholeAsync(file));
        Assert.True((await _commands.LoadAsync(Program($"findstr \"^\" > \"{copy}\"\r\n"), file)).IsSuccess);
        Assert.Equal("hello", File.ReadAllText(copy).Trim());
    }

    [Fact]
    public async Task A_file_without_a_note_has_none()
    {
        var file = _directory.File("old.sql.gz");
        Write(file, "-- dump\nCREATE TABLE a (id INT);\n");
        Assert.Null(await _commands.NoteAsync(file));
        Assert.Null(await _commands.NoteAsync(_directory.File("missing.sql.gz")));

        // Nothing but the note is no backup: read into a server it would leave an empty database.
        Assert.True((await _commands.SaveAsync(Program("exit /b 0\r\n"), file, "charset=utf8mb4")).IsSuccess);
        Assert.False(await _files.IsWholeAsync(file));
    }

    [Fact]
    public async Task A_program_that_fails_leaves_no_file_and_says_why()
    {
        var file = _directory.File("saved.sql.gz");
        File.WriteAllText(file, "the one before");

        var result = await _commands.SaveAsync(Program("echo some data\r\necho no such database 1>&2\r\nexit /b 2\r\n"), file);

        Assert.Equal(ProblemCodes.DatabaseCommandFailed, Assert.Single(result.Problems).Code);
        Assert.Equal("no such database", result.Problems[0].Detail);
        Assert.Equal("the one before", File.ReadAllText(file));
        Assert.Empty(Directory.GetFiles(_directory.Path, "*.tmp"));
    }

    [Fact]
    public async Task A_program_that_stops_reading_early_is_not_waited_for()
    {
        var file = _directory.File("large.sql");
        File.WriteAllText(file, new string('x', 2_000_000));

        var result = await _commands.LoadAsync(Program("exit /b 1\r\n"), file).WaitAsync(TimeSpan.FromSeconds(20));

        Assert.Equal(ProblemCodes.DatabaseCommandFailed, Assert.Single(result.Problems).Code);
    }

    [Fact]
    public async Task A_program_that_is_not_there_is_named()
    {
        var request = new DatabaseCommandRequest(new DatabaseCommand(_directory.File("dumper.exe"), []), new Dictionary<string, string>());

        var result = await _commands.RunAsync(request);

        Assert.Equal((ProblemCodes.DatabaseProgramMissing, "dumper"), (result.Problems[0].Code, result.Problems[0].Component));
    }
}
