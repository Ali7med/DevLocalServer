using DevServer.Core.Abstractions;

namespace DevServer.Core.Capabilities;

/// <inheritdoc cref="IKeptDiskUsage"/>
public sealed class KeptDiskUsage : IKeptDiskUsage, IDisposable
{
    /// <summary>Files change without this application too, so no number is good for ever.</summary>
    public static readonly TimeSpan GoodFor = TimeSpan.FromHours(6);

    private readonly IDiskUsageReporter _reporter;
    private readonly IPackageActivity _activity;
    private readonly IDownloads _downloads;
    private readonly IClock _clock;
    private readonly SemaphoreSlim _turn = new(1);
    private readonly Lock _gate = new();
    private DiskUsage? _last;

    /// <summary>Counts what may have changed the areas, and which count <see cref="_last"/> was measured at.</summary>
    private int _changes;
    private int _measuredAt = -1;

    public KeptDiskUsage(IDiskUsageReporter reporter, IPackageActivity activity, IDownloads downloads, IClock clock)
    {
        _reporter = reporter;
        _activity = activity;
        _downloads = downloads;
        _clock = clock;
        _activity.Changed += OnChanged;
        _downloads.Ended += OnDownloadEnded;
    }

    /// <inheritdoc />
    public DiskUsage? Last
    {
        get
        {
            lock (_gate)
            {
                return _last;
            }
        }
    }

    /// <inheritdoc />
    public bool IsCurrent
    {
        get
        {
            lock (_gate)
            {
                return _last is { Packages.IsSuccess: true, Artifacts.IsSuccess: true } last &&
                    _measuredAt == _changes && _clock.UtcNow - last.MeasuredAt < GoodFor;
            }
        }
    }

    /// <inheritdoc />
    public async Task<DiskUsage?> RefreshAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await _turn.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return null;
        }

        try
        {
            if (IsCurrent)
            {
                return Last;
            }

            int changes;

            lock (_gate)
            {
                // Before measuring: what ends meanwhile may be counted in half.
                changes = _changes;
            }

            var packages = await _reporter.MeasureAsync(DiskArea.InstalledPackages, cancellationToken).ConfigureAwait(false);
            var artifacts = await _reporter.MeasureAsync(DiskArea.RetrievedArtifacts, cancellationToken).ConfigureAwait(false);

            if (packages.IsCancelled || artifacts.IsCancelled)
            {
                return null;
            }

            lock (_gate)
            {
                _measuredAt = changes;
                return _last = new DiskUsage(packages, artifacts, _clock.UtcNow);
            }
        }
        finally
        {
            _turn.Release();
        }
    }

    /// <inheritdoc />
    public void Forget() => OnChanged(this, EventArgs.Empty);

    public void Dispose()
    {
        _activity.Changed -= OnChanged;
        _downloads.Ended -= OnDownloadEnded;
    }

    private void OnDownloadEnded(object? sender, DownloadRecord record) => OnChanged(sender, EventArgs.Empty);

    // Also when an operation begins. It is over by the next visit, and then this is one count more.
    private void OnChanged(object? sender, EventArgs e)
    {
        lock (_gate)
        {
            _changes++;
        }
    }
}
