using System.Text.Json;
using DevServer.Core.Configuration;
using DevServer.Core.Results;
using DevServer.Infrastructure.Configuration;
using DevServer.Infrastructure.Discovery;
using DevServer.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DevServer.Tests.Configuration;

/// <summary>
/// Configuration Loading — a Phase 1 objective (09-IMPLEMENTATION_ROADMAP.md).
/// </summary>
/// <remarks>
/// 05-CONFIGURATION_SYSTEM.md requires the application to load configuration, validate it
/// before applying changes, persist it between sessions, reject invalid values, and
/// report invalid configuration without applying it. Each of those is verified here.
/// </remarks>
public sealed class ApplicationSettingsServiceTests
{
    private static ApplicationSettingsService CreateService(TemporaryDirectory directory, FakeWindowsPreferences? windows = null)
    {
        var paths = new TestAppPaths(directory);
        paths.EnsureDirectories();

        var store = new JsonFileStore(NullLogger<JsonFileStore>.Instance, new TestClock());
        return new ApplicationSettingsService(store, paths, NullLogger<ApplicationSettingsService>.Instance, windows);
    }

    [Fact]
    public async Task First_run_applies_defaults_and_seeds_the_file()
    {
        using var directory = new TemporaryDirectory();
        var paths = new TestAppPaths(directory);
        var service = CreateService(directory);

        var result = await service.LoadAsync();

        Assert.True(result.IsSuccess);
        Assert.Equal(ApplicationSettings.Defaults, service.Current);

        // The settings are described as human-editable; the file has to exist to be edited.
        Assert.True(File.Exists(paths.ApplicationSettingsFile));
    }

    [Fact]
    public async Task Whoever_has_chosen_nothing_begins_with_what_Windows_is_set_to()
    {
        using var directory = new TemporaryDirectory();
        var windows = new FakeWindowsPreferences { Language = AppLanguage.Arabic, Theme = AppTheme.Light };

        var first = CreateService(directory, windows);
        await first.LoadAsync();
        Assert.Equal((AppLanguage.Arabic, AppTheme.Windows), (first.Current.Language, first.Current.Theme));

        // Written down, so the language does not change by itself later on.
        windows.Language = AppLanguage.English;
        var second = CreateService(directory, windows);
        await second.LoadAsync();
        Assert.Equal(first.Current, second.Current);
    }

    [Theory]
    [InlineData("""{ "settingsVersion": 1, "language": "English", "theme": "Dark" }""", AppTheme.Dark)]
    [InlineData("""{ "settingsVersion": 1, "theme": "Light" }""", AppTheme.Light)]
    [InlineData("""{ "settingsVersion": 1 }""", AppTheme.Dark)]
    [InlineData("{ this is not json", AppTheme.Dark)]
    public async Task Whoever_has_settings_already_keeps_them_whatever_Windows_is_set_to(string file, AppTheme theme)
    {
        using var directory = new TemporaryDirectory();
        var paths = new TestAppPaths(directory);
        paths.EnsureDirectories();
        await File.WriteAllTextAsync(paths.ApplicationSettingsFile, file);

        var service = CreateService(directory, new FakeWindowsPreferences { Language = AppLanguage.Arabic, Theme = AppTheme.Light });
        await service.LoadAsync();

        Assert.Equal((AppLanguage.English, theme), (service.Current.Language, service.Current.Theme));
    }

    /// <summary>It reads "Windows" as a damaged file, and goes on without the language, the folders and the backups to keep.</summary>
    [Fact]
    public async Task A_version_that_knows_only_light_and_dark_can_read_the_file()
    {
        using var directory = new TemporaryDirectory();
        var windows = new FakeWindowsPreferences { Theme = AppTheme.Light };
        var service = CreateService(directory, windows);
        await service.LoadAsync();
        await service.UpdateAsync(now => now with { Theme = AppTheme.Windows, BackupsKept = 30 });

        using var file = JsonDocument.Parse(await File.ReadAllTextAsync(new TestAppPaths(directory).ApplicationSettingsFile));
        Assert.Equal("Light", file.RootElement.GetProperty("theme").GetString());

        var next = CreateService(directory, windows);
        await next.LoadAsync();
        Assert.Equal((AppTheme.Windows, 30, false), (next.Current.Theme, next.Current.BackupsKept, next.Current.ThemeFollowsWindows));

        // One that was chosen since is not overruled.
        await next.UpdateAsync(now => now with { Theme = AppTheme.Dark });
        var last = CreateService(directory, windows);
        await last.LoadAsync();
        Assert.Equal(AppTheme.Dark, last.Current.Theme);
    }

