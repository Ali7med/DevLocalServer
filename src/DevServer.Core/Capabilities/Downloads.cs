using DevServer.Core.Abstractions;
using DevServer.Core.Results;

namespace DevServer.Core.Capabilities;

/// <inheritdoc />
public sealed class Downloads : IDownloads
{
    private readonly Lock _gate = new();
    private readonly List<Transfer> _current = [];
    private readonly IDownloadHistory? _history;
    private readonly TimeProvider _time;

    public Downloads(IDownloadHistory? history = null, TimeProvider? time = null)
    {
        _history = history;
        _time = time ?? TimeProvider.System;
    }

    /// <inheritdoc />
    public event EventHandler? Changed;

    /// <inheritdoc />
    public event EventHandler<DownloadRecord>? Ended;

    /// <inheritdoc />
    public IReadOnlyList<DownloadState> Current
    {
        get
        {
            Transfer[] current;

            lock (_gate)
            {
                current = [.. _current];
            }

            return [.. current.Select(transfer => transfer.State())];
        }
    }

    /// <inheritdoc />
    public IDownload Begin(DownloadSubject subject, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(subject);

        var transfer = new Transfer(this, subject, cancellationToken);

        lock (_gate)
        {
            _current.Add(transfer);
        }

        Changed?.Invoke(this, EventArgs.Empty);

        return transfer;
    }

    /// <inheritdoc />
    public void Stop(Guid id) => Find(id)?.Stop();

    /// <inheritdoc />
    public void Pause(Guid id) => Find(id)?.Pause(unreachable: false);

    /// <inheritdoc />
    public void Resume(Guid id) => Find(id)?.Resume();

    private Transfer? Find(Guid id)
    {
        lock (_gate)
        {
            return _current.Find(transfer => transfer.Id == id);
        }
    }

    /// <inheritdoc />
    public Task<OperationResult<IReadOnlyList<DownloadRecord>>> EarlierAsync(CancellationToken cancellationToken = default) =>
        _history?.ReadAsync(cancellationToken) ?? Task.FromResult(OperationResult<IReadOnlyList<DownloadRecord>>.Success([]));

    /// <inheritdoc />
    public async Task<OperationResult> ForgetAsync(CancellationToken cancellationToken = default)
    {
        if (_history is null)
        {
            return OperationResult.Success();
        }

        var result = await _history.ClearAsync(cancellationToken).ConfigureAwait(false);
        Changed?.Invoke(this, EventArgs.Empty);

        return result;
    }

