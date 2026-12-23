using DevServer.Core.Abstractions;
using DevServer.Core.Capabilities;
using DevServer.Core.Configuration;
using DevServer.Core.Domain;
using DevServer.Core.Results;
using DevServer.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DevServer.Tests.Capabilities;

/// <summary>When backups are made, which are kept, and what a restore does when it fails (CR-66).</summary>
public sealed class DatabaseBackupsTests : IDisposable
{
    private static readonly PackageId Acme = PackageId.TryCreate("acme", out var id) ? id.Value : default;

    private readonly TemporaryDirectory _directory = new();
    private readonly FakeDatabases _databases = new();
    private readonly FakeApplicationSettingsService _settings = new();
    private readonly Files _files = new();
    private readonly Clock _clock = new();
    private readonly DatabaseBackups _backups;

    public DatabaseBackupsTests()
    {
        _backups = new DatabaseBackups(
            _databases, _files, _settings, new TestAppPaths(_directory), _clock, NullLogger<DatabaseBackups>.Instance);
        _databases.Saving = file => _files.Add(file);
    }

    public void Dispose()
    {
        _backups.Dispose();
        _directory.Dispose();
    }

    [Fact]
    public async Task What_is_due_is_backed_up_and_then_nothing_is_until_tomorrow()
    {
        _databases.Add(Acme, "1", running: true, "shop", "blog");
        _databases.Add(Acme, "2", running: false, "asleep");

        Assert.Equal(2, (await _backups.RunDueAsync())!.Made);
        Assert.Null(await _backups.RunDueAsync());

        _clock.UtcNow += TimeSpan.FromHours(23);
        Assert.Null(await _backups.RunDueAsync());

        _clock.UtcNow += TimeSpan.FromHours(1);
        Assert.Equal(2, (await _backups.RunDueAsync())!.Made);
        Assert.DoesNotContain(_databases.Operations, operation => operation.Contains("asleep", StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_schedule_can_be_weekly_or_off()
    {
        _databases.Add(Acme, "1", running: true, "shop");
        await _settings.UpdateAsync(current => current with { BackupSchedule = BackupSchedule.Off });
        Assert.Null(await _backups.RunDueAsync());

        await _settings.UpdateAsync(current => current with { BackupSchedule = BackupSchedule.Weekly });
        Assert.Equal(1, (await _backups.RunDueAsync())!.Made);

        _clock.UtcNow += TimeSpan.FromDays(6);
        Assert.Null(await _backups.RunDueAsync());

        _clock.UtcNow += TimeSpan.FromDays(1);
        Assert.Equal(1, (await _backups.RunDueAsync())!.Made);
    }

    [Fact]
    public async Task Only_scheduled_backups_are_thinned_out()
    {
        var server = _databases.Add(Acme, "1", running: true, "shop");
        await _settings.UpdateAsync(current => current with { BackupsKept = 3 });
        await _backups.BackUpAsync(server, "shop");

        for (var day = 0; day < 6; day++)
        {
            _clock.UtcNow += TimeSpan.FromDays(1);
            await _backups.RunDueAsync();
        }

        var left = await _backups.ListAsync();

        Assert.Equal(3, left.Count(backup => backup.Reason == BackupReason.Scheduled));
        Assert.Single(left, backup => backup.Reason == BackupReason.Asked);
        Assert.Equal(_clock.UtcNow, left[0].TakenAt);
    }

    [Fact]
    public async Task One_that_fails_is_reported_and_tried_again_an_hour_later()
    {
        _databases.Add(Acme, "1", running: true, "shop", "blog");
        _databases.Failing.Add("save shop");

        var run = await _backups.RunDueAsync();
        Assert.Equal(1, run!.Made);
        Assert.Equal("shop", Assert.Single(run.Failed).Component);

        Assert.Null(await _backups.RunDueAsync());

        _clock.UtcNow += TimeSpan.FromMinutes(61);
        _databases.Failing.Clear();
        Assert.Equal(1, (await _backups.RunDueAsync())!.Made);
    }

    [Fact]
    public async Task A_restore_saves_what_is_there_and_then_replaces_it()
    {
        var server = _databases.Add(Acme, "1", running: true, "shop");
        var backup = (await _backups.BackUpAsync(server, "shop")).Value!;
        _databases.Operations.Clear();

        Assert.True((await _backups.RestoreAsync(server, backup)).IsSuccess);

        Assert.Equal(
            ["save shop", "remove shop", "make shop", $"load shop {Path.GetFileName(backup.File)}"], _databases.Operations);
        Assert.Contains(await _backups.ListAsync(), entry => entry.Reason == BackupReason.BeforeRestore);
    }

    [Fact]
    public async Task A_restore_that_fails_puts_back_what_was_there()
    {
        var server = _databases.Add(Acme, "1", running: true, "shop");
        var backup = (await _backups.BackUpAsync(server, "shop")).Value!;
        _databases.Failing.Add($"load shop {Path.GetFileName(backup.File)}");

        var result = await _backups.RestoreAsync(server, backup);

        Assert.Equal(ProblemCodes.DatabaseRestoreUndone, result.Problems[0].Code);
        Assert.StartsWith("load shop", _databases.Operations[^1]);
        Assert.NotEqual($"load shop {Path.GetFileName(backup.File)}", _databases.Operations[^1]);
    }

    [Fact]
    public async Task When_that_fails_too_it_says_where_the_data_is()
    {
        var server = _databases.Add(Acme, "1", running: true, "shop");
        var backup = (await _backups.BackUpAsync(server, "shop")).Value!;
        _databases.Failing.Add("load");

        var result = await _backups.RestoreAsync(server, backup);

        Assert.Equal(ProblemCodes.DatabaseRestoreIncomplete, result.Problems[0].Code);
        Assert.Contains(await _backups.ListAsync(), entry => entry.File == result.Problems[0].Detail);
    }

    [Fact]
    public async Task Nothing_is_touched_for_a_damaged_backup_or_when_the_present_one_cannot_be_saved()
    {
        var server = _databases.Add(Acme, "1", running: true, "shop");
        var backup = (await _backups.BackUpAsync(server, "shop")).Value!;
        _databases.Operations.Clear();

        _files.Damaged = true;
        Assert.Equal(ProblemCodes.DatabaseFileUnreadable, (await _backups.RestoreAsync(server, backup)).Problems[0].Code);
        Assert.Empty(_databases.Operations);

        _files.Damaged = false;
        _databases.Failing.Add("save");
        Assert.False((await _backups.RestoreAsync(server, backup)).IsSuccess);
        Assert.Equal(["save shop"], _databases.Operations);
    }

    [Fact]
    public async Task The_folder_is_the_users_when_it_is_a_whole_path()
    {
        Assert.StartsWith(_directory.Path, _backups.Folder);

        await _settings.UpdateAsync(current => current with { BackupFolder = @"E:\copies" });
        Assert.Equal(@"E:\copies", _backups.Folder);

        await _settings.UpdateAsync(current => current with { BackupFolder = "copies" });
        Assert.StartsWith(_directory.Path, _backups.Folder);
    }

    private sealed class Clock : IClock
    {
        public DateTimeOffset UtcNow { get; set; } = new(2026, 12, 23, 8, 0, 0, TimeSpan.Zero);
    }

    /// <summary>The real names, without the files.</summary>
    private sealed class Files : IDatabaseBackupFiles
    {
        private readonly Infrastructure.Databases.DatabaseBackupFiles _names =
            new(NullLogger<Infrastructure.Databases.DatabaseBackupFiles>.Instance);
        private readonly Dictionary<string, DatabaseBackup> _there = new(StringComparer.Ordinal);
        private DatabaseBackup? _next;

        public bool Damaged { get; set; }

        public void Add(string file) => _there[file] = _next! with { File = file };

        public Task<IReadOnlyList<DatabaseBackup>> ListAsync(string folder, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<DatabaseBackup>>([.. _there.Values]);

        public string PathFor(
            string folder, PackageId package, string version, string database, DateTimeOffset takenAt, BackupReason reason)
        {
            _next = new DatabaseBackup
            {
                PackageId = package, Version = version, Database = database, TakenAt = takenAt, Reason = reason, SizeInBytes = 1, File = string.Empty,
            };

            return _names.PathFor(folder, package, version, database, takenAt, reason);
        }

        public DatabaseBackup? Describe(string folder, string file) => _there.GetValueOrDefault(file);

        public Task<bool> IsWholeAsync(string file, CancellationToken cancellationToken = default) => Task.FromResult(!Damaged);

        public OperationResult Delete(string file)
        {
            _there.Remove(file);
            return OperationResult.Success();
        }
    }
}
