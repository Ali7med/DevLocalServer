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
    private readonly RunningWork _work = new();
    private readonly List<(string Operation, RunningWorkItem[] Running)> _during = [];
    private readonly DatabaseBackups _backups;

    public DatabaseBackupsTests()
    {
        _backups = new DatabaseBackups(
            _databases, _files, _settings, new TestAppPaths(_directory), _clock, NullLogger<DatabaseBackups>.Instance,
            new Infrastructure.Configuration.JsonFileStore(NullLogger<Infrastructure.Configuration.JsonFileStore>.Instance, _clock), _work);
        _databases.Saving = file => _files.Add(file);
        _databases.Doing = operation => _during.Add((operation, _work.Current.ToArray()));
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

    private static DatabaseConnection Connection(bool backsUp = true) => new()
    {
        PackageId = Acme, Id = "connection-shop", IsAdded = true, Name = "Shop", Host = "db.example.com", Port = 3306, User = "me", BacksUp = backsUp,
    };

    [Theory]
    [InlineData(true, true, 1)]
    [InlineData(false, true, null)]
    [InlineData(true, false, null)]
    public async Task An_added_server_is_saved_by_itself_when_the_user_wants_it_and_it_answers(bool backsUp, bool answers, int? made)
    {
        _databases.Add(Connection(backsUp), answers, "orders");

        Assert.Equal(made, (await _backups.RunDueAsync())?.Made);
        Assert.All(await _backups.ListAsync(), backup => Assert.Equal("connection-shop", backup.Version));
    }

    [Fact]
    public async Task An_added_server_is_not_signed_in_to_at_every_look()
    {
        _databases.Add(Connection(), answers: true, "orders");
        await _backups.RunDueAsync();
        var asked = _databases.Listed;

        _clock.UtcNow += TimeSpan.FromMinutes(10);
        await _backups.RunDueAsync();
        Assert.Equal(asked, _databases.Listed);

        _clock.UtcNow += TimeSpan.FromMinutes(50);
        await _backups.RunDueAsync();
        Assert.Equal(asked + 1, _databases.Listed);
    }

    /// <summary>A database is replaced by deleting it first, and an account can be allowed that and not the other.</summary>
    [Fact]
    public async Task Nothing_is_deleted_with_an_account_that_could_not_make_it_again()
    {
        var server = _databases.Add(Connection(), answers: true, "orders");
        var backup = (await _backups.BackUpAsync(server, "orders")).Value!;
        _databases.Operations.Clear();
        _databases.Failing.Add("make devserver_check");

        var restored = await _backups.RestoreAsync(server, backup);
        var imported = await _backups.ImportAsync(server, new DatabaseImport("a.sql", "orders", DatabaseImportMode.Replace));

        Assert.All([restored, imported], result => Assert.Equal(ProblemCodes.DatabaseMayNotCreate, result.Problems[0].Code));
        Assert.DoesNotContain(_databases.Operations, operation => operation.StartsWith("remove", StringComparison.Ordinal));
        Assert.Empty(await _backups.UnfinishedAsync());

        _databases.Failing.Clear();
        Assert.True((await _backups.RestoreAsync(server, backup)).IsSuccess);
        var tried = _databases.Operations.Last(operation => operation.StartsWith("make devserver_check", StringComparison.Ordinal))["make ".Length..];
        Assert.Contains($"remove {tried}", _databases.Operations);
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
    public async Task Both_the_restored_database_and_the_one_put_back_are_made_as_their_files_say()
    {
        var server = _databases.Add(Acme, "1", running: true, "shop");
        var backup = (await _backups.BackUpAsync(server, "shop")).Value!;

        await _backups.RestoreAsync(server, backup);
        Assert.Equal([Path.GetFileName(backup.File)], _databases.MadeLike);

        _databases.KeepsOptions = false;
        var restored = await _backups.RestoreAsync(server, backup);
        Assert.True(restored.IsSuccess);
        Assert.Equal(ProblemCodes.DatabaseOptionsNotKept, Assert.Single(restored.Problems).Code);

        _databases.MadeLike.Clear();
        _databases.Failing.Add($"load shop {Path.GetFileName(backup.File)}");
        await _backups.RestoreAsync(server, backup);
        Assert.Equal(2, _databases.MadeLike.Count);
        Assert.EndsWith("replaced.sql.gz", _databases.MadeLike[1]);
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
    public async Task A_restore_can_be_stopped_until_it_begins_to_replace_the_database()
    {
        var server = _databases.Add(Acme, "1", running: true, "shop");
        var backup = (await _backups.BackUpAsync(server, "shop")).Value!;
        Assert.Equal((RunningWorkKind.BackUpDatabase, "shop", true), Of(Assert.Single(_during).Running));
        _during.Clear();

        await _backups.RestoreAsync(server, backup);

        Assert.All(_during, moment => Assert.Equal((RunningWorkKind.RestoreDatabase, "shop", moment.Operation == "save shop"), Of(moment.Running)));
        Assert.Empty(_work.Current);

        static (RunningWorkKind, string, bool) Of(RunningWorkItem[] running) =>
            Assert.Single(running) is var only ? (only.Kind, only.Name, only.CanStop) : default;
    }

    [Fact]
    public async Task Stopped_before_that_it_leaves_the_database_alone()
    {
        var server = _databases.Add(Acme, "1", running: true, "shop");
        var backup = (await _backups.BackUpAsync(server, "shop")).Value!;
        _databases.Operations.Clear();
        _databases.Doing = _ => _work.Stop(_work.Current[0].Id);

        Assert.True((await _backups.RestoreAsync(server, backup)).IsCancelled);

        Assert.Equal(["save shop"], _databases.Operations);
        Assert.Empty(await _backups.UnfinishedAsync());
    }

    [Fact]
    public async Task While_one_replaces_a_database_the_next_start_could_tell()
    {
        var server = _databases.Add(Acme, "1", running: true, "shop");
        var backup = (await _backups.BackUpAsync(server, "shop")).Value!;
        IReadOnlyList<UnfinishedRestore> cutOff = [];

        // Another one over the same files: what a start after a power cut finds at this moment.
        _databases.Doing = operation =>
        {
            if (operation.StartsWith("load", StringComparison.Ordinal))
            {
                cutOff = Another().UnfinishedAsync().GetAwaiter().GetResult();
            }
        };

        await _backups.RestoreAsync(server, backup);

        var found = Assert.Single(cutOff);
        Assert.Equal((Acme, "1", "shop"), (found.PackageId, found.Version, found.Database));
        Assert.Equal(BackupReason.BeforeRestore, _files.Describe(string.Empty, found.Saved!)!.Reason);
        Assert.Empty(await _backups.UnfinishedAsync());
    }

    [Fact]
    public async Task The_copy_from_before_is_put_back_and_then_nothing_is_unfinished()
    {
        var (server, cutOff) = await CutOffAsync();
        _databases.Operations.Clear();

        Assert.True((await _backups.PutBackAsync(server, cutOff)).IsSuccess);

        // Somebody may have worked in it since it was cut off, so what is there now is saved like any other.
        Assert.Equal(["save shop", "remove shop", "make shop", $"load shop {Path.GetFileName(cutOff.Saved)}"], _databases.Operations);
        Assert.Empty(await _backups.UnfinishedAsync());
    }

    [Fact]
    public async Task What_is_too_broken_to_be_saved_does_not_keep_the_whole_copy_away()
    {
        var (server, cutOff) = await CutOffAsync();
        _databases.Failing.Add("save");

        Assert.True((await _backups.PutBackAsync(server, cutOff)).IsSuccess);

        Assert.Equal($"load shop {Path.GetFileName(cutOff.Saved)}", _databases.Operations[^1]);
    }

    [Theory]
    [InlineData(BackupReason.BeforeRestore)]
    [InlineData(BackupReason.BeforeImport)]
    public async Task The_backup_that_is_being_read_is_not_thinned_out_by_the_copy_made_for_it(BackupReason reason)
    {
        var server = _databases.Add(Acme, "1", running: true, "shop");
        var asked = (await _backups.BackUpAsync(server, "shop")).Value!;

        for (var time = 0; time < 5; time++)
        {
            _clock.UtcNow += TimeSpan.FromDays(10);
            Assert.True((await AgainAsync(asked.File)).IsSuccess);
        }

        // The sixth copy makes the first one too many, and that is the one that is asked for now.
        var oldest = (await _backups.ListAsync()).Last(backup => backup.Reason == reason);
        _clock.UtcNow += TimeSpan.FromDays(10);
        Assert.True((await AgainAsync(oldest.File)).IsSuccess);

        Assert.Contains(await _backups.ListAsync(), backup => backup.File == oldest.File);

        Task<OperationResult> AgainAsync(string file) => reason == BackupReason.BeforeImport
            ? _backups.ImportAsync(server, new DatabaseImport(file, "shop", DatabaseImportMode.Replace))
            : _backups.RestoreAsync(server, asked with { File = file });
    }

    [Fact]
    public async Task However_many_files_are_tried_the_copy_from_before_the_first_stays_for_a_week()
    {
        var server = _databases.Add(Acme, "1", running: true, "shop");
        await ImportAsync(server, "shop", DatabaseImportMode.Replace);
        var first = Assert.Single(await _backups.ListAsync());

        for (var time = 0; time < 12; time++)
        {
            _clock.UtcNow += TimeSpan.FromMinutes(1);
            await ImportAsync(server, "shop", DatabaseImportMode.Replace);
        }

        var kept = await _backups.ListAsync();
        Assert.Equal(first.File, kept[^1].File);
        Assert.Equal(6, kept.Count);

        _clock.UtcNow += TimeSpan.FromDays(8);
        await ImportAsync(server, "shop", DatabaseImportMode.Replace);
        Assert.Equal(5, (await _backups.ListAsync()).Count);
    }

    [Fact]
    public async Task Of_two_that_differ_only_in_capital_letters_none_is_touched()
    {
        var server = _databases.Add(Acme, "1", running: true, "shop");
        var backup = (await _backups.BackUpAsync(server, "shop")).Value!;
        await ImportAsync(server, "shop", DatabaseImportMode.Replace);
        _databases.Content["acme 1"].Add("Shop");
        _databases.Operations.Clear();

        OperationResult[] answers =
        [
            await _backups.RestoreAsync(server, backup),
            await ImportAsync(server, "shop", DatabaseImportMode.Replace),
            await ImportAsync(server, "Shop", DatabaseImportMode.Add),
            await _backups.PutBackAsync(server, new UnfinishedRestore(Acme, "1", "shop", backup.File)),
        ];

        Assert.All(answers, answer => Assert.Equal(ProblemCodes.DatabaseNameTwin, answer.Problems[0].Code));
        Assert.Equal(ProblemCodes.DatabaseNameTwin, (await _backups.DeleteDatabaseAsync(server, "shop")).Problems[0].Code);
        Assert.Equal(("shop", "Shop"), ((await _backups.BackUpAsync(server, "shop")).Problems[0].Component, (await _backups.BackUpAsync(server, "shop")).Problems[0].Detail));
        _clock.UtcNow += TimeSpan.FromDays(1);
        Assert.Equal(2, (await _backups.RunDueAsync())!.Failed.Count);
        Assert.Empty(_databases.Operations);
    }

    [Fact]
    public async Task What_was_left_of_a_new_one_is_forgotten_when_it_is_deleted_and_a_whole_copy_never()
    {
        var server = _databases.Add(Acme, "1", running: true, "shop");
        _databases.Failing.UnionWith(["import", "remove"]);
        await ImportAsync(server, "new", DatabaseImportMode.New);
        Assert.Null(Assert.Single(await _backups.UnfinishedAsync()).Saved);

        _databases.Failing.Clear();
        _databases.Content["acme 1"].Add("new");
        Assert.True((await _backups.DeleteDatabaseAsync(server, "new")).IsSuccess);
        Assert.Empty(await _backups.UnfinishedAsync());

        // Of this one there is a whole copy, and what was deleted was only what was left of it.
        _databases.Failing.UnionWith(["import", "load"]);
        await ImportAsync(server, "shop", DatabaseImportMode.Replace);
        _databases.Failing.Clear();
        await _backups.DeleteDatabaseAsync(server, "shop");
        var offered = Assert.Single(await _backups.UnfinishedAsync());
        Assert.NotNull(offered.Saved);

        // Nor is it when a new one of the same name cannot be made.
        _databases.Failing.Add("make");
        await ImportAsync(server, "shop", DatabaseImportMode.New);
        Assert.Equal(offered.Saved, Assert.Single(await _backups.UnfinishedAsync()).Saved);
    }

    [Fact]
    public async Task Another_restore_over_the_ruins_keeps_the_copy_that_was_whole()
    {
        var (server, cutOff) = await CutOffAsync();
        _clock.UtcNow += TimeSpan.FromMinutes(1);
        var backup = (await _backups.ListAsync())[^1];
        _databases.Failing.Add("load");

        await _backups.RestoreAsync(server, backup);

        Assert.Equal(cutOff.Saved, Assert.Single(await _backups.UnfinishedAsync()).Saved);

        await _backups.ForgetAsync(cutOff);
        Assert.Empty(await _backups.UnfinishedAsync());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_whole_copy_stays_and_is_still_offered_after_more_restores_that_come_to_nothing(bool isThere)
    {
        // What is put back after each of these is the ruin, and a copy of the ruin is made before each.
        var (server, cutOff) = await CutOffAsync();
        var backup = (await _backups.ListAsync()).First(kept => kept.Reason == BackupReason.Asked);
        _databases.Failing.Add($"load shop {Path.GetFileName(backup.File)}");

        for (var time = 0; time < 7; time++)
        {
            _clock.UtcNow += TimeSpan.FromMinutes(1);

            if (!isThere)
            {
                _databases.Content["acme 1"].Clear();
            }

            Assert.False((await _backups.RestoreAsync(server, backup)).IsSuccess);
        }

        Assert.Equal(cutOff.Saved, Assert.Single(await _backups.UnfinishedAsync()).Saved);
        Assert.Contains(await _backups.ListAsync(), kept => kept.File == cutOff.Saved);

        // One that is finished ends it.
        _databases.Failing.Clear();
        Assert.True((await _backups.RestoreAsync(server, backup)).IsSuccess);
        Assert.Empty(await _backups.UnfinishedAsync());
    }

    /// <summary>A restore of "shop" that could be neither finished nor undone.</summary>
    private async Task<(DatabaseServer Server, UnfinishedRestore CutOff)> CutOffAsync()
    {
        var server = _databases.Add(Acme, "1", running: true, "shop");
        var backup = (await _backups.BackUpAsync(server, "shop")).Value!;
        _clock.UtcNow += TimeSpan.FromMinutes(1);
        _databases.Failing.Add("load");
        await _backups.RestoreAsync(server, backup);
        _databases.Failing.Clear();

        return (server, Assert.Single(await _backups.UnfinishedAsync()));
    }

    private Task<OperationResult> ImportAsync(
        DatabaseServer server, string database, DatabaseImportMode mode, CancellationToken cancellationToken = default) =>
        _backups.ImportAsync(server, new DatabaseImport("client.sql", database, mode), cancellationToken: cancellationToken);

    [Fact]
    public async Task A_file_goes_into_a_new_database_which_is_gone_again_when_that_fails()
    {
        var server = _databases.Add(Acme, "1", running: true, "shop");

        Assert.True((await ImportAsync(server, "client", DatabaseImportMode.New)).IsSuccess);
        Assert.Equal(["make client", "import client client.sql"], _databases.Operations);

        _databases.Operations.Clear();
        _databases.Failing.Add("import");
        var result = await ImportAsync(server, "other", DatabaseImportMode.New);

        Assert.Equal((ProblemCodes.DatabaseImportUndone, "other"), (result.Problems[0].Code, result.Problems[0].Component));
        Assert.Equal(["make other", "import other client.sql", "remove other"], _databases.Operations);
        Assert.Empty(await _backups.UnfinishedAsync());

        // Of the ones that are there none was touched.
        Assert.Equal(["shop", "client"], _databases.Content["acme 1"]);
    }

    [Fact]
    public async Task A_new_database_that_could_not_be_made_is_not_taken_away_because_it_is_somebody_elses()
    {
        var server = _databases.Add(Acme, "1", running: true, "shop");
        _databases.Failing.Add("make");

        Assert.False((await ImportAsync(server, "other", DatabaseImportMode.New)).IsSuccess);

        Assert.Equal(["make other"], _databases.Operations);
        Assert.Empty(await _backups.UnfinishedAsync());
    }

    [Theory]
    [InlineData(DatabaseImportMode.Replace, "save shop, remove shop, make shop, import shop client.sql")]
    [InlineData(DatabaseImportMode.Add, "save shop, import shop client.sql")]
    public async Task What_is_there_is_saved_first_and_put_back_when_the_import_fails(DatabaseImportMode mode, string operations)
    {
        var server = _databases.Add(Acme, "1", running: true, "shop");

        Assert.True((await ImportAsync(server, "shop", mode)).IsSuccess);
        Assert.Equal(operations, string.Join(", ", _databases.Operations));
        var saved = Assert.Single(await _backups.ListAsync());
        Assert.Equal(BackupReason.BeforeImport, saved.Reason);

        _clock.UtcNow += TimeSpan.FromMinutes(1);
        _databases.Operations.Clear();
        _databases.Failing.Add("import");
        var result = await ImportAsync(server, "shop", mode);

        Assert.Equal(ProblemCodes.DatabaseImportPutBack, result.Problems[0].Code);
        saved = (await _backups.ListAsync())[0];
        Assert.Equal($"{operations}, remove shop, make shop, load shop {Path.GetFileName(saved.File)}", string.Join(", ", _databases.Operations));
        Assert.Empty(await _backups.UnfinishedAsync());
    }

    [Fact]
    public async Task An_import_that_is_stopped_half_way_is_undone_and_can_be_stopped_until_then()
    {
        var server = _databases.Add(Acme, "1", running: true, "shop");
        _databases.Doing = operation =>
        {
            _during.Add((operation, _work.Current.ToArray()));

            if (operation.StartsWith("import", StringComparison.Ordinal))
            {
                _work.Stop(_work.Current[0].Id);
            }
        };

        Assert.True((await ImportAsync(server, "shop", DatabaseImportMode.Replace)).IsCancelled);
        Assert.StartsWith("load shop", _databases.Operations[^1]);

        // Whoever closes the window is told, to the end.
        Assert.All(_during, moment => Assert.Equal((RunningWorkKind.ImportDatabase, "shop"), (moment.Running[0].Kind, moment.Running[0].Name)));
        Assert.True(_during[0].Running[0].CanStop);

        Assert.True((await ImportAsync(server, "new", DatabaseImportMode.New)).IsCancelled);
        Assert.Equal("remove new", _databases.Operations[^1]);
        Assert.Empty(_work.Current);
        Assert.Empty(await _backups.UnfinishedAsync());
    }

    [Fact]
    public async Task What_could_not_be_put_back_is_offered_at_the_next_start()
    {
        var server = _databases.Add(Acme, "1", running: true, "shop");
        _databases.Failing.Add("import");
        _databases.Failing.Add("load");

        var result = await ImportAsync(server, "shop", DatabaseImportMode.Replace);

        Assert.Equal(ProblemCodes.DatabaseImportIncomplete, result.Problems[0].Code);
        Assert.Equal(result.Problems[0].Detail, Assert.Single(await Another().UnfinishedAsync()).Saved);
    }

    [Fact]
    public async Task Nothing_is_touched_when_the_file_is_not_for_this_database_or_the_present_one_cannot_be_saved()
    {
        var server = _databases.Add(Acme, "1", running: true, "shop");

        _databases.FileContent = new DatabaseFileContent(["one", "two"], []);
        await RefusedAsync(ProblemCodes.DatabaseFileSeveral, "shop", DatabaseImportMode.Replace);

        _databases.FileContent = new DatabaseFileContent([], ["client"]);
        await RefusedAsync(ProblemCodes.DatabaseFileTied, "shop", DatabaseImportMode.Replace);

        _databases.FileContent = new DatabaseFileContent([], []);
        _databases.FileRefusal = Problem.Error(ProblemCodes.DatabaseFileCutShort);
        await RefusedAsync(ProblemCodes.DatabaseFileCutShort, "shop", DatabaseImportMode.Add);

        _databases.FileRefusal = null;
        await RefusedAsync(ProblemCodes.DatabaseNameTaken, "SHOP", DatabaseImportMode.New);
        await RefusedAsync(ProblemCodes.DatabaseNameTaken, "system", DatabaseImportMode.New);
        await RefusedAsync(ProblemCodes.DatabaseNameUnusable, "a`b", DatabaseImportMode.New);
        await RefusedAsync(ProblemCodes.DatabaseGone, "blog", DatabaseImportMode.Add);

        // One that cannot be read again is no copy.
        _files.Damaged = true;
        await RefusedAsync(ProblemCodes.DatabaseFileUnreadable, "shop", DatabaseImportMode.Replace);

        _files.Damaged = false;
        _databases.Failing.Add("save");
        await RefusedAsync(ProblemCodes.DatabaseCommandFailed, "shop", DatabaseImportMode.Replace);

        async Task RefusedAsync(string code, string database, DatabaseImportMode mode)
        {
            _databases.Operations.Clear();
            Assert.Equal(code, (await ImportAsync(server, database, mode)).Problems[0].Code);
            Assert.DoesNotContain(_databases.Operations, operation => operation != "save shop");
        }
    }

    [Fact]
    public async Task A_file_that_was_made_from_another_database_says_so_with_its_success()
    {
        var server = _databases.Add(Acme, "1", running: true, "shop");
        _databases.FileContent = new DatabaseFileContent(["client"], ["client"]);

        Assert.Empty((await ImportAsync(server, "client", DatabaseImportMode.New)).Problems);

        _databases.FileContent = new DatabaseFileContent(["client"], []);
        var result = await ImportAsync(server, "shop", DatabaseImportMode.Replace);

        Assert.True(result.IsSuccess);
        Assert.Equal((ProblemCodes.DatabaseFileFromAnother, "client"), (result.Problems[0].Code, result.Problems[0].Component));

        // As it says that whose tables they were is not kept.
        _databases.FileContent = new DatabaseFileContent([], [], HasAccounts: true);
        result = await ImportAsync(server, "shop", DatabaseImportMode.Add);
        Assert.True(result.IsSuccess);
        Assert.Equal((ProblemCodes.DatabaseFileAccounts, "shop"), (Assert.Single(result.Problems).Code, result.Problems[0].Component));
    }

    [Fact]
    public async Task A_database_is_deleted_only_after_it_was_saved_and_that_copy_stays()
    {
        var server = _databases.Add(Acme, "1", running: true, "shop", "blog");

        var deleted = await _backups.DeleteDatabaseAsync(server, "shop");

        Assert.Equal(["save shop", "remove shop"], _databases.Operations);
        Assert.Equal(BackupReason.BeforeDelete, deleted.Value!.Reason);
        Assert.Equal((RunningWorkKind.DeleteDatabase, false), (_during[1].Running[0].Kind, _during[1].Running[0].CanStop));

        // However often it is made and deleted again.
        for (var time = 0; time < 8; time++)
        {
            _clock.UtcNow += TimeSpan.FromMinutes(1);
            _databases.Content["acme 1"].Add("shop");
            await _backups.DeleteDatabaseAsync(server, "shop");
        }

        Assert.Equal(9, (await _backups.ListAsync()).Count(backup => backup.Reason == BackupReason.BeforeDelete));
        Assert.Equal(ProblemCodes.DatabaseGone, (await _backups.DeleteDatabaseAsync(server, "shop")).Problems[0].Code);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_database_that_cannot_be_saved_is_not_deleted(bool isDamaged)
    {
        var server = _databases.Add(Acme, "1", running: true, "shop");
        _files.Damaged = isDamaged;

        if (!isDamaged)
        {
            _databases.Failing.Add("save");
        }

        var result = await _backups.DeleteDatabaseAsync(server, "shop");

        Assert.Equal(ProblemCodes.DatabaseNotDeleted, result.Problems[0].Code);
        Assert.Equal(["save shop"], _databases.Operations);
    }

    [Fact]
    public async Task What_was_saved_before_an_import_or_a_deletion_does_not_count_as_the_backup_of_the_day()
    {
        var server = _databases.Add(Acme, "1", running: true, "shop");
        await ImportAsync(server, "shop", DatabaseImportMode.Replace);

        Assert.Equal(1, (await _backups.RunDueAsync())!.Made);
    }

    private DatabaseBackups Another() => new(
        _databases, _files, _settings, new TestAppPaths(_directory), _clock, NullLogger<DatabaseBackups>.Instance,
        new Infrastructure.Configuration.JsonFileStore(NullLogger<Infrastructure.Configuration.JsonFileStore>.Instance, _clock));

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
            string folder, PackageId package, string version, string database, DateTimeOffset takenAt, BackupReason reason, string extension = "sql")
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
