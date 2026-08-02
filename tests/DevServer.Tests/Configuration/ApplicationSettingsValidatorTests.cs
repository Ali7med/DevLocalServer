using DevServer.Core.Configuration;
using DevServer.Core.Results;
using Xunit;

namespace DevServer.Tests.Configuration;

/// <summary>
/// 05-CONFIGURATION_SYSTEM.md requires invalid configuration values to be rejected.
/// These verify what "invalid" means before anything can act on it.
/// </summary>
public sealed class ApplicationSettingsValidatorTests
{
    [Fact]
    public void Defaults_are_valid()
    {
        var problems = ApplicationSettingsValidator.Validate(ApplicationSettings.Defaults);

        Assert.Empty(problems);
        Assert.True(ApplicationSettingsValidator.IsValid(ApplicationSettings.Defaults));
    }

    [Fact]
    public void Unknown_language_is_rejected()
    {
        var settings = ApplicationSettings.Defaults with { Language = (AppLanguage)99 };

        var problems = ApplicationSettingsValidator.Validate(settings);

        Assert.Contains(problems, p => p.Code == ProblemCodes.SettingsInvalidLanguage);
        Assert.False(ApplicationSettingsValidator.IsValid(settings));
    }

    [Fact]
    public void Unknown_theme_is_rejected()
    {
        var settings = ApplicationSettings.Defaults with { Theme = (AppTheme)42 };

        var problems = ApplicationSettingsValidator.Validate(settings);

        Assert.Contains(problems, p => p.Code == ProblemCodes.SettingsInvalidTheme);
        Assert.False(ApplicationSettingsValidator.IsValid(settings));
    }

    [Fact]
    public void Absent_download_location_is_valid()
    {
        // Null means "use the application default" — storing a resolved path instead
        // would silently pin a location the user never chose.
        var settings = ApplicationSettings.Defaults with { DownloadLocation = null };

        Assert.True(ApplicationSettingsValidator.IsValid(settings));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("relative\\path")]
    [InlineData("packages")]
    public void Download_location_must_be_absolute(string location)
    {
        var settings = ApplicationSettings.Defaults with { DownloadLocation = location };

        var problems = ApplicationSettingsValidator.Validate(settings);

        Assert.Contains(problems, p => p.Code == ProblemCodes.SettingsInvalidDownloadLocation);
    }

    [Fact]
    public void Absolute_download_location_is_accepted()
    {
        var settings = ApplicationSettings.Defaults with { DownloadLocation = @"C:\DevServer\cache" };

        Assert.True(ApplicationSettingsValidator.IsValid(settings));
    }

    [Fact]
    public void Settings_from_a_newer_version_are_reported_but_not_fatal()
    {
        // A downgraded user must not be blocked; the condition is reported so the file is
        // never silently overwritten by an older build.
        var settings = ApplicationSettings.Defaults with
        {
            SettingsVersion = ApplicationSettings.CurrentSettingsVersion + 1,
        };

        var problems = ApplicationSettingsValidator.Validate(settings);

        Assert.Contains(problems, p => p.Code == ProblemCodes.SettingsUnsupportedVersion);
        Assert.All(problems, p => Assert.True(p.Severity < ProblemSeverity.Error));
    }
}
