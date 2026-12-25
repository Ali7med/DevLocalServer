using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevServer.App.Presentation;
using DevServer.App.Resources;
using DevServer.App.Services;
using DevServer.App.Startup;
using DevServer.Core.Abstractions;
using DevServer.Core.Results;
using Microsoft.Extensions.Logging;

namespace DevServer.App.ViewModels;

/// <summary>
/// "About and storage" in Settings: where things are kept and how much there is, and whether the application's own
/// foundation came up.
/// </summary>
/// <remarks>It was on Home, where most of the first screen was about DevServer instead of the user's work.</remarks>
public sealed partial class StorageViewModel : ObservableObject
{
    private readonly IAppPaths _paths;
    private readonly IKeptDiskUsage _usage;
    private readonly IArtifactCache _cache;
    private readonly IDownloads _downloads;
    private readonly IPackageActivity _activity;
    private readonly IDialogService _dialogs;
    private readonly ILogger<StorageViewModel> _log;

    public StorageViewModel(
        StartupReport report,
        IAppPaths paths,
        IKeptDiskUsage usage,
        IArtifactCache cache,
        IDownloads downloads,
        IPackageActivity activity,
        IDialogService dialogs,
        ILogger<StorageViewModel> log)
    {
        ArgumentNullException.ThrowIfNull(report);

        _paths = paths;
        _usage = usage;
        _cache = cache;
        _downloads = downloads;
        _activity = activity;
        _dialogs = dialogs;
        _log = log;

        ConfigurationStatus = StatusText(report.ConfigurationReady);
        StorageStatus = StatusText(report.StorageReady);
        LoggingStatus = StatusText(report.LoggingReady);

        ConfigurationIsReady = report.ConfigurationReady;
        StorageIsReady = report.StorageReady;
        LoggingIsReady = report.LoggingReady;

        SchemaVersion = string.Format(
            CultureInfo.CurrentCulture,
            Strings.Home_SchemaVersion,
            report.StorageSchemaVersion);
    }

    /// <summary>Whether Application Configuration came up.</summary>
    public string ConfigurationStatus { get; }

    /// <summary>Whether the operational store came up.</summary>
    public string StorageStatus { get; }

    /// <summary>Whether logging came up.</summary>
    public string LoggingStatus { get; }

    public bool ConfigurationIsReady { get; }

    public bool StorageIsReady { get; }

    public bool LoggingIsReady { get; }

    /// <summary>The operational store's schema version, as a sentence.</summary>
    public string SchemaVersion { get; }

    /// <summary>Where human-editable configuration is kept.</summary>
    public string ConfigurationDirectory => _paths.ConfigurationDirectory;

    /// <summary>Where the operational store lives.</summary>
    public string DataDirectory => _paths.DataDirectory;

    /// <summary>Where the rolling log files are written.</summary>
    public string LogDirectory => _paths.LogDirectory;

    /// <summary>Where installed Packages live.</summary>
    public string PackagesDirectory => _paths.PackagesDirectory;

    /// <summary>Where retrieved artifacts are cached.</summary>
    public string CacheDirectory => _paths.DefaultDownloadDirectory;

    /// <summary>How much disk the installed Packages use, as a sentence.</summary>
    /// <remarks>
    /// A string rather than a number, because the three things this can say are not three
    /// numbers: a measured size, "still measuring", and "this could not be measured". A
    /// numeric property would force the last of them to be expressed as a value, and the
    /// only value available is zero, which reads as "you are using no disk at all".
    /// </remarks>
    [ObservableProperty]
    private string packagesUsage = Strings.Home_Storage_NotMeasured;

