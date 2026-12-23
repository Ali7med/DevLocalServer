using DevServer.App.Presentation;
using DevServer.App.Resources;
using DevServer.App.ViewModels;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Results;
using DevServer.Tests.Support;
using Xunit;

namespace DevServer.Tests.Presentation;

/// <summary>The Downloads page (CR-85).</summary>
public sealed class DownloadsViewModelTests
{
    private static readonly PackageId Acme = PackageId.TryCreate("acme", out var id) ? id.Value : default;

    private readonly Fake _downloads = new();
    private readonly FakeDialogService _dialogs = new() { ConfirmResult = true };

    private DownloadsViewModel Page()
    {
        // The runner's own queue would do later what the page hears of. Without one it is done at once.
        SynchronizationContext.SetSynchronizationContext(null);

        return new(
            _downloads,
            new FakePackageIndexSource { Packages = [new PackageSummary { PackageId = Acme, Name = "Acme Server", Type = PackageType.WebServer, Revision = "1", Versions = [] }] },
            _dialogs);
    }

    private static DownloadState State(long received = 0, long? total = null, long rate = 0, string? address = "https://example.test/files/acme.zip") => new()
    {
        Id = Guid.NewGuid(),
        Subject = new DownloadSubject("acme", "1.0", Acme),
        Address = address is null ? null : new Uri(address),
        StartedAt = DateTimeOffset.UnixEpoch,
        BytesReceived = received,
        TotalBytes = total,
        Rate = rate,
        Rates = [rate],
        AverageRate = rate,
        HighestRate = rate,
    };

    private static DownloadRecord Record(DownloadOutcome outcome, string name = "acme", string? code = null) => new()
    {
        Id = Guid.NewGuid(),
        Subject = new DownloadSubject(name, "1.0"),
        Address = new Uri("https://example.test/files/acme.zip"),
        StartedAt = DateTimeOffset.UnixEpoch,
        Took = TimeSpan.FromSeconds(4),
        BytesReceived = 4 * 1024 * 1024,
        TotalBytes = 8 * 1024 * 1024,
        Outcome = outcome,
        ProblemCode = code,
    };

    [Fact]
    public async Task A_running_download_says_how_far_and_how_fast_it_is()
    {
        const long Megabyte = 1024 * 1024;
        _downloads.States = [State(30 * Megabyte, 120 * Megabyte, Megabyte)];
        var page = Page();
        await page.AttachAsync();

        var item = Assert.Single(page.Current);
        Assert.Equal(("Acme Server", "1.0", "acme"), (item.Name, item.Version, item.IconKey));
        Assert.Equal(("example.test", "acme.zip", 25d, false), (item.Host, item.File, item.Percent, item.IsIndeterminate));
        Assert.Equal(RateChart.PerSecond(Megabyte), item.Speed);
        Assert.Equal(Strings.Format(nameof(Strings.Downloads_Left), Strings.Format(nameof(Strings.Downloads_Minutes), 1, 30)), item.Left);
        Assert.True(page.IsDownloading);
        Assert.Empty(page.Summary);

        // The same row goes on, and another joins it.
        _downloads.States = [_downloads.States[0] with { BytesReceived = 120 * Megabyte, IsChecking = true, Rate = 0 }, State(rate: Megabyte, address: null)];
        page.Look();
        Assert.Same(item, page.Current[0]);
        Assert.Equal((Strings.Downloads_Checking, string.Empty), (item.Speed, item.Left));
        Assert.Equal((Strings.Downloads_Connecting, true), (page.Current[1].Speed, page.Current[1].IsIndeterminate));
        Assert.Equal(Strings.Format(nameof(Strings.Downloads_Together), 2, RateChart.PerSecond(Megabyte)), page.Summary);

        page.StopCommand.Execute(item);
        Assert.Equal([item.Id], _downloads.Stopped);
    }

