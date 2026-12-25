using System.Text;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Infrastructure.Logging;
using DevServer.Packages.Declarations;
using DevServer.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DevServer.Tests.Logging;

/// <summary>Finding and reading logs another program has open (CR-63).</summary>
public sealed class LogFilesTests : IDisposable
{
    private readonly TemporaryDirectory _directory = new();
    private readonly TestAppPaths _paths;
    private readonly string _path;

    public LogFilesTests()
    {
        _paths = new TestAppPaths(_directory);
        _paths.EnsureDirectories();
        _path = Path.Combine(_directory.Path, "error.log");
    }

    public void Dispose() => _directory.Dispose();

    private static PackageCatalogProvider Shipped() => ShippedDeclarations.Provider();

    private LogFiles Files() => new(new DeclaredLogSource(Shipped()), _paths, NullLogger<LogFiles>.Instance);

    private InstallationRecord Installed(string package, string? data = null)
    {
        Assert.True(PackageId.TryCreate(package, out var id));

        return new InstallationRecord
        {
            PackageId = id.Value,
            Version = "1.2.3",
            InstallRoot = Path.Combine(_directory.Path, package),
            DataDirectory = data,
            DeclarationRevision = "1",
            InstalledAt = DateTimeOffset.UnixEpoch,
            CreatedPaths = [],
        };
    }

