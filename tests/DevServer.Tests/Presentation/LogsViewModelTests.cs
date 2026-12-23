using DevServer.App.Presentation;
using DevServer.App.ViewModels;
using DevServer.App.Resources;
using DevServer.Core.Modules.ProjectManager;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DevServer.Tests.Presentation;

/// <summary>The Logs page (CR-63).</summary>
public sealed class LogsViewModelTests
{
    private readonly Files _files = new();
    private readonly FakeDialogService _dialogs = new();

    private static PackageId Id(string value)
    {
        Assert.True(PackageId.TryCreate(value, out var id));
        return id.Value;
    }

    private static PackageSummary Package(string id, string name) => new()
    {
        PackageId = Id(id),
        Name = name,
        Type = PackageType.WebServer,
        Revision = "1",
        Versions = [],
    };

    private LogsViewModel Page(params string[] versions) => new(
        _files,
        new FakePackageIndexSource { Packages = [Package("nginx", "nginx")] },
        new FakeVersionManager
        {
            Installed = new Dictionary<PackageId, IReadOnlyList<InstallationRecord>>
            {
                [Id("nginx")] = [.. versions.Select(version => FakeVersionManager.Record(Id("nginx"), version))],
            },
        },
        _projects,
        _processes,
        _dialogs,
        NullLogger<LogsViewModel>.Instance);

    private readonly FakeProjectOperations _projects = new();
    private readonly FakeProjectProcesses _processes = new();

    private async Task<LogsViewModel> Loaded()
    {
        var page = Page("1.0");
        await page.LoadCommand.ExecuteAsync(null);
        await page.Reading;
        return page;
    }

    [Fact]
    public async Task The_first_log_is_open_and_every_line_is_there()
    {
        _files.Text = "2026/12/23 [error] 1#1: broke\nfine\n";
        var page = await Loaded();

        Assert.Equal("\u2066nginx 1.0\u2069", page.Selected!.Title);
        Assert.Equal(["2026/12/23 [error] 1#1: broke", "fine"], page.Lines.Select(line => line.Text));
        Assert.False(page.HasNote);
        Assert.False(page.IsEmpty);
    }

    [Fact]
    public async Task What_runs_with_a_project_has_its_log_here_too()
    {
        Assert.True(ProjectType.TryCreate("laravel", out var type));
        await _projects.RegisterAsync(new ProjectRegistrationRequest { Name = "Shop", Location = @"D:\shop", Type = type.Value });
        _processes.Processes.Add(new ProjectProcess { Id = "queue", Command = "php artisan queue:work", IsOn = true });
        _processes.Processes.Add(new ProjectProcess { Id = "schedule", Command = "php artisan schedule:work", IsOn = false });

        var page = await Loaded();

        Assert.Equal($"\u2066Shop: {Strings.Process_Queue}\u2069", page.Sources[^1].Title);
        Assert.Equal(2, page.Sources.Count);
    }

    [Fact]
    public async Task Two_versions_that_write_one_file_are_one_log()
    {
        var page = Page("1.0", "2.0");
        await page.LoadCommand.ExecuteAsync(null);

        Assert.Single(page.Sources);
    }

    [Fact]
    public async Task With_nothing_installed_the_page_says_so_once_it_has_looked()
    {
        var page = Page();
        Assert.False(page.IsEmpty);

        await page.LoadCommand.ExecuteAsync(null);

        Assert.True(page.IsEmpty);
        Assert.Null(page.Selected);
    }

    [Fact]
    public async Task The_filter_and_the_search_narrow_the_lines_together()
    {
        _files.Text = "[error] disk\n[warn] disk\ndisk\n[error] net\n";
        var page = await Loaded();

        page.ShowsProblems = true;
        Assert.Equal(3, page.Lines.Count);

        page.Search = " DISK ";
        Assert.Equal(["[error] disk", "[warn] disk"], page.Lines.Select(line => line.Text));

        page.ShowsErrors = true;
        Assert.Equal(["[error] disk"], page.Lines.Select(line => line.Text));

        page.Search = "nothing";
        Assert.Empty(page.Lines);
        Assert.True(page.HasNote);
        Assert.False(page.CopyCommand.CanExecute(null));
    }

