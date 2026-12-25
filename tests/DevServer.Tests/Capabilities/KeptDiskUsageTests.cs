using DevServer.Core.Abstractions;
using DevServer.Core.Capabilities;
using DevServer.Core.Domain;
using DevServer.Core.Results;
using DevServer.Tests.Support;
using Xunit;

namespace DevServer.Tests.Capabilities;

/// <summary>The size of what is installed and downloaded, kept between visits.</summary>
public sealed class KeptDiskUsageTests
{
    private readonly TestClock _clock = new();
    private readonly PackageActivity _activity = new();
    private readonly Downloads _downloads = new();
    private readonly FakeDiskUsageReporter _disk = new FakeDiskUsageReporter()
        .Answer(DiskArea.InstalledPackages, OperationResult<long>.Success(100))
        .Answer(DiskArea.RetrievedArtifacts, OperationResult<long>.Success(20));

    private KeptDiskUsage Kept(IDiskUsageReporter? reporter = null) => new(reporter ?? _disk, _activity, _downloads, _clock);

    private int Measurements => _disk.Asked.Count / 2;

    [Fact]
    public async Task It_is_measured_once_and_shown_at_once_afterwards()
    {
        using var kept = Kept();
        Assert.Null(kept.Last);
        Assert.False(kept.IsCurrent);

        var first = await kept.RefreshAsync();
        Assert.Equal((100, 20, _clock.UtcNow), (first!.Packages.Value, first.Artifacts.Value, first.MeasuredAt));

        _clock.UtcNow += TimeSpan.FromHours(5);
        Assert.Same(first, kept.Last);
        Assert.Same(first, await kept.RefreshAsync());
        Assert.Equal(1, Measurements);
    }

    [Fact]
    public async Task It_is_measured_again_after_an_operation_after_a_download_and_after_some_hours()
    {
        using var kept = Kept();
        var first = await kept.RefreshAsync();

        _activity.Begin(Id("sample"), PackageWorkKind.Remove).Dispose();

        // What was measured is still there to show meanwhile.
        Assert.Same(first, kept.Last);
        Assert.False(kept.IsCurrent);
        await kept.RefreshAsync();
        Assert.Equal(2, Measurements);

        var download = _downloads.Begin(new DownloadSubject("sample.zip"));
        await download.EndAsync(DownloadOutcome.Completed);
        await kept.RefreshAsync();
        Assert.Equal(3, Measurements);

        _clock.UtcNow += KeptDiskUsage.GoodFor;
        await kept.RefreshAsync();
        await kept.RefreshAsync();
        Assert.Equal(4, Measurements);
    }

    [Fact]
    public async Task What_ends_during_a_measurement_may_be_missing_in_it()
    {
        using var kept = Kept();
        _disk.WhenAsked = () => _activity.Begin(Id("sample"), PackageWorkKind.Install).Dispose();
        await kept.RefreshAsync();
        _disk.WhenAsked = null;

        Assert.False(kept.IsCurrent);
    }

    [Fact]
    public async Task An_area_that_could_not_be_measured_is_said_and_tried_again()
    {
        _disk.Answer(DiskArea.InstalledPackages, OperationResult<long>.Failure(Problem.Warning(ProblemCodes.DiskUsageUnreadable)));
        using var kept = Kept();

        Assert.False((await kept.RefreshAsync())!.Packages.IsSuccess);

        _disk.Answer(DiskArea.InstalledPackages, OperationResult<long>.Success(100));
        Assert.Equal(100, (await kept.RefreshAsync())!.Packages.Value);
    }

    [Fact]
    public async Task A_user_who_leaves_stops_it_and_two_never_run_beside_each_other()
    {
        var slow = new Slow();
        using var kept = Kept(slow);
        using var left = new CancellationTokenSource();

        var first = kept.RefreshAsync(left.Token);
        var second = kept.RefreshAsync();
        await slow.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.False(second.IsCompleted);

        await left.CancelAsync();
        Assert.Null(await first.WaitAsync(TimeSpan.FromSeconds(10)));

        // The one that came back meanwhile gets a number all the same.
        slow.Finish();
        Assert.Equal(7, (await second.WaitAsync(TimeSpan.FromSeconds(10)))!.Packages.Value);
        Assert.Equal(1, slow.Most);
    }

    private static PackageId Id(string value) => PackageId.TryCreate(value, out var id) ? id.Value : default;

    /// <summary>Walks until it is let go, or stopped.</summary>
    private sealed class Slow : IDiskUsageReporter
    {
        private readonly TaskCompletionSource _end = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _running;

        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public int Most { get; private set; }

        public void Finish() => _end.TrySetResult();

        public async Task<OperationResult<long>> MeasureAsync(DiskArea area, CancellationToken cancellationToken = default)
        {
            Most = Math.Max(Most, Interlocked.Increment(ref _running));
            Started.TrySetResult();

            try
            {
                await _end.Task.WaitAsync(cancellationToken);
                return OperationResult<long>.Success(7);
            }
            catch (OperationCanceledException)
            {
                return OperationResult<long>.Cancelled();
            }
            finally
            {
                Interlocked.Decrement(ref _running);
            }
        }
    }
}
