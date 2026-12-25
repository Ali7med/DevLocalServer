using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevServer.App.ViewModels;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;

namespace DevServer.App.Services;

/// <summary>
/// What is being downloaded and installed at this moment, for every page that shows it (CR-87).
/// </summary>
/// <remarks>
/// One for the whole application. A page is built again each time it is opened, and work goes on without it,
/// so a page asks here instead of remembering. It asks the clock only while something is running.
/// </remarks>
public sealed partial class LiveWork : ObservableObject, IDisposable
{
    private readonly IDownloads _downloads;
    private readonly IPackageActivity _activity;
    private readonly IPackageIndexSource _packages;
    private readonly INavigationService _navigation;
    private readonly SynchronizationContext? _screen;
    private readonly TimeProvider _time;
    private readonly List<Follower> _followers = [];
    private readonly Dictionary<PackageId, PackageOperationOutcome> _unread = [];
    private Dictionary<PackageId, PackageOperationProgress> _working = [];
    private Dictionary<string, string>? _names;
    private ITimer? _everySecond;
    private bool _disposed;

    /// <param name="screen">Where the pages live. Null does everything at once, which is what a test wants.</param>
    public LiveWork(
        IDownloads downloads,
        IPackageActivity activity,
        IPackageIndexSource packages,
        INavigationService navigation,
        SynchronizationContext? screen = null,
        TimeProvider? time = null)
    {
        _downloads = downloads;
        _activity = activity;
        _packages = packages;
        _navigation = navigation;
        _screen = screen;
        _time = time ?? TimeProvider.System;
        _downloads.Changed += OnChanged;
        _downloads.Ended += OnDownloadEnded;
        _activity.Changed += OnChanged;
    }

    /// <summary>Each Package and each other file that something is being done with.</summary>
    public ObservableCollection<LiveWorkItem> Items { get; } = [];

    [ObservableProperty]
    private bool hasItems;

    /// <summary>How many files are being downloaded.</summary>
    public int Running { get; private set; }

    /// <summary>How far all of them are together. Null when a server did not say how large its file is.</summary>
    public int? Percent { get; private set; }

    /// <summary>Whether every one of them is paused.</summary>
    public bool IsPaused { get; private set; }

    /// <summary>How many ended since the Downloads page was last open.</summary>
    public int Finished { get; private set; }

    /// <summary>How many of those failed.</summary>
    public int Failed { get; private set; }

    /// <summary>Whether the Downloads page is open: what ends in front of the user is no news.</summary>
    public bool IsWatched
    {
        get;
        set
        {
            field = value;

            if (value && Finished > 0)
            {
                Finished = Failed = 0;
                Say();
            }
        }
    }

    /// <summary>What is being done with a Package, or null.</summary>
    public PackageOperationProgress? Of(PackageId package) => _working.GetValueOrDefault(package);

    /// <summary>One of them, for a page that has to choose what to show first.</summary>
    public PackageId? Any => _unread.Count > 0 ? _unread.Keys.First() : _working.Count > 0 ? _working.Keys.First() : null;

    /// <summary>Stops what is being done with a Package, whichever page began it.</summary>
    public void Stop(PackageId package)
    {
        _activity.Stop(package);

        foreach (var download in _downloads.Current.Where(download => download.Subject.Package == package))
        {
            _downloads.Stop(download.Id);
        }
    }

    /// <summary>Keeps what an operation came to until somebody can read it.</summary>
    public void Keep(PackageId package, PackageOperationOutcome outcome) => _unread[package] = outcome;

    /// <summary>One result nobody has read, and only once.</summary>
    public (PackageId Package, PackageOperationOutcome Outcome)? Take()
    {
        if (_unread.Count == 0)
        {
            return null;
        }

        var (package, outcome) = _unread.First();
        _unread.Remove(package);

        return (package, outcome);
    }

    /// <summary>Tells a page what happens, until what is returned is disposed.</summary>
    /// <param name="changed">Something is further than it was.</param>
    /// <param name="ended">
    /// Work on these Packages is over, so what is installed may be different. Answers whether that was dealt
    /// with; a page that is busy says no, and is asked again.
    /// </param>
    public IDisposable Follow(Action? changed = null, Func<IReadOnlyCollection<PackageId>, bool>? ended = null)
    {
        var follower = new Follower(this, changed, ended);
        _followers.Add(follower);
        changed?.Invoke();

        return follower;
    }

