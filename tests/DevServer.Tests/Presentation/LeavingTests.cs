using System.Windows;
using DevServer.App.Presentation;
using DevServer.App.Resources;
using DevServer.App.Services;
using DevServer.Core.Abstractions;
using DevServer.Core.Capabilities;
using DevServer.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DevServer.Tests.Presentation;

/// <summary>What happens when DevServer is closed while it is doing something.</summary>
public sealed class LeavingTests
{
    private static readonly TimeSpan Soon = TimeSpan.FromSeconds(10);

    private readonly RunningWork _work = new();
    private readonly FakeDialogService _dialogs = new();
    private readonly Clock _clock = new();
    private readonly Leaving _leaving;
    private readonly TaskCompletionSource _left = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public LeavingTests()
    {
        _leaving = new Leaving(_work, _dialogs, NullLogger<Leaving>.Instance, _clock, TimeSpan.FromMilliseconds(20));
        _leaving.Ready += (_, _) => _left.SetResult();
    }

    /// <summary>Work that takes a while to put back what it did, as a real one does.</summary>
    private IRunningWorkHandle Working(string name = "shop", bool canStop = true) =>
        _work.Begin(canStop ? RunningWorkKind.BackUpDatabase : RunningWorkKind.RestoreDatabase, name, canStop);

    [Fact]
    public void With_nothing_running_the_window_closes_as_it_always_did()
    {
        Assert.False(_leaving.Holds(isReplaced: false));
        Assert.Empty(_dialogs.Choices);
    }

