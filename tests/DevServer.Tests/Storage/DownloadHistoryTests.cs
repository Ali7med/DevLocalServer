using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Results;
using DevServer.Infrastructure.Storage;
using DevServer.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DevServer.Tests.Storage;

/// <summary>The list of earlier downloads, in the store the migrations made (CR-85).</summary>
public sealed class DownloadHistoryTests : IDisposable
{
    private readonly TemporaryDirectory _directory = new();
    private readonly TestAppPaths _paths;

    public DownloadHistoryTests()
    {
        _paths = new TestAppPaths(_directory);
        _paths.EnsureDirectories();
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        _directory.Dispose();
    }

    private async Task<SqliteDownloadHistory> OpenAsync(bool initialize = true)
    {
        var store = new SqliteOperationalStore(_paths, NullLogger<SqliteOperationalStore>.Instance);

        if (initialize)
        {
            Assert.True((await store.InitializeAsync()).IsSuccess);
        }

        return new SqliteDownloadHistory(_paths, store, NullLogger<SqliteDownloadHistory>.Instance);
    }

    private static DownloadRecord Record(string name) => new()
    {
        Id = Guid.NewGuid(),
        Subject = new DownloadSubject(name),
        StartedAt = DateTimeOffset.UnixEpoch,
        Took = TimeSpan.Zero,
        BytesReceived = 0,
        Outcome = DownloadOutcome.Failed,
    };

    [Fact]
    public async Task Everything_comes_back_after_a_restart_and_the_newest_first()
    {
        Assert.True(PackageId.TryCreate("acme", out var acme));
        var full = new DownloadRecord
        {
            Id = Guid.NewGuid(),
            Subject = new DownloadSubject("acme", "1.2-تجريبي", acme),
            Address = new Uri("https://example.test/a%20b.zip?x=1"),
            StartedAt = new DateTimeOffset(2026, 12, 23, 21, 0, 0, 123, TimeSpan.FromHours(3)),
            Took = TimeSpan.FromMilliseconds(61500),
            BytesReceived = 5_000_000_000,
            TotalBytes = 6_000_000_000,
            Outcome = DownloadOutcome.Failed,
            ProblemCode = ProblemCodes.RepositoryRetrievalFailed,
        };
        var history = await OpenAsync();
        await history.AddAsync(full);
        await history.AddAsync(Record("latest.zip"));

        var records = (await (await OpenAsync()).ReadAsync()).Value!;

        Assert.Equal(["latest.zip", "acme"], records.Select(record => record.Subject.Name));
        Assert.Equal(full with { StartedAt = full.StartedAt.ToUniversalTime() }, records[1]);
        Assert.Null(records[0].Address);
    }

    [Fact]
    public async Task Only_the_newest_are_kept_and_all_can_be_cleared()
    {
        var history = await OpenAsync();

        for (var index = 0; index < SqliteDownloadHistory.Kept + 3; index++)
        {
            Assert.True((await history.AddAsync(Record($"file {index}"))).IsSuccess);
        }

        var records = (await history.ReadAsync()).Value!;
        Assert.Equal(SqliteDownloadHistory.Kept, records.Count);
        Assert.Equal("file 3", records[^1].Subject.Name);

        Assert.True((await history.ClearAsync()).IsSuccess);
        Assert.Empty((await history.ReadAsync()).Value!);

        await history.AddAsync(Record("after"));
        Assert.Single((await history.ReadAsync()).Value!);
    }

    [Fact]
    public async Task A_store_that_is_not_there_is_reported()
    {
        var history = await OpenAsync(initialize: false);

        Assert.Equal(ProblemCodes.DownloadHistoryUnavailable, Assert.Single((await history.AddAsync(Record("one"))).Problems).Code);
        Assert.False((await history.ReadAsync()).IsSuccess);
    }
}