    [Fact]
    public async Task One_button_pauses_and_resumes_and_the_row_says_what_became_of_it()
    {
        _downloads.States = [State(30, 100, 10) with { CanPause = true }];
        var page = Page();
        await page.AttachAsync();
        var item = page.Current[0];
        Assert.Equal((true, false, Strings.Downloads_Pause, string.Empty), (item.CanPause, item.IsPaused, item.PauseText, item.Note));

        page.PauseCommand.Execute(item);
        Assert.Equal([item.Id], _downloads.Paused);

        _downloads.States = [_downloads.States[0] with { CanPause = false, IsPaused = true, Rate = 0 }];
        page.Look();
        Assert.Equal((true, Strings.Downloads_Resume, Strings.Downloads_Paused, string.Empty, Strings.Downloads_Paused_Note), (item.CanPause, item.PauseText, item.Speed, item.Left, item.Note));

        page.PauseCommand.Execute(item);
        Assert.Equal([item.Id], _downloads.Resumed);

        _downloads.States = [_downloads.States[0] with { IsUnreachable = true }];
        page.Look();
        Assert.Equal(Strings.Downloads_Unreachable, item.Note);

        _downloads.States = [_downloads.States[0] with { IsPaused = false, CanPause = true, IsUnreachable = false, BeganAgain = true }];
        page.Look();
        Assert.Equal(Strings.Downloads_BeganAgain, item.Note);
    }

    [Fact]
    public async Task One_that_ends_moves_to_the_table_and_open_rows_stay_open()
    {
        _downloads.Records = [Record(DownloadOutcome.Failed, code: ProblemCodes.RepositoryRetrievalFailed), Record(DownloadOutcome.Stopped, "latest.zip")];
        _downloads.States = [State()];
        var page = Page();
        await page.AttachAsync();

        var failed = page.Earlier[0];
        Assert.Equal(("Acme Server", Strings.Downloads_Failed, true), (failed.Name, failed.Result, failed.IsFailed));
        Assert.NotEmpty(failed.Reason);
        Assert.Equal(RateChart.PerSecond(1024 * 1024), failed.Speed);
        Assert.Equal(("latest.zip", Strings.Downloads_Stopped, string.Empty), (page.Earlier[1].Name, page.Earlier[1].Result, page.Earlier[1].Reason));
        page.ToggleCommand.Execute(failed);

        _downloads.States = [];
        _downloads.Records = [Record(DownloadOutcome.Completed), .. _downloads.Records];
        _downloads.Say();

        Assert.Empty(page.Current);
        Assert.True(page.IsQuiet);
        Assert.Equal([false, true, false], page.Earlier.Select(item => item.IsOpen));

        page.Detach();
        _downloads.Records = [];
        _downloads.Say();
        Assert.Equal(3, page.Earlier.Count);
    }

    [Fact]
    public async Task The_list_is_cleared_only_when_that_is_meant()
    {
        _downloads.Records = [Record(DownloadOutcome.Completed)];
        _dialogs.ConfirmResult = false;
        var page = Page();
        await page.AttachAsync();

        await page.ClearCommand.ExecuteAsync(null);
        Assert.Single(page.Earlier);

        _dialogs.ConfirmResult = true;
        await page.ClearCommand.ExecuteAsync(null);
        Assert.Empty(page.Earlier);
        Assert.Equal(Strings.Downloads_NoneEarlier, page.EarlierText);
        Assert.False(page.ClearCommand.CanExecute(null));
    }

    [Theory]
    [InlineData(0, 1024)]
    [InlineData(1025, 2048)]
    [InlineData(3 * 1024 * 1024, 5 * 1024 * 1024)]
    [InlineData(80L * 1024 * 1024, 100L * 1024 * 1024)]
    [InlineData(700L * 1024 * 1024, 1024L * 1024 * 1024)]
    public void The_chart_ends_at_a_round_number_above_the_fastest(long fastest, long top) => Assert.Equal(top, RateChart.Top(fastest));

    private sealed class Fake : IDownloads
    {
        public event EventHandler? Changed;

        public event EventHandler<DownloadRecord>? Ended
        {
            add { }
            remove { }
        }

        public List<Guid> Paused { get; } = [];

        public List<Guid> Resumed { get; } = [];

        public void Pause(Guid id) => Paused.Add(id);

        public void Resume(Guid id) => Resumed.Add(id);

        public IReadOnlyList<DownloadState> States { get; set; } = [];

        public IReadOnlyList<DownloadRecord> Records { get; set; } = [];

        public List<Guid> Stopped { get; } = [];

        public IReadOnlyList<DownloadState> Current => States;

        public void Say() => Changed?.Invoke(this, EventArgs.Empty);

        public IDownload Begin(DownloadSubject subject, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public void Stop(Guid id) => Stopped.Add(id);

        public Task<OperationResult<IReadOnlyList<DownloadRecord>>> EarlierAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(OperationResult<IReadOnlyList<DownloadRecord>>.Success(Records));

        public Task<OperationResult> ForgetAsync(CancellationToken cancellationToken = default)
        {
            Records = [];
            return Task.FromResult(OperationResult.Success());
        }
    }
}
