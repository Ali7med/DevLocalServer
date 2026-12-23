using DevServer.App.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DevServer.Tests.Presentation;

/// <summary>
/// The tray icon's non-colour channel (`11`): the tooltip sentence, and the two safety
/// properties the task asked for directly — starting outside a running application does not
/// throw, and stopping something that was never started does not either.
/// </summary>
/// <remarks>
/// What is not exercised here is <c>Shell_NotifyIcon</c> itself: there is no
/// <c>System.Windows.Application</c> instance in the xunit host, so <see cref="TrayIconService.Start"/>
/// takes its "no main window" branch and returns before any P/Invoke call is made — which is
/// itself one of the two behaviours this file asserts. Whether the notification-area entry
/// actually renders was verified by running the built application (see the task report).
/// </remarks>
public sealed class TrayIconServiceTests
{
    private static TrayIconService Service() =>
        new(
            new StubHealthWatcher(),
            System.Windows.Threading.Dispatcher.CurrentDispatcher,
            NullLogger<TrayIconService>.Instance);

    [Theory]
    [InlineData(0x0202, "Open")]     // the left button, let go
    [InlineData(0x0205, "Menu")]     // the right one
    [InlineData(0x0200, "None")]     // the pointer passes over it
    [InlineData(0x0201, "None")]     // pressed, and not yet let go
    [InlineData(0x10202, "Open")]    // only the low half is the message
    public void A_click_on_the_icon_is_answered(int message, string expected) =>
        Assert.Equal(expected, TrayIconService.Read(message).ToString());

    [Fact]
    public void Healthy_snapshot_uses_the_plain_ok_tooltip()
    {
        var tooltip = TrayIconService.BuildTooltip(ServiceHealthSnapshot.Healthy);

        Assert.Equal("DevServer — all services healthy", tooltip);
    }

    [Fact]
    public void Terminated_snapshot_names_the_service_and_says_terminated_unexpectedly()
    {
        var snapshot = new ServiceHealthSnapshot
        {
            IsHealthy = false,
            ServiceDisplayName = "PHP FastCGI (DevServer)",
            Problem = ServiceHealthProblemKind.Terminated,
        };

        var tooltip = TrayIconService.BuildTooltip(snapshot);

        Assert.Equal("DevServer — PHP FastCGI (DevServer): terminated unexpectedly", tooltip);
    }

    [Fact]
    public void Impaired_snapshot_names_the_service_and_says_a_required_service_is_missing()
    {
        var snapshot = new ServiceHealthSnapshot
        {
            IsHealthy = false,
            ServiceDisplayName = "nginx",
            Problem = ServiceHealthProblemKind.Impaired,
        };

        var tooltip = TrayIconService.BuildTooltip(snapshot);

        Assert.Equal("DevServer — nginx: running without a required service", tooltip);
    }

    [Fact]
    public void A_tooltip_longer_than_the_native_buffer_is_trimmed_to_fit()
    {
        // NOTIFYICONDATAW.szTip is a fixed 128-WCHAR buffer; a name long enough to overflow
        // it must not reach the marshaller untrimmed.
        var snapshot = new ServiceHealthSnapshot
        {
            IsHealthy = false,
            ServiceDisplayName = new string('x', 200),
            Problem = ServiceHealthProblemKind.Terminated,
        };

        var tooltip = TrayIconService.BuildTooltip(snapshot);

        Assert.True(tooltip.Length <= 127);
    }

    [Fact]
    public void Start_outside_a_running_application_does_not_throw()
    {
        var service = Service();

        service.Start();
    }

    [Fact]
    public void Stop_without_a_prior_Start_does_not_throw()
    {
        var service = Service();

        service.Stop();
    }

    /// <summary>A health watcher that never actually starts polling — TrayIconService's own
    /// Start()/Stop() safety is what these tests are about, not the watcher behind it.</summary>
    private sealed class StubHealthWatcher : IServiceHealthWatcher
    {
        public event EventHandler<ServiceHealthSnapshot>? HealthChanged
        {
            add { }
            remove { }
        }

        public ServiceHealthSnapshot Current => ServiceHealthSnapshot.Healthy;

        public void Start()
        {
        }

        public void Dispose()
        {
        }
    }
}
