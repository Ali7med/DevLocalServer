using CommunityToolkit.Mvvm.ComponentModel;
using DevServer.App.Resources;
using DevServer.App.Services;
using DevServer.App.ViewModels;
using DevServer.Core.Abstractions;
using DevServer.Core.Capabilities;
using DevServer.Core.Domain;
using DevServer.Core.Results;
using DevServer.Tests.Support;
using Xunit;

namespace DevServer.Tests.Presentation;

/// <summary>What is running now, as every page and the rail see it (CR-87).</summary>
public sealed class LiveWorkTests : IDisposable
{
    private static readonly Uri Address = new("https://example.test/acme.zip");

    private readonly Downloads _downloads = new();
    private readonly PackageActivity _activity = new();
    private readonly TestTime _time = new();
    private readonly LiveWork _live;

    public LiveWorkTests()
    {
        SynchronizationContext.SetSynchronizationContext(null);
        _live = LiveWorks.Over(_downloads, _activity, new FakePackageIndexSource
        {
            Packages = [new PackageSummary { PackageId = Id("acme"), Name = "Acme Server", Type = PackageType.WebServer, Revision = "1", Versions = [] }],
        }, time: _time);
    }

    private static PackageId Id(string value) => PackageId.TryCreate(value, out var id) ? id.Value : default;

    private IDownload Download(string package = "acme", long received = 36, long total = 100)
    {
        var download = _downloads.Begin(new DownloadSubject(package, "1.0", Id(package)));
        download.From(Address, total);
        download.Received((int)received);
        _live.Look();

        return download;
    }

    [Fact]
    public async Task An_install_is_one_row_from_its_first_byte_to_its_end()
    {
        var work = _activity.Begin(Id("acme"), PackageWorkKind.Install);
        var row = Assert.Single(_live.Items);
        Assert.Equal(("Acme Server", "acme", Strings.Work_Install), (row.Name, row.IconKey, row.Progress!.Text));
        Assert.True(row.Progress.IsIndeterminate);

        var download = Download();
        Assert.Same(row, Assert.Single(_live.Items));
        Assert.Equal((36d, false), (row.Progress.Percent, row.Progress.IsIndeterminate));
        Assert.Equal(36, _live.Of(Id("acme"))!.Percent);

        _downloads.Pause(_downloads.Current[0].Id);
        Assert.Equal((Strings.Format(nameof(Strings.Packages_Progress_Paused), 36), true, 36d), (row.Progress.Text, row.Progress.IsPaused, row.Progress.Percent));
        Assert.True(_live.IsPaused);

        await download.EndAsync(DownloadOutcome.Completed);
        Assert.Equal(Strings.Work_Install, row.Progress.Text);

        work.Dispose();
        Assert.Empty(_live.Items);
        Assert.False(_live.HasItems);
        Assert.Null(_live.Of(Id("acme")));
    }

    [Fact]
    public async Task A_page_that_is_busy_is_asked_again()
    {
        var (free, asked) = (false, new List<PackageId>());
        using var following = _live.Follow(ended: packages =>
        {
            asked.AddRange(packages);
            return free;
        });

        _activity.Begin(Id("acme"), PackageWorkKind.Remove).Dispose();
        Assert.Equal([Id("acme")], asked);

        // By itself, and only for as long as the page is busy.
        Assert.Equal(1, _time.Timers);
        _time.Pass(TimeSpan.FromSeconds(1));
        Assert.Equal(2, asked.Count);

        free = true;
        _time.Pass(TimeSpan.FromSeconds(1));
        Assert.Equal([Id("acme"), Id("acme"), Id("acme")], asked);
        Assert.Equal(0, _time.Timers);

        _live.Look();
        Assert.Equal(3, asked.Count);

        following.Dispose();
        await Download("other").DisposeAsync();
        Assert.Equal(3, asked.Count);
    }

