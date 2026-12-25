using System.IO;
using DevServer.App.Presentation;
using DevServer.App.Resources;
using DevServer.App.Startup;
using DevServer.App.ViewModels;
using DevServer.Core.Abstractions;
using DevServer.Core.Capabilities;
using DevServer.Core.Domain;
using DevServer.Core.Results;
using DevServer.Infrastructure.Repository;
using DevServer.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DevServer.Tests.Presentation;

/// <summary>"About and storage" in Settings: what was on Home about DevServer itself, and what can be freed.</summary>
public sealed class StorageViewModelTests
{
    private static StorageViewModel Screen(
        FakeDiskUsageReporter? disk = null,
        IAppPaths? paths = null,
        Downloads? downloads = null,
        PackageActivity? activity = null,
        FakeDialogService? dialogs = null,
        IKeptDiskUsage? kept = null)
    {
        downloads ??= new Downloads();
        activity ??= new PackageActivity();
        paths ??= new OverviewPaths();

        return new StorageViewModel(
            new StartupReport(),
            paths,
            kept ?? new KeptDiskUsage(disk ?? new FakeDiskUsageReporter(), activity, downloads, new TestClock()),
            new FileArtifactCache(paths),
            downloads,
            activity,
            dialogs ?? new FakeDialogService(),
            NullLogger<StorageViewModel>.Instance);
    }

    // ----- the foundation report ---------------------------------------------------

    [Fact]
    public void A_degraded_startup_stage_stays_visible()
    {
        var screen = Screen();

        // §14.3 rule 4: a degraded stage must not degrade silently.
        Assert.Equal(Strings.Home_Status_Degraded, screen.ConfigurationStatus);
        Assert.False(screen.ConfigurationIsReady);
    }

    // ----- how much disk is used ---------------------------------------------------

    [Fact]
    public async Task Both_storage_areas_report_what_they_hold()
    {
        var disk = new FakeDiskUsageReporter()
            .Answer(DiskArea.InstalledPackages, OperationResult<long>.Success(3L * 1024 * 1024 * 1024))
            .Answer(DiskArea.RetrievedArtifacts, OperationResult<long>.Success(512 * 1024));

        var screen = Screen(disk);

        await screen.MeasureCommand.ExecuteAsync(null);

        // The question the owner asked, answered. Both areas are measured, and the figure is
        // written in the largest unit that leaves a number a person can read.
        Assert.Equal(new[] { DiskArea.InstalledPackages, DiskArea.RetrievedArtifacts }, disk.Asked);
        Assert.Equal(Strings.Format(nameof(Strings.Home_Storage_Gigabytes), 3.0), screen.PackagesUsage);
        Assert.Equal(Strings.Format(nameof(Strings.Home_Storage_Kilobytes), 512.0), screen.CacheUsage);

        Assert.False(screen.IsMeasuringDiskUsage);
        Assert.False(screen.HasStorageNotices);
    }

    [Fact]
    public async Task An_area_that_could_not_be_read_is_reported_and_never_shown_as_zero()
    {
        var disk = new FakeDiskUsageReporter()
            .Answer(
                DiskArea.InstalledPackages,
                OperationResult<long>.Failure(
                    Problem.Warning(ProblemCodes.DiskUsageUnreadable, "InstalledPackages")));

        var screen = Screen(disk);

        await screen.MeasureCommand.ExecuteAsync(null);

        // The claim this whole capability exists to prevent. A folder this application could
        // not read has to read as unavailable — "0 bytes" would tell the user they are
        // storing nothing at all, which is a stronger statement than silence and a false one.
        Assert.Equal(Strings.Home_Storage_Unavailable, screen.PackagesUsage);
        Assert.NotEqual(Strings.Format(nameof(Strings.Home_Storage_Bytes), 0L), screen.PackagesUsage);

        // And it is reported rather than merely omitted: a figure that vanished with no
        // reason beside it is a screen that looks broken instead of one that explains itself.
        Assert.True(screen.HasStorageNotices);
        Assert.Contains(
            ProblemText.Describe(Problem.Warning(ProblemCodes.DiskUsageUnreadable)),
            screen.StorageNotices);
    }

    [Fact]
    public async Task A_partly_readable_area_shows_what_was_counted_and_says_it_is_short()
    {
        var disk = new FakeDiskUsageReporter()
            .Answer(
                DiskArea.RetrievedArtifacts,
                OperationResult<long>.SuccessWithProblems(
                    2048,
                    Problem.Warning(ProblemCodes.DiskUsagePartiallyMeasured, "RetrievedArtifacts")));

        var screen = Screen(disk);

        await screen.MeasureCommand.ExecuteAsync(null);

        // The bytes that were counted are real, so they are shown — and the sentence saying
        // the total is an undercount is shown with them. Discarding a usable figure because
        // one subfolder was locked would report nothing far more often than necessary.
        Assert.Equal(Strings.Format(nameof(Strings.Home_Storage_Kilobytes), 2.0), screen.CacheUsage);
        Assert.Contains(
            ProblemText.Describe(Problem.Warning(ProblemCodes.DiskUsagePartiallyMeasured)),
            screen.StorageNotices);
    }

