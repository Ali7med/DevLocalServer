namespace DevServer.Tests.Support;

/// <summary>A clock that a test sets, with timers that run only when the test lets them.</summary>
internal sealed class TestTime : TimeProvider
{
    private readonly List<Timer> _timers = [];

    public DateTimeOffset Now { get; set; } = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

    /// <summary>How many timers are waiting.</summary>
    public int Timers => _timers.Count;

    public override DateTimeOffset GetUtcNow() => Now;

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var timer = new Timer(this, () => callback(state));
        _timers.Add(timer);
        return timer;
    }

    /// <summary>Lets this much time pass, and then every timer run once.</summary>
    public void Pass(TimeSpan time)
    {
        Now += time;

        foreach (var timer in _timers.ToArray())
        {
            timer.Run();
        }
    }

    private sealed class Timer(TestTime owner, Action run) : ITimer
    {
        public void Run() => run();

        public bool Change(TimeSpan dueTime, TimeSpan period) => true;

        public void Dispose() => owner._timers.Remove(this);

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
