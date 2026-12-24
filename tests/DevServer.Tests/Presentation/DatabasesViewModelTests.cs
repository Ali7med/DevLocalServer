using DevServer.App.Resources;
using DevServer.App.Services;
using DevServer.App.ViewModels;
using DevServer.Core.Abstractions;
using DevServer.Core.Configuration;
using DevServer.Core.Domain;
using DevServer.Core.Results;
using DevServer.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DevServer.Tests.Presentation;

/// <summary>The Databases page (CR-66).</summary>
public sealed class DatabasesViewModelTests
{
    private static readonly PackageId Acme = PackageId.TryCreate("acme", out var id) ? id.Value : default;

    private readonly FakeFixes _fixes = new();
    private readonly FakeDatabases _databases = new();
    private readonly FakeDatabaseBackups _backups = new();
    private readonly FakeSuppliedServiceControl _services = new();
    private readonly FakeApplicationSettingsService _settings = new();

    private DatabasesViewModel Page(bool confirms = true) => new(
        _databases, _backups, _services, _settings, new FakeDialogService { ConfirmResult = confirms }, new TestClock(),
        _fixes, NullLogger<DatabasesViewModel>.Instance);

    private DatabaseBackup Backup(string database, string version = "1", string file = "old") => new()
    {
        PackageId = Acme, Version = version, Database = database, TakenAt = DateTimeOffset.UnixEpoch,
        Reason = BackupReason.Scheduled, SizeInBytes = 1, File = file,
    };

    [Fact]
    public async Task Databases_are_listed_with_the_backups_of_ones_that_are_gone()
    {
        _databases.Add(Acme, "2", running: true, "shop", "blog");
        _backups.Backups.AddRange([Backup("shop", "2"), Backup("shop", "2"), Backup("deleted", "2"), Backup("older", "1")]);
        var page = Page();

        await page.LoadCommand.ExecuteAsync(null);

        var rows = Assert.Single(page.Servers).Databases;
        Assert.Equal(["blog", "deleted", "older", "shop"], rows.Select(row => row.Name));
        Assert.Equal([0, 1, 1, 2], rows.Select(row => row.Backups.Count));
        Assert.Equal([true, false, false, true], rows.Select(row => row.CanBackUp));
        Assert.Equal(Strings.Databases_NoBackup, rows[0].LastBackup);
        Assert.Equal(Strings.Databases_Gone, rows[1].Standing);
    }

    [Fact]
    public async Task A_stopped_server_shows_what_was_backed_up_and_can_be_started()
    {
        _databases.Add(Acme, "1", running: false, "shop");
        _backups.Backups.Add(Backup("shop"));
        var page = Page();
        await page.LoadCommand.ExecuteAsync(null);

        var server = Assert.Single(page.Servers);
        Assert.Equal(Strings.Databases_StartToSee, server.Note);
        Assert.Empty(Assert.Single(server.Databases).Standing);

        await page.StartServerCommand.ExecuteAsync(server);
        Assert.Equal(["acme"], _services.Started);

        await page.RestoreCommand.ExecuteAsync(page.Servers[0].Databases[0].Backups[0]);
        Assert.Equal(["acme", "acme"], _services.Started);
        Assert.Equal(["restore old into 1"], _backups.Operations);
    }

    [Fact]
    public async Task A_backup_is_made_and_said_on_its_row_which_stays_open()
    {
        _databases.Add(Acme, "1", running: true, "shop", "blog");
        var page = Page();
        await page.LoadCommand.ExecuteAsync(null);
        var shop = page.Servers[0].Databases[1];
        page.ToggleBackupsCommand.Execute(shop);

        await page.BackUpCommand.ExecuteAsync(shop);

        shop = page.Servers[0].Databases[1];
        Assert.Equal(Strings.Databases_BackupDone, shop.Notice);
        Assert.True(shop.IsOpen);
        Assert.Single(shop.Backups);
        Assert.False(page.Servers[0].Databases[0].IsOpen);

        _backups.Refusal = Problem.Error(ProblemCodes.DatabaseFileUnwritable);
        await page.BackUpCommand.ExecuteAsync(shop);
        Assert.Equal(Strings.Get("Problem_DatabaseFileUnwritable"), page.Servers[0].Databases[1].Failure);
        Assert.False(page.IsBusy);
    }

    [Fact]
    public async Task What_a_restore_could_not_keep_is_said_beside_its_success()
    {
        _databases.Add(Acme, "1", running: true, "shop");
        _backups.Backups.Add(Backup("shop"));
        _backups.RestoreProblem = Problem.Warning(ProblemCodes.DatabaseOptionsNotKept);
        var page = Page();
        await page.LoadCommand.ExecuteAsync(null);
        var backup = page.Servers[0].Databases[0].Backups[0];

        await page.RestoreCommand.ExecuteAsync(backup);

        var row = page.Servers[0].Databases[0];
        Assert.Equal(
            $"{Strings.Format(nameof(Strings.Databases_RestoreDone), backup.TakenAt)} {Strings.Get("Problem_DatabaseOptionsNotKept")}", row.Notice);
        Assert.Empty(row.Failure);
    }

    [Fact]
    public async Task Restoring_and_deleting_ask_first()
    {
        _databases.Add(Acme, "1", running: true, "shop");
        _backups.Backups.Add(Backup("shop"));
        var page = Page(confirms: false);
        await page.LoadCommand.ExecuteAsync(null);
        var backup = page.Servers[0].Databases[0].Backups[0];

        await page.RestoreCommand.ExecuteAsync(backup);
        await page.DeleteBackupCommand.ExecuteAsync(backup);

        Assert.Empty(_backups.Operations);
    }

    [Fact]
    public async Task The_schedule_is_stored_when_it_is_chosen()
    {
        var page = Page();
        Assert.True(page.IsDaily);

        await page.SetScheduleCommand.ExecuteAsync(BackupSchedule.Weekly);
        page.Kept = 14;

        Assert.True(page.IsWeekly);
        Assert.Equal((BackupSchedule.Weekly, 14), (_settings.Current.BackupSchedule, _settings.Current.BackupsKept));
    }

    [Fact]
    public async Task A_look_that_fails_does_not_end_the_schedule()
    {
        using var scheduler = new BackupScheduler(_backups, NullLogger<BackupScheduler>.Instance);
        BackupRun? told = null;
        scheduler.Ran += (_, run) => told = run;

        await scheduler.LookAsync(CancellationToken.None);
        Assert.Null(told);

        _backups.Due = new BackupRun(2, []);
        await scheduler.LookAsync(CancellationToken.None);
        Assert.Equal(2, told!.Made);
        Assert.Same(told, scheduler.Last);
    }
}
