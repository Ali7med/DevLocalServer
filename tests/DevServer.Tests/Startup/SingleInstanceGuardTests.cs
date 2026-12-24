using DevServer.App.Startup;
using Xunit;

namespace DevServer.Tests.Startup;

/// <summary>
/// Verifies the single-instance rule of CR-18: one instance per user, and a second
/// launch that signals the first rather than starting alongside it.
/// </summary>
public sealed class SingleInstanceGuardTests
{
    /// <summary>
    /// Each test uses its own identifier. Sharing one would make the tests depend on
    /// execution order — and on any real instance of the application that happened to be
    /// running on the machine.
    /// </summary>
    private static string UniqueId() => $"DevServer.Test.{Guid.NewGuid():N}";

    [Fact]
    public void First_acquirer_is_primary()
    {
        var id = UniqueId();

        using var first = SingleInstanceGuard.Acquire(id);

        Assert.True(first.IsPrimary);
    }

    [Fact]
    public void Second_acquirer_is_not_primary_while_the_first_holds_it()
    {
        // The case the rule exists for: two instances sharing one operational store and
        // controlling the same child processes would break C21, C22 and Rule 12.
        var id = UniqueId();

        using var first = SingleInstanceGuard.Acquire(id);
        using var second = SingleInstanceGuard.Acquire(id);

        Assert.True(first.IsPrimary);
        Assert.False(second.IsPrimary);
    }

    [Fact]
    public void A_second_launch_can_ask_the_first_to_close()
    {
        var id = UniqueId();
        using var asked = new ManualResetEventSlim();
        using var first = SingleInstanceGuard.Acquire(id);
        first.ListenForExit(asked.Set);

        using var second = SingleInstanceGuard.Acquire(id);
        second.RequestExit();

        Assert.True(asked.Wait(TimeSpan.FromSeconds(5)));
    }

    private static readonly TimeSpan Often = TimeSpan.FromMilliseconds(20);

    [Fact]
    public async Task One_that_says_it_is_busy_is_waited_for_however_long_it_takes()
    {
        // The installer asks for the files while a database is being restored.
        var id = UniqueId();
        var asked = 0;
        var first = SingleInstanceGuard.Acquire(id);
        first.ListenForExit(() =>
        {
            Interlocked.Increment(ref asked);
            first.IsBusy = true;
        });

        var closing = SingleInstanceGuard.CloseRunningAsync(id, patience: TimeSpan.FromMilliseconds(400), Often);
        await Task.Delay(1000);
        Assert.False(closing.IsCompleted);
        Assert.True(asked > 0);

        first.Dispose();
        using var alone = await closing.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(alone!.IsPrimary);
    }

    [Fact]
    public async Task One_that_stays_open_after_all_is_not_waited_for_or_asked_again()
    {
        var id = UniqueId();
        var asked = 0;
        using var first = SingleInstanceGuard.Acquire(id);
        first.ListenForExit(() =>
        {
            Interlocked.Increment(ref asked);
            first.IsBusy = true;
        });

        var closing = SingleInstanceGuard.CloseRunningAsync(id, patience: TimeSpan.FromMilliseconds(400), Often);
        await Task.Delay(300);
        var before = asked;
        first.IsBusy = false;

        Assert.Null(await closing.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Equal(before, asked);
    }

    [Fact]
    public async Task One_that_does_not_answer_is_given_up_on()
    {
        var id = UniqueId();
        using var first = SingleInstanceGuard.Acquire(id);

        Assert.Null(await SingleInstanceGuard.CloseRunningAsync(id, patience: TimeSpan.FromMilliseconds(100), Often));
        Assert.True((await SingleInstanceGuard.CloseRunningAsync(UniqueId(), TimeSpan.Zero, Often))!.IsPrimary);
    }

    [Fact]
    public void Ownership_is_released_on_dispose()
    {
        // Exit must leave nothing behind. A guard that held its mutex past disposal would
        // make the application unlaunchable until the machine was restarted.
        var id = UniqueId();

        using (var first = SingleInstanceGuard.Acquire(id))
        {
            Assert.True(first.IsPrimary);
        }

        using var afterRestart = SingleInstanceGuard.Acquire(id);

        Assert.True(afterRestart.IsPrimary);
    }

    [Fact]
    public void Different_applications_do_not_exclude_each_other()
    {
        using var one = SingleInstanceGuard.Acquire(UniqueId());
        using var another = SingleInstanceGuard.Acquire(UniqueId());

        Assert.True(one.IsPrimary);
        Assert.True(another.IsPrimary);
    }

    [Fact]
    public async Task Primary_is_notified_when_a_second_launch_signals()
    {
        // Without this, a second launch would appear to do nothing at all, which reads as
        // the application being broken rather than already running.
        var id = UniqueId();
        using var notified = new ManualResetEventSlim(false);

        using var primary = SingleInstanceGuard.Acquire(id);
        primary.ListenForActivation(() => notified.Set());

        using (var second = SingleInstanceGuard.Acquire(id))
        {
            Assert.False(second.IsPrimary);
            second.SignalPrimary();
        }

        var arrived = await Task.Run(() => notified.Wait(TimeSpan.FromSeconds(5)));

        Assert.True(arrived);
    }

    [Fact]
    public void Acquire_rejects_an_empty_identifier()
    {
        Assert.Throws<ArgumentException>(() => SingleInstanceGuard.Acquire("  "));
    }

    [Fact]
    public void Dispose_is_idempotent()
    {
        // OnExit can run more than once in WPF; a guard that threw on the second disposal
        // would turn an orderly exit into a crash report.
        var guard = SingleInstanceGuard.Acquire(UniqueId());

        guard.Dispose();
        guard.Dispose();
    }
}
