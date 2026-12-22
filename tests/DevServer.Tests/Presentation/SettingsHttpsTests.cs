using DevServer.App.Resources;
using DevServer.App.ViewModels;
using DevServer.Tests.Support;
using Xunit;

namespace DevServer.Tests.Presentation;

/// <summary>The switch for local HTTPS (CR-55).</summary>
public sealed class SettingsHttpsTests
{
    private readonly FakeLocalHttps _https = new();

    [Fact]
    public async Task The_switch_turns_https_on_and_off_and_shows_which()
    {
        var screen = new SettingsViewModel(new FakeApplicationSettingsService(), _https);
        Assert.Equal((Strings.Settings_Https_Off, Strings.Settings_Https_TurnOn), (screen.HttpsState, screen.HttpsAction));

        await screen.ToggleHttpsCommand.ExecuteAsync(null);
        Assert.True(_https.IsOn);
        Assert.Equal((Strings.Settings_Https_On, Strings.Settings_Https_TurnOff), (screen.HttpsState, screen.HttpsAction));
        Assert.Equal(Strings.Settings_Https_TurnedOn, screen.HttpsMessage);

        await screen.ToggleHttpsCommand.ExecuteAsync(null);
        Assert.False(_https.IsOn);
        Assert.Equal(Strings.Settings_Https_TurnedOff, screen.HttpsMessage);
    }

    [Fact]
    public async Task Saying_no_to_windows_changes_nothing_and_says_so()
    {
        _https.Accepts = false;
        var screen = new SettingsViewModel(new FakeApplicationSettingsService(), _https);

        await screen.ToggleHttpsCommand.ExecuteAsync(null);

        Assert.False(screen.IsHttpsOn);
        Assert.Equal(Strings.Settings_Https_Refused, screen.HttpsMessage);
    }
}