    [Theory]
    [InlineData(0x0801, AppLanguage.Arabic)] // Iraq
    [InlineData(0x0401, AppLanguage.Arabic)] // Saudi Arabia
    [InlineData(0x0409, AppLanguage.English)]
    [InlineData(0x040C, AppLanguage.English)] // French, which DevServer does not speak
    public void Every_Arabic_Windows_is_an_Arabic_one(int identifier, AppLanguage language) =>
        Assert.Equal(language, WindowsPreferences.LanguageOf((ushort)identifier));

    [Fact]
    public void Windows_is_light_until_it_says_dark()
    {
        Assert.Equal(AppTheme.Light, WindowsPreferences.ThemeOf(null));
        Assert.Equal(AppTheme.Light, WindowsPreferences.ThemeOf(1));
        Assert.Equal(AppTheme.Dark, WindowsPreferences.ThemeOf(0));
    }

    [Fact]
    public async Task Settings_survive_a_restart()
    {
        using var directory = new TemporaryDirectory();

        var first = CreateService(directory);
        await first.LoadAsync();
        await first.UpdateAsync(s => s with { Language = AppLanguage.Arabic, Theme = AppTheme.Light });

        // A second service over the same location stands in for the next session.
        var second = CreateService(directory);
        var result = await second.LoadAsync();

        Assert.True(result.IsSuccess);
        Assert.Equal(AppLanguage.Arabic, second.Current.Language);
        Assert.Equal(AppTheme.Light, second.Current.Theme);
    }

    [Fact]
    public async Task An_invalid_change_is_rejected_whole_and_changes_nothing()
    {
        using var directory = new TemporaryDirectory();
        var service = CreateService(directory);
        await service.LoadAsync();

        var before = service.Current;

        // The language is invalid; the theme in the same change is perfectly valid. A
        // configuration set is accepted whole or rejected whole — a half-applied set is
        // exactly the partial state Rule 13 exists to prevent.
        var result = await service.UpdateAsync(s => s with
        {
            Language = (AppLanguage)77,
            Theme = AppTheme.Light,
        });

        Assert.False(result.IsSuccess);
        Assert.Contains(result.Problems, p => p.Code == ProblemCodes.SettingsInvalidLanguage);
        Assert.Equal(before, service.Current);
    }

    [Fact]
    public async Task An_invalid_stored_file_is_not_applied_and_is_reported()
    {
        using var directory = new TemporaryDirectory();
        var paths = new TestAppPaths(directory);
        paths.EnsureDirectories();

        // Hand-edited to something unsupported, which is exactly why the file is editable.
        await File.WriteAllTextAsync(
            paths.ApplicationSettingsFile,
            """{ "settingsVersion": 1, "language": "Klingon", "theme": "Dark" }""");

        var service = CreateService(directory);
        var result = await service.LoadAsync();

        // Startup continues on defaults, and the user is told rather than silently ignored.
        Assert.True(result.IsSuccess);
        Assert.Equal(ApplicationSettings.Defaults, service.Current);
        Assert.NotEmpty(result.Problems);
    }

    /// <summary>DevServer changes some by itself, a moment after its start.</summary>
    [Fact]
    public async Task Settings_that_could_not_be_read_for_a_moment_are_not_replaced_by_the_usual_ones()
    {
        using var directory = new TemporaryDirectory();
        var file = new TestAppPaths(directory).ApplicationSettingsFile;
        var before = CreateService(directory);
        await before.LoadAsync();
        await before.UpdateAsync(now => now with { Language = AppLanguage.Arabic, BackupsKept = 30 });
        var service = CreateService(directory);

        await using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            await service.LoadAsync();
            Assert.Equal(ApplicationSettings.Defaults, service.Current);
            Assert.False((await service.UpdateAsync(now => now with { ShowAdvanced = false })).IsSuccess);
        }

