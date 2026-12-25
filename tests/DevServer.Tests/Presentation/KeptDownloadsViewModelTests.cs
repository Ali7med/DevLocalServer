using DevServer.App.Presentation;
using DevServer.App.Resources;
using DevServer.App.ViewModels;
using DevServer.Core.Abstractions;
using DevServer.Core.Capabilities;
using DevServer.Core.Domain;
using DevServer.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DevServer.Tests.Presentation;

/// <summary>The downloaded files that stayed, on the Downloads page (CR-106).</summary>
public sealed class KeptDownloadsViewModelTests
{
    private static readonly PackageId Acme = PackageId.TryCreate("acme", out var id) ? id.Value : default;

    private readonly FakeArtifactCache _cache = new()
    {
        Kept = { new KeptDownload("acme", "2.0", 300), new KeptDownload("acme", "1.0", 200), new KeptDownload("gone", "9", 50) },
    };

    private readonly FakeDialogService _dialogs = new() { ConfirmResult = true };
    private readonly Downloads _downloads = new();

    private KeptDownloadsViewModel Page()
    {
        var activity = new PackageActivity();

        return new KeptDownloadsViewModel(
            _cache,
            new FakeVersionManager
            {
                Installed = new Dictionary<PackageId, IReadOnlyList<InstallationRecord>> { [Acme] = [FakeVersionManager.Record(Acme, "2.0")] },
            },
            _downloads,
            activity,
            new KeptDiskUsage(new FakeDiskUsageReporter(), activity, _downloads, new TestClock()),
            TestAppPaths.At(@"C:\Dev Server"),
            _dialogs,
            NullLogger<KeptDownloadsViewModel>.Instance);
    }

    private static string NameOf(string package) => package == "acme" ? "Acme Server" : package;

    [Fact]
    public async Task Every_file_says_what_it_is_of_and_whether_that_is_installed()
    {
        var page = Page();

        await page.ReadAsync(NameOf);

        Assert.Equal(
            [("Acme Server 2.0", Strings.Kept_Used), ("Acme Server 1.0", Strings.Kept_Unused), ("gone 9", Strings.Kept_Unused)],
            page.Files.Select(file => (file.Title, file.State)));
        Assert.Equal(Strings.Format(nameof(Strings.Kept_DeleteUnused), SizeText.Of(250)), page.UnusedText);
        Assert.Equal(Strings.Format(nameof(Strings.Kept_Summary), SizeText.Of(550)), page.Summary);
    }

    [Fact]
    public async Task Deleting_the_unused_leaves_what_an_installed_version_came_from()
    {
        var page = Page();
        await page.ReadAsync(NameOf);

        await page.DeleteUnusedCommand.ExecuteAsync(null);

        Assert.Equal([new KeptDownload("acme", "2.0", 300)], _cache.Kept);
        Assert.False(page.DeleteUnusedCommand.CanExecute(null));
        Assert.True(page.DeleteAllCommand.CanExecute(null));
        Assert.Equal(Strings.Format(nameof(Strings.Storage_FreeUp_Done), SizeText.Of(250)), page.StatusMessage);
    }

    [Fact]
    public async Task One_file_or_all_of_them_can_go()
    {
        var page = Page();
        await page.ReadAsync(NameOf);

        await page.DeleteOneCommand.ExecuteAsync(page.Files[2]);
        Assert.Equal(2, _cache.Kept.Count);

        await page.DeleteAllCommand.ExecuteAsync(null);
        Assert.Empty(_cache.Kept);
        Assert.False(page.HasFiles);
        Assert.Equal(Strings.Kept_None, page.Summary);
    }

    [Fact]
    public async Task Nothing_goes_without_a_yes_or_while_something_is_downloaded()
    {
        _dialogs.ConfirmResult = false;
        var page = Page();
        await page.ReadAsync(NameOf);
        await page.DeleteAllCommand.ExecuteAsync(null);
        Assert.Equal(3, _cache.Kept.Count);

        _dialogs.ConfirmResult = true;
        await using var download = _downloads.Begin(new DownloadSubject("acme", "3.0", Acme), CancellationToken.None);
        await page.DeleteAllCommand.ExecuteAsync(null);

        Assert.Equal(3, _cache.Kept.Count);
        Assert.Equal(Strings.Storage_FreeUp_Busy, page.StatusMessage);
    }
}