    /// <summary>How much disk the retrieved artifacts use, as a sentence.</summary>
    [ObservableProperty]
    private string cacheUsage = Strings.Home_Storage_NotMeasured;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(FreeUpCommand))]
    private bool isMeasuringDiskUsage;

    /// <summary>What was measured of the downloads, or null while that is not known.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(FreeUpCommand))]
    private long? cacheSize;

    /// <summary>What came of freeing space.</summary>
    [ObservableProperty]
    private string statusMessage = string.Empty;

    /// <summary>
    /// What was reported while measuring, already localized. Empty when both areas were
    /// measured whole.
    /// </summary>
    public ObservableCollection<string> StorageNotices { get; } = [];

    /// <summary>Whether anything was reported while measuring.</summary>
    public bool HasStorageNotices => StorageNotices.Count > 0;

    /// <summary>Asks how much disk the two storage areas hold, and says what it was told.</summary>
    /// <remarks>
    /// What was measured last is shown at once. An area that could not be measured never becomes a zero, and one that
    /// was measured in part says so. Whoever leaves meanwhile finds what was there before.
    /// </remarks>
    [RelayCommand(IncludeCancelCommand = true)]
    private async Task MeasureAsync(CancellationToken cancellationToken)
    {
        IsMeasuringDiskUsage = true;

        if (_usage.Last is { } last)
        {
            Show(last);
        }
        else
        {
            PackagesUsage = CacheUsage = Strings.Home_Storage_Measuring;
        }

        try
        {
            if (await _usage.RefreshAsync(cancellationToken).ConfigureAwait(true) is { } now)
            {
                Show(now);
            }
            else if (_usage.Last is null)
            {
                PackagesUsage = CacheUsage = Strings.Home_Storage_NotMeasured;
            }
        }
        catch (Exception exception)
        {
            // Every condition the reporter can raise arrives as a Problem, so an exception
            // here is a defect (§17.2) — and a defect in a figure must not take the screen
            // down with it.
            _log.LogError(exception, "The disk usage of the storage areas could not be measured");

            // A figure that was good a while ago says more than none.
            if (_usage.Last is null)
            {
                PackagesUsage = CacheUsage = Strings.Home_Storage_Unavailable;
                CacheSize = null;
            }
        }
        finally
        {
            IsMeasuringDiskUsage = false;
        }
    }

    private void Show(DiskUsage usage)
    {
        StorageNotices.Clear();

        // Two unreadable roots are one thing to tell the user, not two.
        foreach (var problem in usage.Packages.Problems.Concat(usage.Artifacts.Problems).DistinctBy(problem => problem.Code))
        {
            StorageNotices.Add(ProblemText.Describe(problem));
        }

        OnPropertyChanged(nameof(HasStorageNotices));
        PackagesUsage = Describe(usage.Packages);
        CacheUsage = Describe(usage.Artifacts);
        CacheSize = usage.Artifacts.IsSuccess ? usage.Artifacts.Value : null;
    }

    /// <remarks>
    /// The check is on the status rather than on the value, because a value is only meaningful when the result says it
    /// is, and <c>long</c> has no null to fall back on.
    /// </remarks>
    private static string Describe(OperationResult<long> measured) =>
        measured.IsSuccess ? SizeText.Of(measured.Value) : Strings.Home_Storage_Unavailable;

    private bool CanFreeUp => !IsMeasuringDiskUsage && CacheSize is > 0;

    /// <summary>Deletes the files that were downloaded and kept. They are the only thing here that comes back by itself.</summary>
    [RelayCommand(CanExecute = nameof(CanFreeUp))]
    private async Task FreeUpAsync()
    {
        StatusMessage = string.Empty;

        // An installation reads from there, and a download writes to it.
        if (_downloads.Current.Count > 0 || _activity.Current.Count > 0)
        {
            StatusMessage = Strings.Storage_FreeUp_Busy;
            return;
        }

        if (!_dialogs.Ask(new DialogContent(
            Strings.Storage_FreeUp_Title,
            Strings.Format(nameof(Strings.Storage_FreeUp_Message), CacheUsage),
            Strings.Storage_FreeUp_Confirm,
            Strings.Common_Cancel,
            IsDestructive: true)))
        {
            return;
        }

        try
        {
            var freed = await _cache.ClearAsync().ConfigureAwait(true);
            _usage.Forget();
            StatusMessage = Strings.Format(nameof(Strings.Storage_FreeUp_Done), SizeText.Of(freed));
        }
        catch (Exception exception)
        {
            _log.LogError(exception, "The downloaded files could not be deleted");
            StatusMessage = Strings.Storage_FreeUp_Failed;
        }

        await MeasureAsync(CancellationToken.None).ConfigureAwait(true);
    }

    /// <summary>Opens one of the folders in File Explorer.</summary>
    [RelayCommand]
    private void OpenFolder(string? folder)
    {
        if (folder is not null && !_dialogs.OpenFolder(folder))
        {
            StatusMessage = Strings.Format(nameof(Strings.Common_FolderMissing), folder);
        }
    }

    private static string StatusText(bool ready) =>
        ready ? Strings.Home_Status_Ready : Strings.Home_Status_Degraded;
}
