using DevServer.App.Resources;
using DevServer.App.ViewModels;
using DevServer.Core.Results;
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
        var screen = new SettingsViewModel(new FakeApplicationSettingsService(), _https, new FakeSiteNames());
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
        var screen = new SettingsViewModel(new FakeApplicationSettingsService(), _https, new FakeSiteNames());

        await screen.ToggleHttpsCommand.ExecuteAsync(null);

        Assert.False(screen.IsHttpsOn);
        Assert.Equal(Strings.Settings_Https_Refused, screen.HttpsMessage);
    }

    [Fact]
    public async Task Short_addresses_are_turned_on_only_when_windows_agrees()
    {
        var names = new FakeSiteNames { Answer = OperationResult.Failure(Problem.Warning(ProblemCodes.ElevationDeclined)) };
        var screen = new SettingsViewModel(new FakeApplicationSettingsService(), _https, names);

        await screen.ToggleNamesCommand.ExecuteAsync(null);
        Assert.False(screen.AreNamesOn);
        Assert.Equal(Strings.Settings_Https_Refused, screen.NamesMessage);

        names.Answer = OperationResult.Success();
        await screen.ToggleNamesCommand.ExecuteAsync(null);
        Assert.True(screen.AreNamesOn);
        Assert.Equal(Strings.Settings_Names_TurnedOn, screen.NamesMessage);

        await screen.ToggleNamesCommand.ExecuteAsync(null);
        Assert.False(screen.AreNamesOn);
        Assert.False(screen.IsBusy);
    }
}