    [Fact]
    public async Task What_a_page_began_can_be_stopped_from_another()
    {
        using var work = _activity.Begin(Id("acme"), PackageWorkKind.Install);
        using var other = _activity.Begin(Id("other"), PackageWorkKind.Install);
        await using var download = Download();

        _live.Stop(Id("acme"));

        Assert.Equal((true, true, false), (work.Token.IsCancellationRequested, download.Token.IsCancellationRequested, other.Token.IsCancellationRequested));
    }

    [Fact]
    public async Task The_rail_says_what_is_on_its_way_and_what_ended_until_the_page_is_opened()
    {
        var navigation = new Navigation();
        using var shell = new ShellViewModel(navigation, new UpdateViewModel(new NoUpdates(), new FakeDialogService()), _live);
        var item = Downloads(shell);
        Assert.Equal((false, false, Strings.Nav_Downloads), (item.IsRunning, item.HasNews, item.ToString()));

        var first = Download(received: 50);
        var second = Download("other", received: 100, total: 300);
        Assert.Equal(("37%", false), (item.Running, item.HasNews));
        Assert.Equal(Strings.Format(nameof(Strings.Nav_Downloads_Running), 2) + " (37%)", item.RunningHint);

        await first.EndAsync(DownloadOutcome.Completed);
        Assert.Equal(("33%", "1", false), (item.Running, item.News, item.IsBadNews));
        Assert.Contains(item.NewsHint, item.ToString(), StringComparison.Ordinal);

        await second.EndAsync(DownloadOutcome.Failed);
        Assert.Equal((string.Empty, "2", true), (item.Running, item.News, item.IsBadNews));

        // The one the user stopped is no news to them.
        var third = Download();
        await third.EndAsync(DownloadOutcome.Stopped);
        Assert.Equal("2", item.News);

        // Neither is it gone when the window is built again for another language.
        using (var again = new ShellViewModel(navigation, new UpdateViewModel(new NoUpdates(), new FakeDialogService()), _live))
        {
            Assert.Equal("2", Downloads(again).News);
        }

        navigation.Show(new DownloadsViewModel(_downloads, new FakePackageIndexSource(), new FakeDialogService()));
        Assert.Equal((false, false, string.Empty), (item.HasNews, item.IsBadNews, item.NewsHint));

        // What ends in front of the user is none, and what ends after they left is.
        await Download().EndAsync(DownloadOutcome.Completed);
        Assert.False(item.HasNews);
        navigation.Show(new Other());
        await Download().EndAsync(DownloadOutcome.Completed);
        Assert.Equal("1", item.News);
    }

    [Fact]
    public async Task A_size_nobody_told_is_counted_in_files()
    {
        var navigation = new Navigation();
        using var shell = new ShellViewModel(navigation, new UpdateViewModel(new NoUpdates(), new FakeDialogService()), _live);
        await using var download = _downloads.Begin(new DownloadSubject("latest.zip"));
        download.From(Address, null);
        _live.Look();

        var item = Downloads(shell);
        Assert.Equal(("1", Strings.Format(nameof(Strings.Nav_Downloads_Running), 1)), (item.Running, item.RunningHint));
        Assert.Equal("latest.zip", Assert.Single(_live.Items).Name);
    }

    public void Dispose() => _live.Dispose();

    private static NavigationItem Downloads(ShellViewModel shell) =>
        shell.NavigationItems.Single(entry => entry.ViewModelType == typeof(DownloadsViewModel));

    private sealed class Other : ObservableObject;

    private sealed class Navigation : INavigationService
    {
        public ObservableObject? Current => null;

        public event EventHandler<ObservableObject>? Navigated;

        public void NavigateTo(Type viewModelType)
        {
        }

        public void Show(ObservableObject page) => Navigated?.Invoke(this, page);
    }

    private sealed class NoUpdates : IApplicationUpdater
    {
        public Task<OperationResult<ApplicationUpdate?>> CheckAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(OperationResult<ApplicationUpdate?>.Success(null));

        public Task<OperationResult> InstallAsync(ApplicationUpdate update, IProgress<double>? progress = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }
}
