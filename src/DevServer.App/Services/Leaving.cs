using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevServer.App.Presentation;
using DevServer.App.Resources;
using DevServer.Core.Abstractions;
using Microsoft.Extensions.Logging;

namespace DevServer.App.Services;

/// <summary>
/// What happens when DevServer is asked to close while it is doing something
/// (14-SOLUTION_ARCHITECTURE.md section 15.2, stages 2 and 3).
/// </summary>
/// <remarks>
/// The user is asked and can wait, stop the work, or keep DevServer open. The installer is not asked anything: the
/// work is stopped. Either way DevServer closes only when the work has really ended, which includes putting back what
/// it had changed, and what cannot be stopped is always waited for. Used from the thread of the window.
/// </remarks>
public sealed partial class Leaving : ObservableObject
{
    /// <summary>
    /// How long work that was asked to stop may take. Undoing an installation is a matter of seconds; after this it is
    /// more likely that something hangs, and the user has to know.
    /// </summary>
    internal static readonly TimeSpan StopLimit = TimeSpan.FromMinutes(1);

    /// <summary>
    /// Between two Packages of one list, and between an update and what follows it, nothing is running for a moment.
    /// </summary>
    private static readonly TimeSpan UsualSettle = TimeSpan.FromSeconds(1);

    private readonly IRunningWork _work;
    private readonly IDialogService _dialogs;
    private readonly ILogger<Leaving> _log;
    private readonly TimeProvider _time;
    private readonly TimeSpan _settle;

    private CancellationTokenSource? _waiting;
    private bool _asking;
    private bool _demanded;

    public Leaving(IRunningWork work, IDialogService dialogs, ILogger<Leaving> log)
        : this(work, dialogs, log, TimeProvider.System, UsualSettle)
    {
    }

    internal Leaving(IRunningWork work, IDialogService dialogs, ILogger<Leaving> log, TimeProvider time, TimeSpan settle)
    {
        _work = work;
        _dialogs = dialogs;
        _log = log;
        _time = time;
        _settle = settle;
    }

    /// <summary>Raised once, when nothing is in the way any more.</summary>
    public event EventHandler? Ready;

    /// <summary>Whether DevServer closes as soon as it can.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Message))]
    [NotifyPropertyChangedFor(nameof(CanStay))]
    [NotifyCanExecuteChangedFor(nameof(StayCommand))]
    private bool isWaiting;

    /// <summary>Whether what is running was asked to stop. What waits for an answer from the user then gets none.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Message))]
    private bool isStopping;

    /// <summary>Whether it was decided that DevServer closes now.</summary>
    public bool IsDecided { get; private set; }

    /// <summary>What it is waiting for, in the language of the moment.</summary>
    public string Message => !IsWaiting ? string.Empty : RunningWorkText.Waiting(_work.Current, IsStopping);

    /// <summary>The installer has already been told that DevServer closes.</summary>
    public bool CanStay => IsWaiting && !_demanded;

    /// <summary>Whether a window has to stay for now, because closing it would cut something off.</summary>
    /// <param name="isReplaced">Another window took its place, as after a change of the language. Nothing ends then.</param>
    public bool Holds(bool isReplaced) => !isReplaced && !IsDecided && _work.Current.Count > 0;

    /// <summary>Asks the user what to do, and does it.</summary>
    public void Ask()
    {
        if (_asking || _demanded || IsDecided)
        {
            return;
        }

        var running = _work.Current;

        if (running.Count == 0)
        {
            Decide();
            return;
        }

        DialogAnswer answer;
        _asking = true;

        try
        {
            answer = _dialogs.Choose(new DialogContent(
                Strings.Leaving_Title,
                RunningWorkText.Question(running),
                Strings.Leaving_Wait,
                Strings.Leaving_Stay,
                IsDestructive: false,
                AlternativeLabel: running.All(work => work.CanStop) ? Strings.Leaving_Stop : null)).Answer;
        }
        finally
        {
            _asking = false;
        }

        // The installer may have asked while the question was on the screen. It has the last word.
        if (_demanded || IsDecided)
        {
            return;
        }

        if (answer is DialogAnswer.Confirmed or DialogAnswer.Alternative)
        {
            _ = LeaveAsync(stop: answer == DialogAnswer.Alternative);
        }
        else
        {
            Stay();
        }
    }