    private static void Write(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    [Fact]
    public async Task Colours_of_a_terminal_are_left_out()
    {
        Write(_path, "\u001b[33m[watcher] started\u001b[39m\r\n\u001b[1;31merror\u001b[0m [1] in\u001b[K line 3\n");

        Assert.Equal(["[watcher] started", "error [1] in line 3"], (await Files().ReadAsync(_path))!.Lines);
    }

    [Fact]
    public async Task Signs_that_control_a_terminal_or_turn_the_writing_around_are_left_out()
    {
        Write(_path, "a\u001b]0;title\u0007b\u0000c\u0008\td\u009b\u001bM\n\u202egnp.exe\u202c \u2066x\u2069\u200f\nقائمة فارغة\n");

        Assert.Equal(["abc\td", "gnp.exe x", "قائمة فارغة"], (await Files().ReadAsync(_path))!.Lines);
    }

    [Fact]
    public async Task A_line_that_never_ends_is_cut()
    {
        Write(_path, $"{new string('[', 900_000)}\nnext\n");

        var lines = (await Files().ReadAsync(_path))!.Lines;

        Assert.Equal((PlainLine.MostLetters + 1, "next"), (lines[0].Length, lines[1]));
        var clock = System.Diagnostics.Stopwatch.StartNew();
        DevServer.App.Presentation.LogLevelText.Of(lines);
        Assert.InRange(clock.ElapsedMilliseconds, 0, 5_000);
    }

    [Fact]
    public async Task A_web_server_has_its_errors_its_requests_and_its_service()
    {
        var nginx = Installed("nginx");
        Write(Path.Combine(nginx.InstallRoot, "logs", "error.log"), "x");
        Write(Path.Combine(nginx.InstallRoot, "logs", "access.log"), "x");
        Write(Path.Combine(_paths.LogDirectory, "services", ServiceName.Derive(nginx.PackageId, nginx.Version).Value + ".log"), "x");

        Assert.Equal(
            [LogKind.Errors, LogKind.Requests, LogKind.Service],
            (await Files().OfAsync(nginx)).Select(log => log.Kind));
    }

    [Fact]
    public async Task A_log_named_after_the_computer_is_found_in_the_data_and_the_newest_one_counts()
    {
        var data = Path.Combine(_directory.Path, "databases");
        Write(Path.Combine(data, "OLD-NAME.err"), "x");
        Write(Path.Combine(data, "THIS-PC.err"), "x");
        File.SetLastWriteTimeUtc(Path.Combine(data, "OLD-NAME.err"), DateTime.UtcNow.AddDays(-1));

        var log = Assert.Single(await Files().OfAsync(Installed("mysql", data)));

        Assert.Equal(Path.Combine(data, "THIS-PC.err"), log.Path);
    }

    [Fact]
    public async Task A_log_that_was_never_written_is_not_listed()
    {
        Assert.Empty(await Files().OfAsync(Installed("nginx")));

        // A database that has no data folder on its record.
        Assert.Empty(await Files().OfAsync(Installed("mysql")));
    }

    [Fact]
    public async Task A_log_is_read_while_its_program_writes_it_and_then_only_what_is_new()
    {
        await using var writer = new FileStream(_path, FileMode.Create, FileAccess.Write, FileShare.Read);

        async Task Append(string text)
        {
            await writer.WriteAsync(Encoding.UTF8.GetBytes(text));
            await writer.FlushAsync();
        }

        await Append("one\r\nملف\r\nthr");
        var first = (await Files().ReadAsync(_path))!;

        Assert.Equal(["one", "ملف", "thr"], first.Lines);
        Assert.True(first.IsUnfinished);
        Assert.False(first.IsPartial);
        Assert.Equal(first.Stamp, Files().StampOf(_path));

        await Append("ee\nfour\n");
        Assert.NotEqual(first.Stamp, Files().StampOf(_path));

        var second = (await Files().ReadAsync(_path, first.End))!;

        // The line that was not finished comes again, whole.
        Assert.Equal(["three", "four"], second.Lines);
        Assert.False(second.IsUnfinished);
        Assert.False(second.StartedAgain);

        var third = (await Files().ReadAsync(_path, second.End))!;
        Assert.Empty(third.Lines);
    }

    [Fact]
    public async Task A_log_that_was_started_again_is_read_from_its_beginning()
    {
        await File.WriteAllTextAsync(_path, "a long line from before\n");
        var before = (await Files().ReadAsync(_path))!;

        await File.WriteAllTextAsync(_path, "new\n");
        var after = (await Files().ReadAsync(_path, before.End))!;

        Assert.True(after.StartedAgain);
        Assert.Equal(["new"], after.Lines);
    }

    [Fact]
    public async Task Of_a_long_log_only_whole_lines_from_the_end_are_read()
    {
        await File.WriteAllLinesAsync(_path, Enumerable.Range(0, 60_000).Select(number => $"line {number} {new string('x', 40)}"));

        var tail = (await Files().ReadAsync(_path))!;

        Assert.True(tail.IsPartial);
        Assert.Equal(LogFiles.MostLines, tail.Lines.Count);
        Assert.StartsWith("line 59999 ", tail.Lines[^1], StringComparison.Ordinal);
        Assert.All(tail.Lines, line => Assert.StartsWith("line ", line, StringComparison.Ordinal));
    }

    [Fact]
    public async Task One_line_longer_than_what_is_read_is_shown_by_its_end()
    {
        await File.WriteAllTextAsync(_path, new string('x', LogFiles.MostBytes * 2) + "end\nlast\n");

        Assert.Equal(["last"], (await Files().ReadAsync(_path))!.Lines);
    }

    [Fact]
    public async Task A_log_that_is_gone_is_said_and_not_thrown()
    {
        Assert.Null(await Files().ReadAsync(_path));
        Assert.Null(Files().StampOf(_path));
    }

    [Theory]
    [InlineData("C:/Windows/x.log")]
    [InlineData("{root}/../x.log")]
    [InlineData("logs/x.log")]
    public void A_log_outside_the_installation_is_refused(string file)
    {
        var shipped = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Content", "Declarations", "nginx.json"));
        const string Declared = "{ \"kind\": \"errors\", \"file\": \"{root}/logs/error.log\" }";
        Assert.Contains(Declared, shipped, StringComparison.Ordinal);

        Assert.False(DeclarationParser.Parse(
            shipped.Replace(Declared, $"{{ \"kind\": \"errors\", \"file\": \"{file}\" }}", StringComparison.Ordinal), "nginx").IsSuccess);
    }
}