    /// <summary>Asks how far everything is. Done by itself every second while there is something.</summary>
    internal void Look()
    {
        if (_disposed)
        {
            return;
        }

        var downloads = _downloads.Current;
        var working = new Dictionary<PackageId, PackageOperationProgress>();
        var rows = new List<(string Key, DownloadSubject Subject, PackageOperationProgress Progress, long Rate)>();

        foreach (var work in _activity.Current.DistinctBy(work => work.Package))
        {
            // Its file first: until that is here there is nothing to install.
            var download = downloads.FirstOrDefault(state => state.Subject.Package == work.Package);
            var progress = download is null ? new PackageOperationProgress(work.Kind) : new PackageOperationProgress(download);
            working[work.Package] = progress;
            rows.Add((work.Package.Value, download?.Subject ?? new DownloadSubject(work.Package.Value, null, work.Package), progress, download?.Rate ?? 0));
        }

        foreach (var download in downloads.Where(download => download.Subject.Package is not { } package || !working.ContainsKey(package)))
        {
            var progress = new PackageOperationProgress(download);
            rows.Add((download.Id.ToString(), download.Subject, progress, download.Rate));

            if (download.Subject.Package is { } package)
            {
                working[package] = progress;
            }
        }

        if (rows.Count > 0 && _names is null)
        {
            _names = [];
            _ = ReadNamesAsync();
        }

        Show(rows);
        ShowTotals(downloads);

        var over = _working.Keys.Where(package => !working.ContainsKey(package)).ToArray();
        _working = working;

        foreach (var follower in _followers)
        {
            follower.Over.UnionWith(over);
        }

        Say();
        Ask();

        if (rows.Count > 0 || _followers.Any(follower => follower.Over.Count > 0))
        {
            _everySecond ??= _time.CreateTimer(_ => OnChanged(null, EventArgs.Empty), null, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
        }
        else
        {
            _everySecond?.Dispose();
            _everySecond = null;
        }
    }

    [RelayCommand]
    private void ShowDownloads() => _navigation.NavigateTo(typeof(DownloadsViewModel));

    private void Show(List<(string Key, DownloadSubject Subject, PackageOperationProgress Progress, long Rate)> rows)
    {
        for (var index = Items.Count - 1; index >= 0; index--)
        {
            if (rows.All(row => row.Key != Items[index].Key))
            {
                Items.RemoveAt(index);
            }
        }

        foreach (var row in rows)
        {
            var item = Items.FirstOrDefault(item => item.Key == row.Key);

            if (item is null)
            {
                Items.Add(item = new LiveWorkItem(row.Key, row.Subject));
            }

            item.Name = NameOf(row.Subject);
            item.Show(row.Progress, row.Rate);
        }

        HasItems = Items.Count > 0;
    }

    private void ShowTotals(IReadOnlyList<DownloadState> downloads)
    {
        Running = downloads.Count;
        IsPaused = downloads.Count > 0 && downloads.All(download => download.IsPaused);
        Percent = downloads.Count > 0 && downloads.All(download => download.TotalBytes is > 0)
            ? (int)Math.Clamp(downloads.Sum(download => download.BytesReceived) * 100d / downloads.Sum(download => download.TotalBytes!.Value), 0, 100)
            : null;
    }

    private string NameOf(DownloadSubject subject) => _names?.GetValueOrDefault(subject.Name) ?? subject.Name;

    private async Task ReadNamesAsync()
    {
        _names = ((await _packages.ReadAsync().ConfigureAwait(true)).Value ?? [])
            .ToDictionary(package => package.PackageId.Value, package => package.Name, StringComparer.Ordinal);

        // Through the screen, since it may have been read on another thread.
        OnChanged(null, EventArgs.Empty);
    }

    private void Say()
    {
        foreach (var follower in _followers.ToArray())
        {
            follower.Changed?.Invoke();
        }
    }

    private void Ask()
    {
        foreach (var follower in _followers.Where(follower => follower.Over.Count > 0).ToArray())
        {
            if (follower.Ended?.Invoke(follower.Over) ?? true)
            {
                follower.Over.Clear();
            }
        }
    }

    private void OnDownloadEnded(object? sender, DownloadRecord record) => OnScreen(() =>
    {
        // Who stopped it knows.
        if (record.Outcome == DownloadOutcome.Stopped || IsWatched)
        {
            return;
        }

        Finished++;
        Failed += record.Outcome == DownloadOutcome.Failed ? 1 : 0;
        Say();
    });

    private void OnChanged(object? sender, EventArgs e) => OnScreen(Look);

    private void OnScreen(Action work)
    {
        if (_screen is { } screen)
        {
            screen.Post(_ => work(), null);
        }
        else
        {
            work();
        }
    }

    public void Dispose()
    {
        _disposed = true;
        _downloads.Changed -= OnChanged;
        _downloads.Ended -= OnDownloadEnded;
        _activity.Changed -= OnChanged;
        _everySecond?.Dispose();
    }

    private sealed class Follower(LiveWork owner, Action? changed, Func<IReadOnlyCollection<PackageId>, bool>? ended) : IDisposable
    {
        public Action? Changed { get; } = changed;

        public Func<IReadOnlyCollection<PackageId>, bool>? Ended { get; } = ended;

        public HashSet<PackageId> Over { get; } = [];

        public void Dispose() => owner._followers.Remove(this);
    }
}