    private async Task EndAsync(Transfer transfer, DownloadRecord record)
    {
        // Kept first, so that whoever is told of the change finds it there. What cannot be kept is no
        // reason to fail a download that worked, and the history has written why to the log.
        if (_history is not null)
        {
            await _history.AddAsync(record, CancellationToken.None).ConfigureAwait(false);
        }

        lock (_gate)
        {
            _current.Remove(transfer);
        }

        Ended?.Invoke(this, record);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private sealed class Transfer : IDownload
    {
        /// <summary>How many whole seconds are kept.</summary>
        private const int Kept = 120;

        /// <summary>One second alone jumps about; what is shown as the speed is the average of a few.</summary>
        private const int Smoothed = 3;

        private readonly Lock _gate = new();
        private readonly Downloads _owner;
        private readonly CancellationTokenSource _stop;
        private readonly DateTimeOffset _startedAt;
        private readonly Queue<long> _rates = new();
        private readonly DownloadSubject _subject;

        // Counted from the first address, so that the wait before it is not a slow download.
        private long? _began;
        private TimeSpan? _took;
        private long _second;
        private long _inSecond;
        private long _highest;
        private long _received;
        private long _ever;
        private long? _total;
        private Uri? _address;
        private int _ended;

        // A pause is no part of how long it takes, and no slow download either.
        private CancellationTokenSource _flowing = new();
        private TaskCompletionSource? _resumed;
        private long _pausedAt;
        private TimeSpan _paused;
        private bool _beganAgain;
        private bool _unreachable;

        public Transfer(Downloads owner, DownloadSubject subject, CancellationToken cancellationToken)
        {
            _owner = owner;
            _subject = subject;
            _startedAt = owner._time.GetUtcNow();
            _stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            Token = _stop.Token;
        }

        public Guid Id { get; } = Guid.NewGuid();

        public CancellationToken Token { get; }

        public CancellationToken Flowing
        {
            get
            {
                lock (_gate)
                {
                    return _flowing.Token;
                }
            }
        }

        public Task ResumedAsync(CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                return _resumed?.Task.WaitAsync(cancellationToken) ?? Task.CompletedTask;
            }
        }

        public void GoesOnFrom(long position)
        {
            lock (_gate)
            {
                _beganAgain |= position == 0 && _received > 0;
                _received = position;
            }
        }

        public void NotReached() => Pause(unreachable: true);

        public void Pause(bool unreachable)
        {
            CancellationTokenSource flowing;

            lock (_gate)
            {
                if (!CanPause)
                {
                    return;
                }

                CloseSeconds();
                _pausedAt = _owner._time.GetTimestamp();
                _resumed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                _unreachable = unreachable;
                flowing = _flowing;
            }

            // Outside the lock: whoever waits for it goes on in here.
            flowing.Cancel();
            _owner.Changed?.Invoke(_owner, EventArgs.Empty);
        }

        public void Resume()
        {
            lock (_gate)
            {
                if (_resumed is null)
                {
                    return;
                }

                GoOn();
            }

            _owner.Changed?.Invoke(_owner, EventArgs.Empty);
        }

        private bool CanPause => _ended == 0 && _resumed is null && _address is not null && _took is null;

        private void GoOn()
        {
            if (_resumed is not { } resumed)
            {
                return;
            }

            _paused += _owner._time.GetElapsedTime(_pausedAt);
            _flowing = new CancellationTokenSource();
            _unreachable = false;
            _resumed = null;
            resumed.SetResult();
        }

        public void From(Uri address, long? totalBytes)
        {
            lock (_gate)
            {
                _beganAgain = false;
                _began ??= _owner._time.GetTimestamp();
                _took = null;
                _address = address;
                _total = totalBytes;
                _received = 0;
            }
        }

        public void Received(int bytes)
        {
            lock (_gate)
            {
                CloseSeconds();
                _inSecond += bytes;
                _received += bytes;
                _ever += bytes;
            }
        }

        public void Checking()
        {
            lock (_gate)
            {
                // Paused at its very last byte: there is nothing left to wait for.
                GoOn();
                CloseSeconds();
                _took = Elapsed();
            }
        }

        public void Stop()
        {
            lock (_gate)
            {
                if (_ended == 0)
                {
                    _stop.Cancel();
                }
            }
        }

        public async Task EndAsync(DownloadOutcome outcome, string? problemCode = null)
        {
            DownloadRecord record;

            lock (_gate)
            {
                if (_ended != 0)
                {
                    return;
                }

                _ended = 1;
                record = new DownloadRecord
                {
                    Id = Id,
                    Subject = _subject,
                    Address = _address,
                    StartedAt = _startedAt,
                    Took = _took ?? Elapsed(),
                    BytesReceived = _received,
                    TotalBytes = _total,
                    Outcome = outcome,
                    ProblemCode = problemCode,
                };
            }

            await _owner.EndAsync(this, record).ConfigureAwait(false);
        }

        public async ValueTask DisposeAsync()
        {
            await EndAsync(Token.IsCancellationRequested ? DownloadOutcome.Stopped : DownloadOutcome.Failed).ConfigureAwait(false);
            _stop.Dispose();
        }

        public DownloadState State()
        {
            lock (_gate)
            {
                // Also when nothing arrives: a connection that is silent has a speed of nothing.
                CloseSeconds();
                var elapsed = _took ?? Elapsed();
                var last = _rates.Skip(Math.Max(0, _rates.Count - Smoothed)).ToArray();

                return new DownloadState
                {
                    Id = Id,
                    Subject = _subject,
                    Address = _address,
                    StartedAt = _startedAt,
                    BytesReceived = _received,
                    TotalBytes = _total,
                    IsChecking = _took is not null,
                    IsPaused = _resumed is not null,
                    CanPause = CanPause,
                    BeganAgain = _beganAgain,
                    IsUnreachable = _unreachable,
                    Rates = [.. _rates],
                    Rate = _took is not null || _resumed is not null ? 0 : last.Length > 0 ? (long)last.Average() : PerSecond(_ever, elapsed),
                    HighestRate = Math.Max(_highest, _rates.Count == 0 ? PerSecond(_ever, elapsed) : 0),
                    AverageRate = PerSecond(_ever, elapsed),
                };
            }
        }

        private TimeSpan Elapsed() => _began is not { } began ? TimeSpan.Zero
            : (_resumed is null ? _owner._time.GetElapsedTime(began) : _owner._time.GetElapsedTime(began, _pausedAt)) - _paused;

        // Of less than half a second nothing can be said.
        private static long PerSecond(long bytes, TimeSpan elapsed) =>
            elapsed.TotalSeconds < 0.5 ? 0 : (long)(bytes / elapsed.TotalSeconds);

        private void CloseSeconds()
        {
            if (_took is not null)
            {
                return;
            }

            var now = (long)Elapsed().TotalSeconds;

            // After a long silence, such as a computer that slept, only as many as are kept.
            if (now - _second > Kept)
            {
                _second = now - Kept;
            }

            for (; _second < now; _second++)
            {
                _rates.Enqueue(_inSecond);
                _highest = Math.Max(_highest, _inSecond);
                _inSecond = 0;

                if (_rates.Count > Kept)
                {
                    _rates.Dequeue();
                }
            }
        }
    }
}
