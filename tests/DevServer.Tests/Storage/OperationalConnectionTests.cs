using System.Globalization;
using DevServer.Infrastructure.Storage;
using DevServer.Tests.Support;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DevServer.Tests.Storage;

/// <summary>What every type that keeps something in the operational store shares.</summary>
[Collection(OperationalStoreCollection.Name)]
public sealed class OperationalConnectionTests : IDisposable
{
    private readonly TemporaryDirectory _directory = new();
    private readonly TestAppPaths _paths;

    public OperationalConnectionTests()
    {
        _paths = new TestAppPaths(_directory);
        _paths.EnsureDirectories();
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        _directory.Dispose();
    }

    private static long Ask(SqliteConnection connection, string question)
    {
        using var command = connection.CreateCommand();
        command.CommandText = question;
        return Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    [Fact]
    public async Task Every_connection_waits_for_the_other_program_and_keeps_rows_together()
    {
        Assert.True((await new SqliteOperationalStore(_paths, NullLogger<SqliteOperationalStore>.Instance).InitializeAsync()).IsSuccess);

        using var connection = OperationalConnection.Open(_paths);

        Assert.Equal((long)OperationalConnection.BusyTimeout.TotalMilliseconds, Ask(connection, "PRAGMA busy_timeout;"));
        Assert.Equal(1, Ask(connection, "PRAGMA foreign_keys;"));
    }

    [Fact]
    public void A_store_that_is_not_there_is_not_made()
    {
        Assert.Throws<SqliteException>(() => OperationalConnection.Open(_paths));
        Assert.False(File.Exists(_paths.OperationalStoreFile));
    }

    [Fact]
    public void Times_are_written_as_they_always_were()
    {
        // Rows with these texts are on users' computers.
        var moment = new DateTimeOffset(2026, 12, 23, 21, 0, 0, 50, TimeSpan.FromHours(3));

        Assert.Equal("2026-12-23T18:00:00.0500000Z", StoredTime.Format(moment));
        Assert.Equal("2026-12-23T18:00:00.0500000+00:00", StoredTime.FormatDownload(moment));

        foreach (var read in new[] { StoredTime.Parse("2026-12-23T18:00:00.0500000Z"), StoredTime.ParseDownload("2026-12-23T18:00:00.0500000+00:00") })
        {
            Assert.Equal(moment, read);
            Assert.Equal(TimeSpan.Zero, read.Offset);
        }
    }
}
