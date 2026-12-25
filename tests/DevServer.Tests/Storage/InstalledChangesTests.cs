using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Infrastructure.Packages;
using DevServer.Infrastructure.Storage;
using DevServer.Tests.Support;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DevServer.Tests.Storage;

/// <summary>Whether what is installed may have been written since, against the real store and real files.</summary>
[Collection(OperationalStoreCollection.Name)]
public sealed class InstalledChangesTests : IDisposable
{
    private readonly TemporaryDirectory _directory = new();
    private readonly TestAppPaths _paths;
    private readonly InstalledChanges _changes;
    private readonly JsonPackageConfigurationStore _settings = new(NullLogger<JsonPackageConfigurationStore>.Instance);

    public InstalledChangesTests()
    {
        _paths = new TestAppPaths(_directory);
        _paths.EnsureDirectories();
        _changes = new InstalledChanges(_paths);
    }

    public void Dispose()
    {
        _changes.Dispose();
        SqliteConnection.ClearAllPools();
        _directory.Dispose();
    }

    private InstallationRecord Record(string version) => new()
    {
        PackageId = PackageId.TryCreate("server", out var id) ? id.Value : default,
        Version = version,
        InstallRoot = Path.Combine(_directory.Path, "packages", "server", version),
        DeclarationRevision = "1",
        InstalledAt = DateTimeOffset.UnixEpoch,
        CreatedPaths = [],
    };

    private async Task<SqliteInstalledPackageStore> StoreAsync()
    {
        var operational = new SqliteOperationalStore(_paths, NullLogger<SqliteOperationalStore>.Instance);
        Assert.True((await operational.InitializeAsync()).IsSuccess);

        return new SqliteInstalledPackageStore(_paths, operational, NullLogger<SqliteInstalledPackageStore>.Instance);
    }

    [Fact]
    public async Task A_record_written_by_anybody_is_a_change_and_reading_is_none()
    {
        var store = await StoreAsync();
        var before = _changes.Stamp([]);

        Assert.NotNull(before.Store);
        await store.GetAllAsync();
        Assert.Equal(before, _changes.Stamp([]));

        // Another connection, as another program has.
        await store.AddAsync(Record("1"));
        var after = _changes.Stamp([]);
        Assert.NotEqual(before, after);
        Assert.Equal(after, _changes.Stamp([]));

        await store.RemoveAsync(Record("1").PackageId, "1");
        Assert.NotEqual(after, _changes.Stamp([]));
    }

    [Fact]
    public async Task A_settings_file_that_was_written_or_is_gone_is_a_change()
    {
        await StoreAsync();
        InstallationRecord[] records = [Record("1")];
        var missing = _changes.Stamp(records);

        await _settings.WriteAsync(Settings("9000"), records[0].InstallRoot);
        var first = _changes.Stamp(records);
        Assert.NotEqual(missing, first);
        Assert.Equal(first, _changes.Stamp(records));

        // As long as the one before it, as a port usually is. The clock of a file is not finer than some milliseconds.
        await Task.Delay(50);
        await _settings.WriteAsync(Settings("9001"), records[0].InstallRoot);
        Assert.NotEqual(first, _changes.Stamp(records));

        PackageConfiguration Settings(string port) => new()
        {
            PackageId = records[0].PackageId, Version = "1", DeclarationRevision = "1", Values = new Dictionary<string, string> { ["port"] = port },
        };
    }

    [Fact]
    public async Task Nothing_is_claimed_about_a_store_that_cannot_be_opened()
    {
        Assert.Null(_changes.Stamp([]).Store);

        await StoreAsync();
        Assert.NotNull(_changes.Stamp([]).Store);
    }
}