    [Fact]
    public async Task New_lines_join_the_ones_on_screen_and_obey_the_filter()
    {
        _files.Text = "[error] one\n";
        var page = await Loaded();
        page.ShowsErrors = true;
        var lines = page.Lines;

        _files.Text += "fine\n[error] two\n#0 where it was\n";
        await page.FollowAsync();

        // The same list: a new one would lose what is selected and where it is scrolled to.
        Assert.Same(lines, page.Lines);
        Assert.Equal(["[error] one", "[error] two", "#0 where it was"], page.Lines.Select(line => line.Text));
    }

    [Fact]
    public async Task A_trace_that_arrives_after_its_error_belongs_to_it()
    {
        _files.Text = "PHP Fatal error:  Uncaught\n";
        var page = await Loaded();
        page.ShowsErrors = true;

        _files.Text += "Stack trace:\n#0 {main}\n[1 UTC] PHP Stack trace:\n[1 UTC] PHP   1. {main}() a.php:0\nfine\n";
        await page.FollowAsync();

        Assert.Equal(5, page.Lines.Count);
    }

    [Fact]
    public async Task A_line_that_was_not_finished_is_replaced_by_the_whole_one()
    {
        _files.Text = "one\n[err";
        var page = await Loaded();

        _files.Text += "or] two\n";
        await page.FollowAsync();

        Assert.Equal(["one", "[error] two"], page.Lines.Select(line => line.Text));
        Assert.Equal(LogLineLevel.Error, page.Lines[^1].Level);
    }

    [Fact]
    public async Task An_unchanged_log_is_not_read_again()
    {
        _files.Text = "one\n";
        var page = await Loaded();
        var reads = _files.Reads;

        await page.FollowAsync();
        await page.FollowAsync();

        Assert.Equal(reads, _files.Reads);
    }

    [Fact]
    public async Task Clearing_hides_what_was_there_and_shows_what_comes_and_leaves_the_file_alone()
    {
        _files.Text = "one\n";
        var page = await Loaded();

        page.ClearCommand.Execute(null);
        Assert.Empty(page.Lines);
        Assert.True(page.HasNote);

        _files.Text += "two\n";
        await page.FollowAsync();

        Assert.Equal(["two"], page.Lines.Select(line => line.Text));
        Assert.Equal("one\ntwo\n", _files.Text);
    }

    [Fact]
    public async Task A_log_started_again_replaces_what_was_there()
    {
        _files.Text = "one\ntwo\n";
        var page = await Loaded();

        _files.Text = "new\n";
        await page.FollowAsync();

        Assert.Equal(["new"], page.Lines.Select(line => line.Text));
    }

    [Fact]
    public async Task What_is_copied_is_the_choice_in_the_order_of_the_log_or_everything()
    {
        _files.Text = "one\ntwo\ntwo\nthree\n";
        var page = await Loaded();

        page.CopyCommand.Execute(new List<LogLineItem> { page.Lines[3], page.Lines[1] });
        page.CopyCommand.Execute(new List<LogLineItem>());

        Assert.Equal(
            [string.Join(Environment.NewLine, "two", "three"), string.Join(Environment.NewLine, "one", "two", "two", "three")],
            _dialogs.Copied);
    }

    [Fact]
    public async Task A_log_that_cannot_be_read_is_said_and_tried_again()
    {
        _files.Text = null;
        var page = await Loaded();
        Assert.NotEmpty(page.StatusMessage);

        _files.Text = "one\n";
        await page.FollowAsync();

        Assert.Empty(page.StatusMessage);
        Assert.Single(page.Lines);
    }