    /// <summary>Stops everything and closes, without asking. What cannot be stopped is waited for.</summary>
    public Task DemandAsync()
    {
        if (_demanded || IsDecided)
        {
            return Task.CompletedTask;
        }

        _demanded = true;
        OnPropertyChanged(nameof(CanStay));
        StayCommand.NotifyCanExecuteChanged();

        return LeaveAsync(stop: true);
    }

    /// <summary>
    /// Windows is signing out and grants a few seconds. Everything is asked to stop, and this returns when it has, or
    /// when <paramref name="limit"/> is over.
    /// </summary>
    /// <returns>Whether everything ended.</returns>
    public bool EndSession(TimeSpan limit)
    {
        IsDecided = true;

        using var changed = new AutoResetEvent(false);
        void OnChanged(object? sender, EventArgs e)
        {
            StopAll();

            try
            {
                changed.Set();
            }
            catch (ObjectDisposedException)
            {
                // Nobody waits any more.
            }
        }

        _work.Changed += OnChanged;

        try
        {
            StopAll();
            var began = _time.GetTimestamp();

            while (_work.Current is { Count: > 0 } running)
            {
                var left = limit - _time.GetElapsedTime(began);

                if (left <= TimeSpan.Zero || !changed.WaitOne(left))
                {
                    _log.LogWarning("Windows ends the session while {Count} operations are running", running.Count);
                    return _work.Current.Count == 0;
                }
            }

            return true;
        }
        finally
        {
            _work.Changed -= OnChanged;
        }
    }

    /// <summary>DevServer stays open after all. What was stopped stays stopped.</summary>
    [RelayCommand(CanExecute = nameof(CanStay))]
    private void Stay()
    {
        _waiting?.Cancel();
        _waiting = null;
        IsStopping = false;
        IsWaiting = false;
    }

    /// <summary>Closes when nothing is running.</summary>
    internal async Task LeaveAsync(bool stop)
    {
        // Asked again, and answered differently.
        _waiting?.Cancel();

        using var waiting = new CancellationTokenSource();
        _waiting = waiting;

        var changed = new SemaphoreSlim(0);
        void OnChanged(object? sender, EventArgs e)
        {
            // Here, so that what begins only now is stopped before it does anything.
            if (stop)
            {
                StopAll();
            }

            changed.Release();
        }

        IsStopping = stop;
        IsWaiting = true;
        _work.Changed += OnChanged;

        try
        {
            if (stop)
            {
                StopAll();
            }

            long? asked = null;

            while (true)
            {
                var running = _work.Current;

                if (running.Count == 0)
                {
                    if (!await changed.WaitAsync(_settle, waiting.Token).ConfigureAwait(true) && _work.Current.Count == 0)
                    {
                        Decide();
                        return;
                    }

                    continue;
                }

                OnPropertyChanged(nameof(Message));

                // Only what was really asked to stop can take too long.
                asked = stop && running.Any(work => work.CanStop) ? asked ?? _time.GetTimestamp() : null;
                var left = asked is { } since ? StopLimit - _time.GetElapsedTime(since) : Timeout.InfiniteTimeSpan;

                if (asked is not null && left <= TimeSpan.Zero)
                {
                    GiveUp(running);
                    return;
                }

                await changed.WaitAsync(left, waiting.Token).ConfigureAwait(true);
            }
        }
        catch (OperationCanceledException)
        {
            // Whoever ended this has already said what happens now.
        }
        finally
        {
            _work.Changed -= OnChanged;

            if (_waiting == waiting)
            {
                _waiting = null;
            }
        }
    }

    private void StopAll()
    {
        foreach (var work in _work.Current.Where(work => work.CanStop))
        {
            _work.Stop(work.Id);
        }
    }

    private void Decide()
    {
        IsDecided = true;

        // Nothing is waited for any more. The installer hears it too, and does not wait for ever for a program that
        // hangs while it ends.
        IsWaiting = false;
        Ready?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Closing now would leave half of something, so DevServer stays and says so.</summary>
    private void GiveUp(IReadOnlyList<RunningWorkItem> running)
    {
        _log.LogError("DevServer stays open: {Names} did not stop within {Limit}", string.Join(", ", running.Select(work => work.Name)), StopLimit);

        _demanded = false;
        _waiting = null;
        IsStopping = false;
        IsWaiting = false;

        _dialogs.ShowError(Strings.Leaving_Title, Strings.Format(nameof(Strings.Leaving_NotStopped), RunningWorkText.List(running)));
    }
}