    [Fact]
    public async Task A_missing_area_reports_a_zero_that_says_why_it_is_zero()
    {
        var disk = new FakeDiskUsageReporter()
            .Answer(
                DiskArea.InstalledPackages,
                OperationResult<long>.SuccessWithProblems(
                    0,
                    Problem.Warning(ProblemCodes.DiskUsageAreaMissing, "InstalledPackages")));

        var screen = Screen(disk);

        await screen.MeasureCommand.ExecuteAsync(null);

        // The other kind of zero, and the reason the two must not look alike: nothing is
        // stored there, which is true and measurable, and the sentence beside it says the
        // folder is absent rather than leaving the user to guess which zero this is.
        Assert.Equal(Strings.Format(nameof(Strings.Home_Storage_Bytes), 0L), screen.PackagesUsage);
        Assert.Contains(
            ProblemText.Describe(Problem.Warning(ProblemCodes.DiskUsageAreaMissing)),
            screen.StorageNotices);
    }

    [Fact]
    public async Task One_condition_reported_by_both_areas_is_said_once()
    {
        var unreadable = Problem.Warning(ProblemCodes.DiskUsageUnreadable);

        var disk = new FakeDiskUsageReporter()
            .Answer(DiskArea.InstalledPackages, OperationResult<long>.Failure(unreadable))
            .Answer(DiskArea.RetrievedArtifacts, OperationResult<long>.Failure(unreadable));

        var screen = Screen(disk);

        await screen.MeasureCommand.ExecuteAsync(null);

        // Both areas live under the same user folder, so one permission problem is one thing
        // to tell the user. A card repeating the same sentence twice reads as two faults.
        Assert.Single(screen.StorageNotices);
        Assert.Equal(Strings.Home_Storage_Unavailable, screen.PackagesUsage);
        Assert.Equal(Strings.Home_Storage_Unavailable, screen.CacheUsage);
    }

    [Fact]
    public async Task A_cancelled_measurement_leaves_the_figures_alone_and_says_nothing()
    {
        var disk = new FakeDiskUsageReporter()
            .Answer(DiskArea.InstalledPackages, OperationResult<long>.Cancelled())
            .Answer(DiskArea.RetrievedArtifacts, OperationResult<long>.Cancelled());

        var screen = Screen(disk);

        await screen.MeasureCommand.ExecuteAsync(null);

        // A user who navigated away is not waiting for this. Nothing was established, so
        // nothing is claimed and nothing is reported to them.
        Assert.Equal(Strings.Home_Storage_NotMeasured, screen.PackagesUsage);
        Assert.Equal(Strings.Home_Storage_NotMeasured, screen.CacheUsage);
        Assert.False(screen.HasStorageNotices);
        Assert.False(screen.IsMeasuringDiskUsage);
    }

    // ----- making room -------------------------------------------------------------

    [Fact]
    public async Task Only_the_downloads_go_and_only_after_the_user_was_told_how_much()
    {
        using var directory = new TemporaryDirectory();
        var paths = new TestAppPaths(directory);
        paths.EnsureDirectories();
        var kept = Write(Path.Combine(paths.DefaultDownloadDirectory, "acme", "1.0", "acme.zip"), 3000);
        var installed = Write(Path.Combine(paths.PackagesDirectory, "acme", "1.0", "acme.exe"), 500);

        // What a link in it leads to belongs to somebody else.
        var elsewhere = Write(Path.Combine(directory.Path, "elsewhere", "mine.zip"), 10);
        TryLink(Path.Combine(paths.DefaultDownloadDirectory, "link"), Path.GetDirectoryName(elsewhere)!);

        var disk = new FakeDiskUsageReporter().Answer(DiskArea.RetrievedArtifacts, OperationResult<long>.Success(3000));
        var dialogs = new FakeDialogService();
        var screen = Screen(disk, paths, dialogs: dialogs);
        Assert.False(screen.FreeUpCommand.CanExecute(null));
        await screen.MeasureCommand.ExecuteAsync(null);
        Assert.True(screen.FreeUpCommand.CanExecute(null));

        await screen.FreeUpCommand.ExecuteAsync(null);
        var question = Assert.Single(dialogs.Asked);
        Assert.Contains(screen.CacheUsage, question.Message, StringComparison.Ordinal);
        Assert.Equal((Strings.Storage_FreeUp_Confirm, true), (question.ConfirmLabel, question.IsDestructive));
        Assert.True(File.Exists(kept));

        dialogs.ConfirmResult = true;
        disk.Answer(DiskArea.RetrievedArtifacts, OperationResult<long>.Success(0));
        await screen.FreeUpCommand.ExecuteAsync(null);

        Assert.False(File.Exists(kept));
        Assert.True(File.Exists(installed));
        Assert.True(File.Exists(elsewhere));
        Assert.True(Directory.Exists(paths.DefaultDownloadDirectory));
        Assert.Equal(Strings.Format(nameof(Strings.Storage_FreeUp_Done), SizeText.Of(3000)), screen.StatusMessage);

        // Measured again, although nothing was installed or downloaded since.
        Assert.Equal(SizeText.Of(0), screen.CacheUsage);
        Assert.False(screen.FreeUpCommand.CanExecute(null));
    }

