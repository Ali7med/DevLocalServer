using DevServer.App.Presentation;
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

    private readonly FakeDialogService _dialogs = new();
    private readonly FakeWebTools _tools = new();
    private readonly FakeInstalledServices _installed = new();
    private readonly FakeProjectDatabases _projects = new();
    private readonly DatabaseJobs _jobs = new();
    private readonly FakeDatabaseConnections _connections = new();
    private readonly FakePackageInstaller _installer = new();

    private DatabasesViewModel Page(bool confirms = true)
    {
        _dialogs.ConfirmResult = confirms;

        return new(
            _databases, _backups, _services, _settings, _dialogs, new TestClock(), _fixes, _tools, _installed, _projects, _jobs,
            _connections, _installer, NullLogger<DatabasesViewModel>.Instance);
    }

    /// <summary>A server that is running and can import, on a page that has read it.</summary>
    private async Task<DatabasesViewModel> PageWithAsync(params string[] databases)
    {
        var server = _databases.Add(Acme, "1", running: true, databases);
        _databases.Servers[0] = server with
        {
            Declared = server.Declared with { Import = new DeclaredDatabaseImport { Program = new DatabaseCommand("client.exe", ["{database}"]) } },
        };
        var page = Page();
        await page.LoadCommand.ExecuteAsync(null);

        return page;
    }

    private static DatabaseAction ActionOf(DatabasesViewModel page, string database, string text) =>
        page.Servers[0].Databases.Single(item => item.Name == database).Actions.Single(action => action.Text == text);

    private static Task PressAsync(DatabaseAction action) => ((CommunityToolkit.Mvvm.Input.IAsyncRelayCommand)action.Command).ExecuteAsync(action.Parameter);

    [Fact]
    public async Task A_name_is_checked_while_it_is_typed_and_makes_a_database()
    {
        var page = await PageWithAsync("shop");
        page.NewDatabaseCommand.Execute(page.Servers[0]);
        var form = page.Servers[0].Form!;

        Assert.False(form.IsImport);
        Assert.Equal((string.Empty, false), (form.NameProblem, form.IsComplete));
        form.Name = "my shop";
        Assert.Equal((Strings.Format(nameof(Strings.Databases_Name_Help), 63), false), (form.NameProblem, form.IsComplete));
        form.Name = "SHOP";
        Assert.Equal((Strings.Databases_Name_Taken, false), (form.NameProblem, form.IsComplete));
        await page.SubmitCommand.ExecuteAsync(form);
        Assert.Empty(_databases.Operations);

        // What is being typed stays when the list is read again.
        form.Name = "blog";
        await page.LoadCommand.ExecuteAsync(null);
        Assert.Same(form, page.Servers[0].Form);

        await page.SubmitCommand.ExecuteAsync(form);
        Assert.Equal(["make blog"], _databases.Operations);
        Assert.Null(page.Servers[0].Form);
        Assert.Equal(Strings.Databases_Created, page.Servers[0].Databases.Single(item => item.Name == "blog").Notice);
    }

    [Fact]
    public async Task A_file_suggests_the_name_of_its_new_database()
    {
        var page = await PageWithAsync("client_shop");
        _dialogs.PickedFile = @"D:\from\Client-Shop.sql.gz";

        page.ImportFileCommand.Execute(page.Servers[0]);
        var form = page.Servers[0].Form!;
        Assert.Equal(("client_shop_2", true, true), (form.Name, form.IsComplete, form.IsNew));

        await page.SubmitCommand.ExecuteAsync(form);

        Assert.Equal([@"import D:\from\Client-Shop.sql.gz into client_shop_2, New"], _backups.Operations);
        Assert.Empty(_dialogs.Choices);
    }

    [Theory]
    [InlineData(DialogAnswer.Confirmed, "Replace")]
    [InlineData(DialogAnswer.Alternative, "Add")]
    [InlineData(DialogAnswer.Declined, null)]
    [InlineData(DialogAnswer.None, null)]
    public async Task Into_a_database_that_is_not_empty_it_asks_first(DialogAnswer answer, string? mode)
    {
        var page = await PageWithAsync("shop");
        _dialogs.PickedFile = "a.sql";
        _dialogs.Chosen = () => answer;

        await PressAsync(ActionOf(page, "shop", Strings.Databases_ImportInto));

        Assert.Single(_dialogs.Choices);
        Assert.Equal(mode is null ? [] : [$"import a.sql into shop, {mode}"], _backups.Operations);
        Assert.True(page.IsIdle);
    }

    [Fact]
    public async Task Which_statement_is_refused_is_shown_with_what_else_can_be_done()
    {
        var page = await PageWithAsync("shop");
        _databases.Empty.Add("shop");
        _dialogs.PickedFile = "a.sql";
        _backups.Refusal = Problem.Error(ProblemCodes.DatabaseFileBeyond, detail: "SHUTDOWN");

        await PressAsync(ActionOf(page, "shop", Strings.Databases_ImportInto));

        Assert.Equal(Strings.Format("Problem_DatabaseFileBeyond", "\u200ESHUTDOWN\u200E"), page.Servers[0].Databases[0].Failure);
    }

    [Fact]
    public async Task That_accounts_were_left_out_is_said_on_the_page()
    {
        var page = await PageWithAsync("shop");
        _databases.Empty.Add("shop");
        _dialogs.PickedFile = "a.sql";
        _backups.ImportProblem = Problem.Warning(ProblemCodes.DatabaseFileAccounts, "shop");

        await PressAsync(ActionOf(page, "shop", Strings.Databases_ImportInto));

        Assert.Equal(
            $"{Strings.Databases_ImportDone} {Strings.Format("Problem_DatabaseFileAccounts", "shop")}", page.Servers[0].Databases[0].Notice);
    }

    [Fact]
    public async Task Into_an_empty_one_it_asks_nothing()
    {
        var page = await PageWithAsync("shop");
        _databases.Empty.Add("shop");
        _dialogs.PickedFile = "a.sql";
        page.ImportFileCommand.Execute(page.Servers[0]);
        var form = page.Servers[0].Form!;
        form.Target = form.Targets[1];
        Assert.True(form is { IsNew: false, IsComplete: true });

        await page.SubmitCommand.ExecuteAsync(form);

        Assert.Empty(_dialogs.Choices);
        Assert.Equal(["import a.sql into shop, Add"], _backups.Operations);
        Assert.Equal(Strings.Databases_ImportDone, page.Servers[0].Databases[0].Notice);
    }

    [Fact]
    public async Task What_the_server_said_is_shown_and_the_form_stays()
    {
        var page = await PageWithAsync();
        _dialogs.PickedFile = "a.sql";
        _backups.Refusal = Problem.Error(ProblemCodes.DatabaseCommandFailed, "client", "--------\nINSERT INTO x\n--------\nERROR 1146 at line 4: no such table\n");
        page.ImportFileCommand.Execute(page.Servers[0]);
        var form = page.Servers[0].Form;

        await page.SubmitCommand.ExecuteAsync(form);

        Assert.Same(form, page.Servers[0].Form);
        Assert.Equal(
            $"{Strings.Databases_ImportFailed} {Strings.Format(nameof(Strings.Databases_ServerSaid), "\u200EERROR 1146 at line 4: no such table\u200E")}", page.Servers[0].Failure);

        var undone = OperationResult.Failure(Problem.Error(ProblemCodes.DatabaseImportUndone, "a"), _backups.Refusal);
        Assert.EndsWith(
            Strings.Format(nameof(Strings.Databases_ServerSaid), "\u200EERROR 1146 at line 4: no such table\u200E"),
            DatabaseText.Describe(undone, string.Empty), StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_import_goes_on_when_its_page_is_left_and_the_next_page_shows_it_and_how_it_ended()
    {
        var page = await PageWithAsync("shop");
        await page.ShownAsync();
        _databases.Empty.Add("shop");
        _dialogs.PickedFile = "a.sql";
        _backups.Importing = new TaskCompletionSource();
        var importing = PressAsync(ActionOf(page, "shop", Strings.Databases_ImportInto));
        Assert.False(page.IsIdle);
        page.Left();

        var next = Page();
        await next.ShownAsync();
        Assert.Equal(("shop", true), (next.Job!.Database, next.Job.CanStop));
        Assert.False(next.BackUpCommand.CanExecute(next.Servers[0].Databases[0]));

        _backups.Importing.SetResult();
        await importing;
        Assert.Null(next.Job);
        Assert.True(next.IsIdle);
        Assert.Equal(Strings.Databases_ImportDone, next.Servers[0].Databases[0].Notice);
        Assert.Empty(page.Servers[0].Databases[0].Notice);

        // Told once.
        var third = Page();
        await third.ShownAsync();
        Assert.Empty(third.Servers[0].Databases[0].Notice);
    }

    [Fact]
    public async Task An_import_can_be_stopped_from_the_page_and_says_nothing_then()
    {
        var page = await PageWithAsync("shop");
        _databases.Empty.Add("shop");
        _dialogs.PickedFile = "a.sql";
        _backups.Importing = new TaskCompletionSource();
        var importing = PressAsync(ActionOf(page, "shop", Strings.Databases_ImportInto));

        var job = page.Job!;
        page.StopJobCommand.Execute(null);
        Assert.Equal((Strings.Databases_Stopping, false), (job.Text, job.CanStop));
        await importing;

        Assert.Empty(page.Servers[0].Databases[0].Notice + page.Servers[0].Databases[0].Failure + page.Servers[0].Failure);
        Assert.True(page.IsIdle);
    }

    [Fact]
    public void How_far_an_import_is_comes_from_the_bytes_that_were_read()
    {
        using var job = new DatabaseJob("Acme 1", "shop", "begun", canStop: true);

        job.Show(new DatabaseImportProgress(DatabaseImportStage.Importing, 1024, 4096));
        Assert.Equal((25.0, false), (job.Percent, job.IsIndeterminate));
        Assert.Contains("shop", job.Text, StringComparison.Ordinal);

        job.Show(new DatabaseImportProgress(DatabaseImportStage.Saving));
        Assert.True(job.IsIndeterminate);

        job.Show(new DatabaseImportProgress(DatabaseImportStage.Undoing));
        Assert.False(job.CanStop);
    }

    [Fact]
    public async Task It_is_exported_to_the_file_the_user_chose()
    {
        var page = await PageWithAsync("shop");

        await PressAsync(ActionOf(page, "shop", Strings.Databases_Export));
        Assert.Empty(_backups.Operations);
        Assert.Equal("shop.sql.gz", _dialogs.Suggested);

        _dialogs.PickedFile = @"E:\shop.sql";
        await PressAsync(ActionOf(page, "shop", Strings.Databases_Export));
        Assert.Equal([@"export shop to E:\shop.sql"], _backups.Operations);
        Assert.Contains(@"E:\shop.sql", page.Servers[0].Databases[0].Notice, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Deleting_one_names_it_and_the_projects_that_use_it(bool confirms)
    {
        var page = await PageWithAsync("shop");
        _dialogs.ConfirmResult = confirms;
        _projects.Users.Add(ProjectsViewModelTests.SampleProject("Ali's shop"));

        await PressAsync(ActionOf(page, "shop", Strings.Databases_Drop));

        var question = Assert.Single(_dialogs.Questions);
        Assert.Contains(Strings.Format(nameof(Strings.Databases_Drop_Title), "shop"), question, StringComparison.Ordinal);
        Assert.Contains("Ali's shop", question, StringComparison.Ordinal);
        Assert.Equal(confirms ? ["delete the database shop"] : [], _backups.Operations);
    }

    [Fact]
    public async Task It_opens_in_a_page_that_manages_it()
    {
        Assert.True(PackageId.TryCreate("page", out var tool));
        _tools.Installed[Acme] = [new WebTool(tool.Value, "Page")];
        var page = await PageWithAsync("shop");
        var open = ActionOf(page, "shop", Strings.Format(nameof(Strings.Services_OpenTool), "Page"));

        await PressAsync(open);
        Assert.Equal(Strings.Databases_OpenFailed, page.Servers[0].Databases[0].Failure);

        var record = new InstallationRecord { PackageId = Acme, Version = "1", InstallRoot = @"D:\acme", DeclarationRevision = "1", InstalledAt = default, CreatedPaths = [] };
        _installed.Services.Add(new InstalledService
        {
            Subject = new Core.Modules.ServiceManager.ServiceSubject { Installation = record, ConfigurationValues = new Dictionary<string, string>() },
            Settings = OperationResult<PackageConfiguration>.Failure(),
        });
        await PressAsync(open);

        Assert.Equal(["shop"], _tools.OpenedOn);
        Assert.Single(_dialogs.OpenedPages);
        Assert.Empty(page.Servers[0].Databases[0].Failure);
    }

    [Fact]
    public async Task One_that_only_has_backups_left_and_a_server_that_cannot_import_offer_nothing_of_it()
    {
        _databases.Add(Acme, "1", running: true, "shop");
        _backups.Backups.Add(Backup("gone"));
        var page = Page();
        await page.LoadCommand.ExecuteAsync(null);

        Assert.True(page.Servers[0] is { CanCreate: true, CanImport: false });
        Assert.Empty(page.Servers[0].Databases[0].Actions);
        Assert.Equal([Strings.Databases_Export, Strings.Databases_Drop], page.Servers[0].Databases[1].Actions.Select(action => action.Text));
    }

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

    // ----- connections (CR-109) ------------------------------------------------------------

    private static DatabaseConnection Shop => new()
    {
        PackageId = Acme, Id = "connection-shop", IsAdded = true, Name = "Shop", Host = "db.example.com", Port = 3306, User = "me", Password = "secret",
    };

    [Fact]
    public async Task A_server_is_added_once_it_was_signed_in_to()
    {
        _databases.Kinds.AddRange([new DatabaseKind(Acme, "Acme", 3306, "root"), new DatabaseKind(PackageId.TryCreate("other", out var other) ? other.Value : default, "Other", 5432, "admin")]);
        var page = Page();
        await page.AddConnectionCommand.ExecuteAsync(null);
        var form = page.NewConnection!;

        Assert.Equal(("Acme", "3306", "root", false), (form.Kind!.ToString(), form.Port, form.User, form.IsComplete));
        form.User = "me";
        form.Kind = form.Kinds[1];
        Assert.Equal(("5432", "me"), (form.Port, form.User));
        form.Kind = form.Kinds[0];
        (form.Name, form.Host, form.Password) = (" My Shop ", "db.example.com", "secret");
        Assert.True(form.IsComplete);

        _databases.Failing.Add("try");
        await page.SaveConnectionCommand.ExecuteAsync(form);
        Assert.Empty(_connections.Kept);
        Assert.Contains("Access denied", form.Failure, StringComparison.Ordinal);
        Assert.True(form.HasFailed);

        form.Password = "better";
        Assert.False(form.HasFailed);
        _databases.Failing.Clear();
        await page.SaveConnectionCommand.ExecuteAsync(form);

        var kept = Assert.Single(_connections.Kept);
        Assert.Equal(("connection-my-shop", "My Shop", "better", true, true), (kept.Id, kept.Name, kept.Password, kept.IsAdded, kept.BacksUp));
        Assert.Null(page.NewConnection);
        Assert.Equal(["secret", "better"], _databases.Tried.Select(tried => tried.Password));
    }

    [Fact]
    public async Task One_that_is_switched_off_now_can_be_saved_all_the_same()
    {
        _databases.Kinds.Add(new DatabaseKind(Acme, "Acme", 3306, "root"));
        var page = Page();
        await page.AddConnectionCommand.ExecuteAsync(null);
        (page.NewConnection!.Name, page.NewConnection.Host) = ("متجر", "192.168.1.20");

        await page.SaveConnectionAnywayCommand.ExecuteAsync(page.NewConnection);

        Assert.Equal("connection-server", Assert.Single(_connections.Kept).Id);
        Assert.Empty(_databases.Tried);
    }

    private static PackageId Id(string value) => PackageId.TryCreate(value, out var id) ? id.Value : default;

    private static DatabaseKind Outside(bool isInstalled = true) => new(Id("outside"), "Outside", 1433, string.Empty)
    {
        IsOutside = true, IsInstalled = isInstalled, Programs = "Its programs",
    };

    /// <summary>Nobody can choose what is not shown, and what it lacks is installed where the user is.</summary>
    [Fact]
    public async Task Every_kind_is_there_and_one_without_programs_is_installed_from_the_form()
    {
        var elephant = new DatabaseKind(Id("elephant"), "Elephant", 5432, "admin") { IsInstalled = false };
        _databases.Kinds.AddRange([elephant, new DatabaseKind(Acme, "Acme", 3306, "root"), Outside(isInstalled: false)]);
        var page = Page();
        await page.AddConnectionCommand.ExecuteAsync(null);
        var form = page.NewConnection!;

        Assert.Equal(["Elephant · not installed", "Acme", "Outside · not installed"], form.Kinds.Select(kind => kind.ToString()));
        Assert.Equal(("Acme", string.Empty), (form.Kind!.ToString(), form.Missing));
        (form.Name, form.Host, form.Password) = ("Shop", "db.example.com", "secret");
        Assert.True(form.IsComplete);

        form.Kind = form.Kinds[2];
        Assert.Contains("Its programs", form.Missing, StringComparison.Ordinal);
        Assert.False(form.CanInstall);
        Assert.False(form.IsComplete);

        form.Kind = form.Kinds[0];
        Assert.True(form.CanInstall);
        Assert.False(form.IsComplete);
        _installer.Refusal = Problem.Error(ProblemCodes.ProjectDownloadFailed);
        await page.InstallKindCommand.ExecuteAsync(form);
        Assert.True(form.HasFailed);
        Assert.Same(form, page.NewConnection);

        _installer.Refusal = null;
        _installer.Installing = _ => _databases.Kinds[0] = elephant with { IsInstalled = true };
        await page.InstallKindCommand.ExecuteAsync(form);

        Assert.Equal([elephant.PackageId], _installer.Installed);
        Assert.Same(form, page.NewConnection);
        Assert.Equal(("Elephant", string.Empty, "Shop", "secret", "5432", "admin", true), (form.Kind!.ToString(), form.Failure, form.Name, form.Password, form.Port, form.User, form.IsComplete));
    }

    [Theory]
    [InlineData(@"PC\ONE", "", @"\\pc\share", true, 0)]
    [InlineData(@"PC\ONE", "", "", false, 0)]
    [InlineData(@".\ONE", "", "", true, 0)]
    [InlineData(".", "1433", "", true, 0)]
    [InlineData(@"(localdb)\ONE", "", "", true, 0)]
    [InlineData("(localdb)", "", "", false, 0)]
    [InlineData("127.0.0.1", "1444", "", true, 1444)]
    [InlineData("127.0.0.1", "", "", false, 0)]
    [InlineData("192.168.1.20", "1433", "share", false, 1433)]
    [InlineData("192.168.1.20", "1433", @"\\pc\share", true, 1433)]
    [InlineData(@"PC\ONE;x", "1433", @"\\pc\share", false, 0)]
    [InlineData(@"PC\", "1433", @"\\pc\share", false, 0)]
    [InlineData(@"tcp:PC", "1433", @"\\pc\share", false, 1433)]
    public void One_that_writes_its_files_itself_has_a_name_and_a_folder(string host, string port, string folder, bool isComplete, int saved)
    {
        var form = new ConnectionForm([Outside()], []) { Name = "Shop", Host = host, Port = port, Folder = folder };

        Assert.Equal(isComplete, form.IsComplete);
        Assert.Equal((saved, string.Empty, folder), (form.Connection().Port, form.Connection().User, form.Connection().Folder));
    }

    [Fact]
    public async Task A_folder_that_is_not_there_is_said_before_anything_is_saved()
    {
        _databases.Kinds.Add(Outside());
        var page = Page();
        await page.AddConnectionCommand.ExecuteAsync(null);
        var form = page.NewConnection!;
        (form.Name, form.Host, form.Folder) = ("Office", @"PC\ONE", @"\\pc\share");
        _dialogs.MissingFolders.Add(@"\\pc\share");

        await page.SaveConnectionCommand.ExecuteAsync(form);
        Assert.Contains(@"\\pc\share", form.Failure, StringComparison.Ordinal);
        Assert.Empty(_connections.Kept);

        _dialogs.MissingFolders.Clear();
        await page.SaveConnectionCommand.ExecuteAsync(form);
        Assert.Equal(@"PC\ONE", Assert.Single(_connections.Kept).Host);
    }

    [Fact]
    public async Task One_that_answers_and_does_not_let_the_user_in_is_not_called_connected()
    {
        _databases.Add(Shop, answers: true, "orders");
        _databases.Failing.Add("list");
        var page = Page();
        await page.LoadCommand.ExecuteAsync(null);

        Assert.Equal((Strings.Databases_Connection_Silent, ServiceIndicator.Stopped), (page.Servers[0].State, page.Servers[0].Indicator));
    }

    [Theory]
    [InlineData("db.example.com", "3306", "me", true)]
    [InlineData("::1", "3306", "me", true)]
    [InlineData("https://db.example.com", "3306", "me", false)]
    [InlineData("db.example.com:3306", "3306", "me", false)]
    [InlineData("--protocol=pipe", "3306", "me", false)]
    [InlineData("db", "0", "me", false)]
    [InlineData("db", "65536", "me", false)]
    [InlineData("db", "3306", "-e", false)]
    [InlineData("db", "3306", "", false)]
    [InlineData("db", "3306", "{database}", false)]
    public void Only_what_a_program_reads_as_it_is_meant_is_taken(string host, string port, string user, bool isTaken)
    {
        var form = new ConnectionForm([new DatabaseKind(Acme, "Acme", 3306, "root")], []) { Name = "Shop", Host = host, Port = port, User = user };

        Assert.Equal(isTaken, form.IsComplete);
        Assert.Equal(isTaken || user.Length == 0, form.HostProblem.Length + form.PortProblem.Length + form.UserProblem.Length == 0);
    }

    [Fact]
    public void Two_have_no_name_in_common_and_an_own_place_each()
    {
        var kinds = new[] { new DatabaseKind(Acme, "Acme", 3306, "root") };

        Assert.False(new ConnectionForm(kinds, [Shop]) { Name = "shop", Host = "db" }.IsComplete);
        Assert.Equal("connection-shop-2", new ConnectionForm(kinds, [Shop]) { Name = "shop!", Host = "db" }.Connection().Id);
        Assert.Equal("127.0.0.1", new ConnectionForm(kinds, []) { Name = "Here", Host = "LocalHost" }.Connection().Host);
    }

    [Fact]
    public async Task An_added_one_shows_where_it_is_and_keeps_its_backups_when_its_name_changes()
    {
        _connections.Kept.Add(Shop);
        _databases.Kinds.Add(new DatabaseKind(Acme, "Acme", 3306, "root"));
        _databases.Add(Shop, answers: true, "orders");
        var page = Page();
        await page.LoadCommand.ExecuteAsync(null);
        var row = page.Servers[0];

        Assert.Equal(("Shop · acme", Strings.Databases_Connection_Answers, true), (row.Title, row.State, row.IsAdded));
        Assert.Contains("me@db.example.com:3306", row.Connection, StringComparison.Ordinal);

        await page.ChangeConnectionCommand.ExecuteAsync(row);
        Assert.Equal(("secret", false), (row.Connecting!.Password, row.Connecting.CanForget));
        row.Connecting.Name = "Store";
        await page.SaveConnectionCommand.ExecuteAsync(row.Connecting);

        Assert.Equal(("connection-shop", "Store"), (Assert.Single(_connections.Kept).Id, _connections.Kept[0].Name));
    }

    [Fact]
    public async Task One_that_does_not_answer_is_not_started_and_says_why()
    {
        _databases.Add(Shop, answers: false, "orders");
        _backups.Backups.Add(new DatabaseBackup
        {
            PackageId = Acme, Version = Shop.Id, Database = "orders", TakenAt = DateTimeOffset.UnixEpoch, Reason = BackupReason.Asked, SizeInBytes = 1, File = "a",
        });
        var page = Page();
        await page.LoadCommand.ExecuteAsync(null);

        Assert.Contains("db.example.com:3306", page.Servers[0].Note, StringComparison.Ordinal);
        await page.RestoreCommand.ExecuteAsync(page.Servers[0].Databases[0].Backups[0]);

        Assert.Empty(_services.Started);
        Assert.Empty(_backups.Operations);
        Assert.Contains("db.example.com:3306", page.Servers[0].Databases[0].Failure, StringComparison.Ordinal);
    }

    /// <summary>A restore there would write over somebody's data, which nobody asked for.</summary>
    [Fact]
    public async Task Backups_of_another_server_are_never_shown_under_an_added_one()
    {
        _databases.Add(Shop, answers: true);
        _backups.Backups.Add(new DatabaseBackup
        {
            PackageId = Acme, Version = "1", Database = "orders", TakenAt = DateTimeOffset.UnixEpoch, Reason = BackupReason.Asked, SizeInBytes = 1, File = "a",
        });
        var page = Page();
        await page.LoadCommand.ExecuteAsync(null);
        Assert.Empty(page.Servers[0].Databases);

        // Those of one that was removed can go to the server of this computer.
        _backups.Backups[0] = _backups.Backups[0] with { Version = "connection-gone" };
        _databases.Add(Acme, "1", running: true);
        await page.LoadCommand.ExecuteAsync(null);
        Assert.Equal([1, 0], page.Servers.Select(server => server.Databases.Count));
    }

    [Fact]
    public async Task What_replaces_or_deletes_on_an_added_one_says_where_that_is()
    {
        _databases.Add(Shop, answers: true, "orders");
        var page = Page(confirms: false);
        await page.LoadCommand.ExecuteAsync(null);

        await PressAsync(ActionOf(page, "orders", Strings.Databases_Drop));

        Assert.Contains("db.example.com", _dialogs.Asked[^1].Message, StringComparison.Ordinal);
        Assert.Empty(_backups.Operations);
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public async Task An_installed_one_is_signed_in_to_as_the_user_says_and_a_stopped_one_is_not_asked(bool running, int tried)
    {
        _databases.Add(Acme, "1", running, "shop");
        var page = Page();
        await page.LoadCommand.ExecuteAsync(null);
        await page.ChangeConnectionCommand.ExecuteAsync(page.Servers[0]);
        var form = page.Servers[0].Connecting!;

        Assert.Equal((false, "admin", true, false), (form.IsAdded, form.User, form.HasPortElsewhere, form.CanForget));
        form.Password = "secret";
        await page.SaveConnectionCommand.ExecuteAsync(form);

        var kept = Assert.Single(_connections.Kept);
        Assert.Equal(("1", "admin", "secret", false), (kept.Id, kept.User, kept.Password, kept.IsAdded));
        Assert.Equal(tried, _databases.Tried.Count);

        _databases.Servers[0] = _databases.Servers[0] with { Connection = kept };
        await page.LoadCommand.ExecuteAsync(null);
        await page.ChangeConnectionCommand.ExecuteAsync(page.Servers[0]);
        await page.ForgetConnectionCommand.ExecuteAsync(page.Servers[0].Connecting);
        Assert.Empty(_connections.Kept);
    }

    [Theory]
    [InlineData(true, 0)]
    [InlineData(false, 1)]
    public async Task Removing_one_asks_first_and_leaves_its_backups(bool confirms, int left)
    {
        _connections.Kept.Add(Shop);
        _databases.Add(Shop, answers: true, "orders");
        var page = Page(confirms);
        await page.LoadCommand.ExecuteAsync(null);

        await page.RemoveConnectionCommand.ExecuteAsync(page.Servers[0]);

        Assert.Equal(left, _connections.Kept.Count);
        Assert.Empty(_backups.Operations);
    }

    // ----- a server whose tools come apart (CR-110) ----------------------------------------

    private static DatabaseKind Leaf(bool isInstalled) => new(Acme, "Leaf", 27017, string.Empty)
    {
        Needs = Id("leaf-tools"), Programs = "Leaf Tools", OffersEncryption = true, IsInstalled = isInstalled,
    };

    [Fact]
    public async Task Without_its_tools_the_databases_are_shown_and_the_tools_are_offered()
    {
        var server = _databases.Add(Acme, "1", running: true, "shop");
        _databases.Servers[0] = server with { HasPrograms = false, Declared = server.Declared with { MakesItself = true, Format = new DatabaseFormat("archive", ["m"]) } };
        _databases.Kinds.Add(Leaf(isInstalled: false));
        var page = Page();
        await page.LoadCommand.ExecuteAsync(null);
        var row = page.Servers[0];

        Assert.Equal((false, false, false), (row.CanMake, row.CanImport, row.Databases.Single().CanBackUp));
        Assert.Contains("Leaf Tools", row.Note, StringComparison.Ordinal);
        Assert.Contains("Leaf Tools", row.NeedsText, StringComparison.Ordinal);

        _installer.Refusal = Problem.Error(ProblemCodes.ProjectDownloadFailed);
        await page.InstallNeededCommand.ExecuteAsync(row);
        Assert.NotEmpty(page.Servers[0].Failure);

        _installer.Refusal = null;
        _installer.Installing = _ => _databases.Servers[0] = _databases.Servers[0] with { HasPrograms = true };
        await page.InstallNeededCommand.ExecuteAsync(page.Servers[0]);

        Assert.Equal([Id("leaf-tools")], _installer.Installed);
        row = page.Servers[0];
        Assert.Equal((null, string.Empty, false, true, true), (row.Needs, row.Note, row.CanMake, row.CanImport, row.Databases.Single().CanBackUp));
    }

    [Fact]
    public async Task One_that_asks_for_nobody_needs_no_user_and_can_be_encrypted()
    {
        _databases.Kinds.AddRange([Leaf(isInstalled: true), new DatabaseKind(Id("other"), "Other", 3306, "root")]);
        var page = Page();
        await page.AddConnectionCommand.ExecuteAsync(null);
        var form = page.NewConnection!;
        (form.Name, form.Host, form.IsEncrypted) = ("Shop", "db.example.com", true);

        Assert.Equal((true, true, true, false), (form.IsComplete, form.CanHaveNoUser, form.OffersEncryption, form.HasWindowsUser));
        await page.SaveConnectionCommand.ExecuteAsync(form);
        Assert.Equal((string.Empty, true), (_connections.Kept[0].User, _connections.Kept[0].IsEncrypted));

        // Chosen for one kind, it says nothing about another.
        form.Kind = form.Kinds[1];
        form.User = string.Empty;
        Assert.Equal((false, false, false), (form.IsComplete, form.OffersEncryption, form.Connection().IsEncrypted));
    }
}
