using DevServer.App.Resources;
using DevServer.App.ViewModels;
using DevServer.Tests.Support;
using Xunit;

namespace DevServer.Tests.Presentation;

/// <summary>The switch that has Windows open DevServer (CR-105).</summary>
public sealed class SettingsStartupTests
{
    private static SettingsViewModel Screen(FakeStartWithWindows startup) => new(
        new FakeApplicationSettingsService(), new FakeLocalHttps(), new FakeSiteNames(), new FakeDialogService(), TestAppPaths.At(@"C:\Dev Server"), startup: startup);

    [Fact]
    public void The_switch_is_off_at_first_and_does_what_it_says()
    {
        var startup = new FakeStartWithWindows();
        var screen = Screen(startup);
        Assert.False(screen.StartsWithWindows);

        screen.StartsWithWindows = true;
        Assert.True(startup.IsOn);
        Assert.True(Screen(startup).StartsWithWindows);

        screen.StartsWithWindows = false;
        Assert.False(startup.IsOn);
    }

    [Fact]
    public void A_change_that_Windows_does_not_take_goes_back_and_says_so()
    {
        var screen = Screen(new FakeStartWithWindows { Refuses = true });

        screen.StartsWithWindows = true;

        Assert.False(screen.StartsWithWindows);
        Assert.Equal(Strings.Get("Problem_ApplicationStartWithWindowsUnwritable"), screen.StartupMessage);
    }
}