    [Fact]
    public void A_window_that_is_replaced_for_another_language_closes_whatever_is_running()
    {
        using var backup = Working();

        Assert.True(_leaving.Holds(isReplaced: false));
        Assert.False(_leaving.Holds(isReplaced: true));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_window_that_goes_behind_the_icon_takes_nothing_with_it_and_asks_nothing(bool isWorking) => WindowThread.Run(() =>
    {
        using var backup = isWorking ? Working() : null;
        var shown = new Window();
        var current = shown;
        var (closed, goesBehind) = (0, true);
        shown.Closed += (_, _) => closed++;
        App.App.KeepWhileWorking(shown, _leaving, () => current, () => goesBehind);

        shown.Close();
        WindowThread.Pump();
        Assert.Empty(_dialogs.Choices);
        Assert.Equal((0, false, false), (closed, _leaving.IsDecided, _leaving.IsWaiting));

        // Turned off again, or no icon to come back from: as it was before, with the question when something is running.
        goesBehind = false;
        shown.Close();
        WindowThread.Pump();
        Assert.Equal((isWorking ? 0 : 1, isWorking ? 1 : 0), (closed, _dialogs.Choices.Count));
    });

    [Fact]
    public void A_window_that_goes_behind_the_icon_closes_when_it_is_replaced_and_when_devserver_really_ends() => WindowThread.Run(() =>
    {
        foreach (var isReplaced in new[] { true, false })
        {
            var shown = new Window();
            var closed = 0;
            shown.Closed += (_, _) => closed++;
            App.App.KeepWhileWorking(shown, _leaving, () => isReplaced ? null : shown, () => true);

            if (!isReplaced)
            {
                _leaving.Ask();
                Assert.True(_leaving.IsDecided);
            }

            shown.Close();
            Assert.Equal(1, closed);
        }
    });

    [Fact]
    public void Closing_the_window_asks_instead_but_a_window_that_was_replaced_just_closes() => WindowThread.Run(() =>
    {
        using var backup = Working();
        var shown = new Window();
        var current = shown;
        var closed = 0;
        shown.Closed += (_, _) => closed++;
        App.App.KeepWhileWorking(shown, _leaving, () => current);

        shown.Close();
        Assert.Empty(_dialogs.Choices);
        WindowThread.Pump();
        Assert.Single(_dialogs.Choices);
        Assert.Equal(0, closed);

        // The language was changed, and the new window is there already.
        current = new Window();
        shown.Close();
        WindowThread.Pump();
        Assert.Equal(1, closed);
        Assert.Single(_dialogs.Choices);
    });

    [Fact]
    public void The_question_names_the_work_and_has_three_answers()
    {
        using var backup = Working();

        _leaving.Ask();

        var (message, wait, stop, stay) = Assert.Single(_dialogs.Choices);
        Assert.Contains("shop", message, StringComparison.Ordinal);
        Assert.Equal((Strings.Leaving_Wait, Strings.Leaving_Stop, Strings.Leaving_Stay), (wait, stop, stay));

        // The last of them, which is what the fake answers.
        Assert.False(_leaving.IsWaiting);
        Assert.False(backup.Token.IsCancellationRequested);
        Assert.True(_leaving.Holds(isReplaced: false));
    }

    [Fact]
    public void Nobody_is_offered_to_stop_what_cannot_be_stopped()
    {
        using var restore = Working("till", canStop: false);
        using var backup = Working();

        _leaving.Ask();

        Assert.Null(Assert.Single(_dialogs.Choices).Alternative);
    }

    [Fact]
    public async Task Waiting_closes_when_the_work_is_done_and_not_before()
    {
        var backup = Working();
        _dialogs.Chosen = () => DialogAnswer.Confirmed;

        _leaving.Ask();

        Assert.True(_leaving.IsWaiting);
        Assert.Contains("shop", _leaving.Message, StringComparison.Ordinal);
        Assert.False(backup.Token.IsCancellationRequested);
        await Task.Delay(60);
        Assert.False(_left.Task.IsCompleted);

        backup.Dispose();
        await _left.Task.WaitAsync(Soon);
        Assert.False(_leaving.Holds(isReplaced: false));

        // The installer waits for as long as this says so, and must not wait for a program that hangs while it ends.
        Assert.False(_leaving.IsWaiting);
    }

    [Fact]
    public async Task Stopping_waits_until_everything_is_put_back()
    {
        var backup = Working();
        _dialogs.Chosen = () => DialogAnswer.Alternative;

        _leaving.Ask();

        Assert.True(backup.Token.IsCancellationRequested);
        Assert.True(_leaving.IsStopping);
        await Task.Delay(60);
        Assert.False(_left.Task.IsCompleted);

        backup.Dispose();
        await _left.Task.WaitAsync(Soon);
    }

    [Fact]
    public async Task Work_that_follows_at_once_is_not_cut_off()
    {
        var first = Working("first");
        var leaving = new Leaving(_work, _dialogs, NullLogger<Leaving>.Instance, _clock, TimeSpan.FromMilliseconds(500));
        var waiting = leaving.LeaveAsync(stop: false);

        first.Dispose();
        var second = Working("second");
        await Task.Delay(700);
        Assert.False(waiting.IsCompleted);
        Assert.Contains("second", leaving.Message, StringComparison.Ordinal);

        second.Dispose();
        await waiting.WaitAsync(Soon);
        Assert.True(leaving.IsDecided);
    }

    [Fact]
    public async Task What_begins_while_everything_stops_is_stopped_before_it_does_anything()
    {
        var first = Working("first");
        var leaving = _leaving.DemandAsync();

        var second = Working("second");
        Assert.True(second.Token.IsCancellationRequested);

        first.Dispose();
        second.Dispose();
        await leaving.WaitAsync(Soon);
    }

    [Fact]
    public async Task The_user_can_change_their_mind_while_it_waits()
    {
        var backup = Working();
        _dialogs.Chosen = () => DialogAnswer.Confirmed;
        _leaving.Ask();

        Assert.True(_leaving.StayCommand.CanExecute(null));
        _leaving.StayCommand.Execute(null);
        Assert.False(_leaving.IsWaiting);

        backup.Dispose();
        await Task.Delay(100);
        Assert.False(_left.Task.IsCompleted);
    }

    [Fact]
    public async Task Closing_the_window_again_asks_again_and_the_new_answer_counts()
    {
        var backup = Working();
        _dialogs.Chosen = () => DialogAnswer.Confirmed;
        _leaving.Ask();
        Assert.False(backup.Token.IsCancellationRequested);

        _dialogs.Chosen = () => DialogAnswer.Alternative;
        _leaving.Ask();
        Assert.True(backup.Token.IsCancellationRequested);

        backup.Dispose();
        await _left.Task.WaitAsync(Soon);
    }

    [Fact]
    public async Task The_installer_asks_nobody_stops_what_it_can_and_waits_for_a_restore()
    {
        var backup = Working();
        var restore = Working("till", canStop: false);

        var leaving = _leaving.DemandAsync();

        Assert.Empty(_dialogs.Choices);
        Assert.True(backup.Token.IsCancellationRequested);
        Assert.False(_leaving.CanStay);

        // However long it takes: only what was asked to stop can take too long.
        backup.Dispose();
        _clock.Now += TimeSpan.FromHours(1);
        using (Working("asked too late"))
        {
        }

        await Task.Delay(60);
        Assert.True(_leaving.IsWaiting);
        Assert.False(leaving.IsCompleted);

        restore.Dispose();
        await leaving.WaitAsync(Soon);
        Assert.True(_left.Task.IsCompleted);
    }

    [Fact]
    public async Task The_installer_has_the_last_word_over_a_question_on_the_screen()
    {
        var backup = Working();
        Task? demanded = null;
        _dialogs.Chosen = () =>
        {
            demanded = _leaving.DemandAsync();
            return DialogAnswer.Declined;
        };

        _leaving.Ask();

        Assert.True(_leaving.IsWaiting);
        backup.Dispose();
        await demanded!.WaitAsync(Soon);
        Assert.True(_leaving.IsDecided);
    }

    [Fact]
    public async Task Work_that_does_not_stop_in_time_keeps_devserver_open_and_the_user_hears_of_it()
    {
        using var stuck = Working();
        var leaving = _leaving.DemandAsync();

        _clock.Now += Leaving.StopLimit;
        using (Working("anything that wakes it"))
        {
        }

        await leaving.WaitAsync(Soon);

        Assert.False(_left.Task.IsCompleted);
        Assert.False(_leaving.IsWaiting);
        Assert.Contains("shop", Assert.Single(_dialogs.Errors).Message, StringComparison.Ordinal);

        // And it can be asked again.
        Assert.True(_leaving.Holds(isReplaced: false));
        _leaving.Ask();
        Assert.Single(_dialogs.Choices);
    }

    [Fact]
    public async Task A_sign_out_stops_everything_and_waits_only_as_long_as_it_may()
    {
        var backup = Working();
        _ = Task.Run(async () =>
        {
            while (!backup.Token.IsCancellationRequested)
            {
                await Task.Delay(5);
            }

            backup.Dispose();
        });

        Assert.True(await Task.Run(() => _leaving.EndSession(Soon)).WaitAsync(Soon + Soon));

        using var restore = Working("till", canStop: false);
        Assert.False(_leaving.EndSession(TimeSpan.FromMilliseconds(50)));

        // Nothing asks any more: Windows closes the windows next.
        Assert.False(_leaving.Holds(isReplaced: false));
        Assert.Empty(_dialogs.Choices);
    }

    [Theory]
    [InlineData("en")]
    [InlineData("ar")]
    public void Every_kind_of_work_has_a_sentence(string language)
    {
        var culture = System.Globalization.CultureInfo.GetCultureInfo(language);

        foreach (var kind in Enum.GetValues<RunningWorkKind>())
        {
            var text = Localized(culture, () => RunningWorkText.Describe(new RunningWorkItem("1", kind, "sample", true)));

            Assert.Contains("sample", text, StringComparison.Ordinal);
            Assert.True(language == "en" || text != Localized(System.Globalization.CultureInfo.GetCultureInfo("en"), () => RunningWorkText.Describe(new RunningWorkItem("1", kind, "sample", true))));
        }
    }

    private static string Localized(System.Globalization.CultureInfo culture, Func<string> text)
    {
        var before = System.Globalization.CultureInfo.CurrentUICulture;
        System.Globalization.CultureInfo.CurrentUICulture = culture;

        try
        {
            return text();
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentUICulture = before;
        }
    }

    private sealed class Clock : TimeProvider
    {
        public TimeSpan Now { get; set; }

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => Now.Ticks;
    }
}
