using DevServer.Core.Configuration;
using DevServer.Core.Results;
using DevServer.Infrastructure.Configuration;
using DevServer.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DevServer.Tests.Configuration;

/// <summary>
/// The JSON half of the Hybrid Storage Architecture (10-TECHNOLOGY_STACK.md).
/// These verify the guarantees 14-SOLUTION_ARCHITECTURE.md §10.6 states: atomic
/// replacement, and a corrupt file preserved rather than destroyed.
/// </summary>
public sealed class JsonFileStoreTests
{
    private static JsonFileStore CreateStore() =>
        new(NullLogger<JsonFileStore>.Instance, new TestClock());

    [Fact]
    public async Task Absent_file_is_not_an_error()
    {
        using var directory = new TemporaryDirectory();
        var store = CreateStore();

        var result = await store.ReadAsync<ApplicationSettings>(directory.File("missing.json"));

        Assert.True(result.IsSuccess);
        Assert.Null(result.Value);
    }

    [Fact]
    public async Task Written_settings_are_read_back_unchanged()
    {
        using var directory = new TemporaryDirectory();
        var store = CreateStore();
        var path = directory.File("settings.json");

        var written = ApplicationSettings.Defaults with
        {
            Language = AppLanguage.Arabic,
            Theme = AppTheme.Light,
            DownloadLocation = @"C:\DevServer\cache",
        };

        var write = await store.WriteAsync(path, written);
        var read = await store.ReadAsync<ApplicationSettings>(path);

        Assert.True(write.IsSuccess);
        Assert.True(read.IsSuccess);
        Assert.Equal(written, read.Value);
    }

    /// <summary>Whoever could not read the settings goes on with the usual ones, and gives sites other names.</summary>
    [Fact]
    public async Task A_file_that_another_program_is_just_replacing_can_be_read()
    {
        using var directory = new TemporaryDirectory();
        var store = CreateStore();
        var path = directory.File("settings.json");
        await store.WriteAsync(path, ApplicationSettings.Defaults with { ShortSiteNames = true });

        // Windows opens a file it replaces in order to delete it, as this does.
        await using var replacing = new FileStream(
            path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, bufferSize: 1, FileOptions.DeleteOnClose);
        var read = await store.ReadAsync<ApplicationSettings>(path);

        Assert.True(read.IsSuccess);
        Assert.True(read.Value!.ShortSiteNames);
    }

    [Fact]
    public async Task Enums_are_written_by_name_so_the_file_stays_hand_editable()
    {
        // 10-TECHNOLOGY_STACK.md puts settings in JSON because they are human-editable.
        // Numeric enum values would make the file unreadable, and would silently change
        // meaning if the enum were ever reordered.
        using var directory = new TemporaryDirectory();
        var store = CreateStore();
        var path = directory.File("settings.json");

        await store.WriteAsync(path, ApplicationSettings.Defaults with { Language = AppLanguage.Arabic });

        var text = await System.IO.File.ReadAllTextAsync(path);
        Assert.Contains("Arabic", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Corrupt_file_is_preserved_and_reported()
    {
        using var directory = new TemporaryDirectory();
        var store = CreateStore();
        var path = directory.File("settings.json");

        await System.IO.File.WriteAllTextAsync(path, "{ this is not json");

        var result = await store.ReadAsync<ApplicationSettings>(path);

        Assert.False(result.IsSuccess);
        Assert.Contains(result.Problems, p => p.Code == ProblemCodes.ConfigurationFileCorrupt);

        // The damaged file is the only evidence of what went wrong, and the user may have
        // written it by hand. It is moved aside, never deleted.
        Assert.False(System.IO.File.Exists(path));
        Assert.NotEmpty(Directory.GetFiles(directory.Path, "*.bak"));
    }

    [Fact]
    public async Task Write_leaves_no_temporary_file_behind()
    {
        using var directory = new TemporaryDirectory();
        var store = CreateStore();
        var path = directory.File("settings.json");

        await store.WriteAsync(path, ApplicationSettings.Defaults);

        Assert.True(System.IO.File.Exists(path));
        Assert.Empty(Directory.GetFiles(directory.Path, "*.tmp"));
    }

    [Fact]
    public async Task Overwriting_replaces_the_previous_content_completely()
    {
        using var directory = new TemporaryDirectory();
        var store = CreateStore();
        var path = directory.File("settings.json");

        await store.WriteAsync(path, ApplicationSettings.Defaults with { DownloadLocation = @"C:\a\very\long\original\path" });
        await store.WriteAsync(path, ApplicationSettings.Defaults with { DownloadLocation = null });

        var read = await store.ReadAsync<ApplicationSettings>(path);

        Assert.True(read.IsSuccess);
        Assert.Null(read.Value!.DownloadLocation);
    }

    [Fact]
    public async Task Missing_directory_is_created_on_write()
    {
        using var directory = new TemporaryDirectory();
        var store = CreateStore();
        var path = Path.Combine(directory.Path, "nested", "deeper", "settings.json");

        var result = await store.WriteAsync(path, ApplicationSettings.Defaults);

        Assert.True(result.IsSuccess);
        Assert.True(System.IO.File.Exists(path));
    }
}
