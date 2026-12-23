using DevServer.Core.Abstractions;
using DevServer.Core.Capabilities;
using DevServer.Core.Results;
using Xunit;

namespace DevServer.Tests.Capabilities;

/// <summary>What is counted of a download while it runs, and what is kept of it (CR-85).</summary>
public sealed class DownloadsTests
{
    private static readonly Uri Address = new("https://example.test/a.zip");

    private readonly Clock _clock = new();
    private readonly History _history = new();
    private readonly Downloads _downloads;

    public DownloadsTests() => _downloads = new Downloads(_history, _clock);

    [Fact]
    public async Task The_speed_is_what_arrived_in_each_whole_second()
    {
        await using var download = _downloads.Begin(new DownloadSubject("one", "1.0"));

        // The wait for an answer is not a slow download.
        _clock.Pass(5);
        Assert.Null(Assert.Single(_downloads.Current).Address);
        download.From(Address, 1000);

        download.Received(100);
        _clock.Pass(1);
        download.Received(300);
        _clock.Pass(1);
        download.Received(50);

        var state = Assert.Single(_downloads.Current);
        Assert.Equal([100, 300], state.Rates);
        Assert.Equal((450, 1000L, 200, 300, 225), (state.BytesReceived, state.TotalBytes, state.Rate, state.HighestRate, state.AverageRate));
        Assert.Equal(Address, state.Address);

        // Silence is a speed of nothing, and is seen without anything arriving.
        _clock.Pass(4);
        state = Assert.Single(_downloads.Current);
        Assert.Equal([100, 300, 50, 0, 0, 0], state.Rates);
        Assert.Equal(0, state.Rate);
    }

    [Fact]
    public async Task Two_minutes_are_kept_and_the_best_second_of_all()
    {
        await using var download = _downloads.Begin(new DownloadSubject("one"));
        download.From(Address, null);
        download.Received(900);

        for (var second = 0; second < 200; second++)
        {
            _clock.Pass(1);
            download.Received(10);
        }

        var state = Assert.Single(_downloads.Current);
        Assert.Equal(120, state.Rates.Count);
        Assert.Equal((10, 900), (state.Rate, state.HighestRate));

        // A computer that slept for a day.
        _clock.Pass(86400);
        Assert.Equal(120, Assert.Single(_downloads.Current).Rates.Count);
    }

    [Fact]
    public async Task Another_address_begins_from_nothing()
    {
        await using var download = _downloads.Begin(new DownloadSubject("one"));
        download.From(Address, 100);
        download.Received(60);
        download.From(new Uri("https://other.test/a.zip"), 100);
        download.Received(10);

        var state = Assert.Single(_downloads.Current);
        Assert.Equal((10, "other.test"), (state.BytesReceived, state.Address!.Host));
    }

    [Fact]
    public async Task What_is_over_is_kept_without_the_time_it_took_to_check()
    {
        var changes = 0;
        _downloads.Changed += (_, _) => changes++;
        var download = _downloads.Begin(new DownloadSubject("one", "1.0"));
        download.From(Address, 100);
        download.Received(100);
        _clock.Pass(2);
        download.Checking();
        _clock.Pass(30);
        Assert.True(Assert.Single(_downloads.Current).IsChecking);

        await download.EndAsync(DownloadOutcome.Completed);
        await download.EndAsync(DownloadOutcome.Failed, "late");
        await download.DisposeAsync();

        Assert.Empty(_downloads.Current);
        var record = Assert.Single(_history.Records);
        Assert.Equal((DownloadOutcome.Completed, null, TimeSpan.FromSeconds(2), 100), (record.Outcome, record.ProblemCode, record.Took, record.BytesReceived));
        Assert.Equal(2, changes);
    }

    [Fact]
    public async Task One_is_stopped_without_the_others()
    {
        using var caller = new CancellationTokenSource();
        var first = _downloads.Begin(new DownloadSubject("one"), caller.Token);
        var second = _downloads.Begin(new DownloadSubject("two"), caller.Token);

        _downloads.Stop(_downloads.Current[0].Id);
        Assert.Equal((true, false, false), (first.Token.IsCancellationRequested, second.Token.IsCancellationRequested, caller.IsCancellationRequested));

        // Nobody said how it ended.
        await first.DisposeAsync();
        await second.DisposeAsync();
        Assert.Equal([DownloadOutcome.Stopped, DownloadOutcome.Failed], _history.Records.Select(record => record.Outcome));

        _downloads.Stop(Guid.NewGuid());
        Assert.Empty(_downloads.Current);
    }

