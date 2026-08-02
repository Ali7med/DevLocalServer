using DevServer.Core.Configuration;
using DevServer.Core.Results;
using DevServer.Infrastructure.Configuration;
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
    private static ApplicationSettingsService CreateService(TemporaryDirectory directory)
    {
        var paths = new TestAppPaths(directory);
        paths.EnsureDirectories();

        var store = new JsonFileStore(NullLogger<JsonFileStore>.Instance, new TestClock());
        return new ApplicationSettingsService(store, paths, NullLogger<ApplicationSettingsService>.Instance);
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