    [Fact]
    public async Task Nothing_is_deleted_while_an_installation_may_read_it()
    {
        Assert.True(PackageId.TryCreate("acme", out var id));
        var activity = new PackageActivity();
        var dialogs = new FakeDialogService { ConfirmResult = true };
        var screen = Screen(
            new FakeDiskUsageReporter().Answer(DiskArea.RetrievedArtifacts, OperationResult<long>.Success(3000)), activity: activity, dialogs: dialogs);
        await screen.MeasureCommand.ExecuteAsync(null);

        using (activity.Begin(id.Value, PackageWorkKind.Install))
        {
            await screen.FreeUpCommand.ExecuteAsync(null);
        }

        Assert.Equal(Strings.Storage_FreeUp_Busy, screen.StatusMessage);
        Assert.Empty(dialogs.Asked);
    }

    /// <summary>A figure from an earlier visit, and a measurement that takes until a test ends it.</summary>
    private sealed class SlowUsage : IKeptDiskUsage
    {
        public static DiskUsage Of(long packages) => new(
            OperationResult<long>.Success(packages), OperationResult<long>.Success(0), DateTimeOffset.UnixEpoch);

        public DiskUsage? Last { get; set; }

        public bool IsCurrent => false;

        public List<(TaskCompletionSource<DiskUsage?> End, CancellationToken Token)> Asked { get; } = [];

        public async Task<DiskUsage?> RefreshAsync(CancellationToken cancellationToken = default)
        {
            var end = new TaskCompletionSource<DiskUsage?>();
            Asked.Add((end, cancellationToken));

            // As the real one answers when it was stopped.
            await using var stop = cancellationToken.Register(() => end.TrySetResult(null));
            return await end.Task;
        }

        public void Forget()
        {
        }
    }

    private static string Bytes(long count) => Strings.Format(nameof(Strings.Home_Storage_Bytes), count);

    [Fact]
    public async Task The_figure_of_the_last_visit_is_there_at_once_until_there_is_another()
    {
        var usage = new SlowUsage { Last = SlowUsage.Of(100) };
        var screen = Screen(kept: usage);

        var measuring = screen.MeasureCommand.ExecuteAsync(null);
        Assert.Equal((Bytes(100), true), (screen.PackagesUsage, screen.IsMeasuringDiskUsage));

        Assert.Single(usage.Asked).End.SetResult(SlowUsage.Of(200));
        await measuring;
        Assert.Equal((Bytes(200), false), (screen.PackagesUsage, screen.IsMeasuringDiskUsage));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Leaving_the_page_or_a_defect_leaves_the_figure_that_was_there(bool isLeft)
    {
        var usage = new SlowUsage { Last = SlowUsage.Of(100) };
        var screen = Screen(kept: usage);
        var measuring = screen.MeasureCommand.ExecuteAsync(null);

        if (isLeft)
        {
            screen.MeasureCancelCommand.Execute(null);
            Assert.True(usage.Asked[0].Token.IsCancellationRequested);
        }
        else
        {
            usage.Asked[0].End.SetException(new InvalidOperationException());
        }

        await measuring.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal((Bytes(100), false), (screen.PackagesUsage, screen.IsMeasuringDiskUsage));

        // Shown again it measures again, with a token that nobody has cancelled.
        var again = screen.MeasureCommand.ExecuteAsync(null);
        Assert.False(usage.Asked[1].Token.IsCancellationRequested);
        usage.Asked[1].End.SetResult(null);
        await again;
    }

    private static string Write(string path, int size)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, new byte[size]);

        return path;
    }

    /// <summary>Windows lets not everybody make one. Then there is none to follow.</summary>
    private static void TryLink(string link, string target)
    {
        try
        {
            Directory.CreateSymbolicLink(link, target);
        }
        catch (IOException)
        {
        }
    }

    /// <summary>The locations the overview reports, none of which it composes itself.</summary>
    private sealed class OverviewPaths : IAppPaths
    {
        private const string Unreached = "The overview reports only the five directories it shows.";

        public string ConfigurationDirectory => "configuration";

        public string DataDirectory => "data";

        public string LogDirectory => "logs";

        public string DefaultDownloadDirectory => "cache";

        public string PackagesDirectory => "packages";

        public string PackageDataDirectory => throw new NotSupportedException(Unreached);

        public string SharedProgramsDirectory => throw new NotSupportedException(Unreached);

        public string ApplicationSettingsFile => throw new NotSupportedException(Unreached);

        public string OperationalStoreFile => throw new NotSupportedException(Unreached);

        public string InstallationContentDirectory => throw new NotSupportedException(Unreached);

        public OperationResult EnsureDirectories() => throw new NotSupportedException(Unreached);
    }
}