        Assert.True((await service.UpdateAsync(now => now with { ShowAdvanced = false })).IsSuccess);

        var next = CreateService(directory);
        await next.LoadAsync();
        Assert.Equal((AppLanguage.Arabic, 30, false), (next.Current.Language, next.Current.BackupsKept, next.Current.ShowAdvanced));
    }

    [Fact]
    public async Task What_the_user_wrote_and_was_not_applied_is_kept_when_something_else_is_saved()
    {
        using var directory = new TemporaryDirectory();
        var paths = new TestAppPaths(directory);
        paths.EnsureDirectories();
        const string written = """{ "settingsVersion": 1, "language": "Arabic", "downloadLocation": "cache" }""";
        await File.WriteAllTextAsync(paths.ApplicationSettingsFile, written);

        var service = CreateService(directory);
        await service.LoadAsync();
        await service.UpdateAsync(now => now with { ShowAdvanced = false });

        var kept = Assert.Single(Directory.GetFiles(Path.GetDirectoryName(paths.ApplicationSettingsFile)!, "*.bak"));
        Assert.Equal(written, await File.ReadAllTextAsync(kept));
    }

    [Fact]
    public async Task A_corrupt_file_does_not_prevent_startup()
    {
        using var directory = new TemporaryDirectory();
        var paths = new TestAppPaths(directory);
        paths.EnsureDirectories();

        await File.WriteAllTextAsync(paths.ApplicationSettingsFile, "not json at all {{{");

        var service = CreateService(directory);
        var result = await service.LoadAsync();

        Assert.True(result.IsSuccess);
        Assert.Equal(ApplicationSettings.Defaults, service.Current);
        Assert.Contains(result.Problems, p => p.Code == ProblemCodes.ConfigurationFileCorrupt);
    }

    [Fact]
    public async Task Whoever_lost_their_settings_file_is_not_taken_for_somebody_new_at_the_next_start()
    {
        using var directory = new TemporaryDirectory();
        var paths = new TestAppPaths(directory);
        paths.EnsureDirectories();
        await File.WriteAllTextAsync(paths.ApplicationSettingsFile, "not json at all {{{");
        var windows = new FakeWindowsPreferences { Language = AppLanguage.Arabic };

        await Service().LoadAsync();
        var next = Service();
        await next.LoadAsync();

        Assert.Equal((AppLanguage.English, AppTheme.Dark), (next.Current.Language, next.Current.Theme));

        ApplicationSettingsService Service() => new(
            new JsonFileStore(NullLogger<JsonFileStore>.Instance, new TestClock()), paths, NullLogger<ApplicationSettingsService>.Instance, windows);
    }

    [Fact]
    public async Task A_successful_change_notifies_consumers()
    {
        using var directory = new TemporaryDirectory();
        var service = CreateService(directory);
        await service.LoadAsync();

        ApplicationSettings? observed = null;
        service.Changed += (_, settings) => observed = settings;

        await service.UpdateAsync(s => s with { Theme = AppTheme.Light });

        // Consumers react to the notification rather than polling — this is how the theme
        // and the language get applied.
        Assert.NotNull(observed);
        Assert.Equal(AppTheme.Light, observed!.Theme);
    }

    [Fact]
    public async Task A_rejected_change_notifies_nobody()
    {
        using var directory = new TemporaryDirectory();
        var service = CreateService(directory);
        await service.LoadAsync();

        var notified = false;
        service.Changed += (_, _) => notified = true;

        await service.UpdateAsync(s => s with { Theme = (AppTheme)55 });

        Assert.False(notified);
    }

    [Fact]
    public async Task A_change_is_always_stamped_with_the_current_schema_version()
    {
        using var directory = new TemporaryDirectory();
        var service = CreateService(directory);
        await service.LoadAsync();

        await service.UpdateAsync(s => s with { SettingsVersion = 0, Theme = AppTheme.Light });

        Assert.Equal(ApplicationSettings.CurrentSettingsVersion, service.Current.SettingsVersion);
    }
}