    [Fact]
    public async Task A_pause_is_no_slow_download()
    {
        await using var download = _downloads.Begin(new DownloadSubject("one"));
        var id = _downloads.Current[0].Id;

        // There is nothing to keep yet.
        _downloads.Pause(id);
        Assert.False(_downloads.Current[0].IsPaused);
        Assert.False(_downloads.Current[0].CanPause);

        download.From(Address, 1000);
        download.Received(100);
        _clock.Pass(1);
        var flowing = download.Flowing;
        Assert.True(download.ResumedAsync(default).IsCompleted);

        _downloads.Pause(id);
        var resumed = download.ResumedAsync(default);
        _clock.Pass(600);

        var state = _downloads.Current[0];
        Assert.Equal((true, false, 0, 100), (state.IsPaused, state.CanPause, state.Rate, state.AverageRate));
        Assert.Equal([100], state.Rates);
        Assert.True(flowing.IsCancellationRequested);
        Assert.False(resumed.IsCompleted);

        _downloads.Resume(id);
        await resumed.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(download.Flowing.IsCancellationRequested);
        download.GoesOnFrom(100);
        download.Received(300);
        _clock.Pass(1);

        state = _downloads.Current[0];
        Assert.Equal([100, 300], state.Rates);
        Assert.Equal((400, 200, false, false), (state.BytesReceived, state.AverageRate, state.IsPaused, state.BeganAgain));

        download.Checking();
        _downloads.Pause(id);
        Assert.False(_downloads.Current[0].IsPaused);
        await download.EndAsync(DownloadOutcome.Completed);
        Assert.Equal(TimeSpan.FromSeconds(2), Assert.Single(_history.Records).Took);
    }

    [Fact]
    public async Task What_became_of_a_pause_is_told()
    {
        var download = _downloads.Begin(new DownloadSubject("one"));
        var id = _downloads.Current[0].Id;
        download.From(Address, 1000);
        download.Received(100);
        _downloads.Pause(id);
        _downloads.Resume(id);

        download.NotReached();
        Assert.Equal((true, true), (_downloads.Current[0].IsPaused, _downloads.Current[0].IsUnreachable));

        _downloads.Resume(id);
        download.GoesOnFrom(0);
        Assert.Equal((false, false, true, 0), (_downloads.Current[0].IsPaused, _downloads.Current[0].IsUnreachable, _downloads.Current[0].BeganAgain, _downloads.Current[0].BytesReceived));

        // Stopped while it is paused: whoever waits is let go.
        _downloads.Pause(id);
        var waiting = download.ResumedAsync(download.Token);
        _downloads.Stop(id);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);

        DownloadRecord? told = null;
        _downloads.Ended += (_, record) => told = record;
        await download.DisposeAsync();
        Assert.Equal(DownloadOutcome.Stopped, told?.Outcome);
    }

    [Fact]
    public async Task A_list_that_cannot_be_written_does_not_spoil_the_download()
    {
        _history.Fails = true;
        var download = _downloads.Begin(new DownloadSubject("one"));

        await download.EndAsync(DownloadOutcome.Completed);

        Assert.Empty(_downloads.Current);
    }

    private sealed class Clock : TimeProvider
    {
        private long _now;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => _now;

        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UnixEpoch.AddTicks(_now);

        public void Pass(int seconds) => _now += seconds * TimeSpan.TicksPerSecond;
    }

    private sealed class History : IDownloadHistory
    {
        public List<DownloadRecord> Records { get; } = [];

        public bool Fails { get; set; }

        public Task<OperationResult> AddAsync(DownloadRecord record, CancellationToken cancellationToken = default)
        {
            Records.Add(record);
            return Task.FromResult(Fails ? OperationResult.Failure(Problem.Error(ProblemCodes.DownloadHistoryUnavailable)) : OperationResult.Success());
        }

        public Task<OperationResult<IReadOnlyList<DownloadRecord>>> ReadAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(OperationResult<IReadOnlyList<DownloadRecord>>.Success(Records));

        public Task<OperationResult> ClearAsync(CancellationToken cancellationToken = default)
        {
            Records.Clear();
            return Task.FromResult(OperationResult.Success());
        }
    }
}