    [Theory]
    [InlineData("2026/12/23 03:00:00 [error] 12#34: *1 connect() failed", LogLineLevel.Error)]
    [InlineData("2026/12/23 03:00:00 [warn] 12#34: conflicting", LogLineLevel.Warning)]
    [InlineData("[Wed Dec 23 03:00:00.1 2026] [proxy_fcgi:error] [pid 1:tid 2] AH01079", LogLineLevel.Error)]
    [InlineData("[Wed Dec 23 03:00:00.1 2026] [core:notice] [pid 1:tid 2] AH00094", LogLineLevel.Normal)]
    [InlineData("2026-12-23T00:00:00.1Z 0 [ERROR] [MY-010262] [Server] Can't start server", LogLineLevel.Error)]
    [InlineData("2026-12-23T00:00:00.1Z 0 [Warning] [MY-010068] [Server] CA certificate", LogLineLevel.Warning)]
    [InlineData("2026-12-23T00:00:00.1Z 0 [System] [MY-010931] [Server] ready for connections", LogLineLevel.Normal)]
    [InlineData("2026-12-23 03:00:00.1 +03 [77] ERROR:  relation \"x\" does not exist", LogLineLevel.Error)]
    [InlineData("2026-12-23 03:00:00.1 +03 [77] LOG:  database system is ready", LogLineLevel.Normal)]
    [InlineData("[23-Dec-2026 00:00:00 UTC] PHP Fatal error:  Uncaught Exception", LogLineLevel.Error)]
    [InlineData("[23-Dec-2026 00:00:00 UTC] PHP Warning:  Undefined variable $x", LogLineLevel.Warning)]
    [InlineData("127.0.0.1 - - [23/Dec/2026:03:00:00 +0300] \"GET /error: HTTP/1.1\" 200 5", LogLineLevel.Normal)]
    [InlineData("127.0.0.1 - - [23/Dec/2026:03:00:00 +0300] \"GET /x HTTP/1.1\" 404 5", LogLineLevel.Warning)]
    [InlineData("127.0.0.1 - - [23/Dec/2026:03:00:00 +0300] \"GET /x HTTP/1.1\" 502 5", LogLineLevel.Error)]
    [InlineData("2026-12-23 03:00:00.000 +03:00 [Error] 'x' ended with code 1", LogLineLevel.Error)]
    [InlineData("no error here", LogLineLevel.Normal)]
    public void The_words_of_the_common_programs_are_understood(string line, LogLineLevel expected) =>
        Assert.Equal(expected, Assert.Single(LogLevelText.Of([line])));

    /// <summary>One file, kept as text.</summary>
    private sealed class Files : ILogFiles
    {
        public LogFile OfService(ServiceName name) => new(LogKind.Service, $@"C:\logs\{name.Value}.log");

        public string? Text { get; set; } = string.Empty;

        public int Reads { get; private set; }

        public Task<IReadOnlyList<LogFile>> OfAsync(InstallationRecord record, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<LogFile>>([new LogFile(LogKind.Errors, @"C:\logs\error.log")]);

        public Task<LogFile?> OwnAsync(CancellationToken cancellationToken = default) => Task.FromResult<LogFile?>(null);

        public LogStamp? StampOf(string path) => Text is null ? null : new LogStamp(Text.Length, default);

        public Task<LogTail?> ReadAsync(string path, long from = 0, CancellationToken cancellationToken = default)
        {
            Reads++;

            if (Text is not { } text)
            {
                return Task.FromResult<LogTail?>(null);
            }

            var again = from > text.Length;
            var added = text[(again ? 0 : (int)from)..];
            var end = text.LastIndexOf('\n') + 1;
            var lines = added.Split('\n').ToList();
            var unfinished = lines[^1].Length > 0;

            if (!unfinished)
            {
                lines.RemoveAt(lines.Count - 1);
            }

            return Task.FromResult<LogTail?>(new LogTail(lines, false, StampOf(path)!.Value, end, unfinished, again));
        }
    }
}
