using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using DevServer.App.Resources;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.ProjectManager;
using DevServer.Core.Modules.VersionManager;
using DevServer.Infrastructure.Discovery;
using Microsoft.Extensions.DependencyInjection;

namespace DevServer.EndToEnd.Windowed;

/// <summary>
/// The application with its window, used as a person uses it from the first start to the end, on a desktop that nobody
/// sees. The unit tests show each page with a computer that is only told about; here the pages, the servers and what
/// happens between them are the real ones.
/// </summary>
internal sealed class WindowScenario : Scenario
{
    private readonly WindowsStandIn _windows;
    private readonly WindowApplication _composed;
    private readonly TaskCompletionSource<int> _ended = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly string _root;
    private Application? _application;
    private Hand _hand = null!;

    public WindowScenario(RunPaths paths, ProcessGroup processes, Report report, string root)
        : base(paths, processes, report)
    {
        _root = root;
        _windows = new WindowsStandIn(Path.Combine(root, "Recycle Bin"));
        _composed = new WindowApplication(paths, _windows);
    }

    public override async Task ExecuteAsync(CancellationToken cancellationToken)
    {
        await LoadAsync(cancellationToken);
        await OpenAsync();
        await BeginAsync(cancellationToken);
        await BreakAsync(cancellationToken);
        await WhileItInstallsAsync();
        await DatabasesAsync(cancellationToken);
        await FoldersAsync();
        await SettingsAsync();
        await LeaveAsync(cancellationToken);
    }

    public override async Task CleanUpAsync()
    {
        if (_application is { } application && !_ended.Task.IsCompleted)
        {
            await application.Dispatcher.InvokeAsync(application.Shutdown);
            await Task.WhenAny(_ended.Task, Task.Delay(TimeSpan.FromSeconds(20)));
        }

        await _services.GetRequiredService<UserServiceRegistry>().StopAllAsync();
        await base.CleanUpAsync();
    }

    /// <summary>Starts the application as Windows does, and waits for its window.</summary>
    private async Task OpenAsync()
    {
        var ready = new TaskCompletionSource<Dispatcher>(TaskCreationOptions.RunContinuationsAsynchronously);

        var thread = new Thread(() =>
        {
            try
            {
                OwnDesktop.Enter();
                _application = _composed.Create();
                _application.Startup += (_, _) => ready.TrySetResult(Dispatcher.CurrentDispatcher);
                _ended.TrySetResult(_application.Run());
            }
            catch (Exception ex)
            {
                ready.TrySetException(ex);
                _ended.TrySetException(ex);
            }
        })
        { Name = "The window", IsBackground = true };

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        _hand = new Hand(await ready.Task, Path.Combine(_root, "pictures"));
        Require(_report.Check("the window opens", await WaitAsync(async () => (await _hand.CountAsync()).IsWindowThere, 30)));
    }

    // ----- the places of the menu, without Mail and without the page for advanced users ----

    private const Key ToHome = Key.D1;
    private const Key ToProjects = Key.D2;
    private const Key ToDatabases = Key.D3;
    private const Key ToPackages = Key.D4;
    private const Key ToServices = Key.D5;
    private const Key ToProblems = Key.D6;
    private const Key ToDownloads = Key.D7;
    private const Key ToSettings = Key.D8;

    // ----- the first start ----------------------------------------------------------------

    private async Task BeginAsync(CancellationToken cancellationToken)
    {
        await SeesAsync("nothing is here yet: three ways to begin", Strings.Projects_Choice_Folder, "first start");

        var shop = await MakeAsync("shop", ("index.php", "<?php echo 'shop ', PHP_VERSION;"));
        _windows.Chosen.Enqueue(shop);
        await _hand.PressAsync(Strings.Projects_OpenFolder);
        await SeesAsync("the folder is opened, and says what it lacks", Strings.Projects_NotReady, "a folder that lacks everything");

        await _hand.PressAsync(Strings.Projects_Prepare);
        await SeesAsync("there is one question", Strings.Format("Approval_Title_ProjectPrepare", "shop"), "the one question");
        var question = string.Join('\n', await _hand.ReadAsync());
        Record("which names all that is installed", question.Contains("• PHP 8", StringComparison.Ordinal) && question.Contains("• nginx", StringComparison.Ordinal), question);
        await _hand.PressAsync(Strings.Projects_Prepare);

        // The whole menu while that goes on. The page is left, and the work is not.
        foreach (var (key, title) in new[]
        {
            (ToDatabases, Strings.Databases_Schedule_Heading), (ToPackages, Strings.Packages_Description), (ToServices, Strings.Services_Description),
            (ToProblems, Strings.Logs_Description), (ToDownloads, Strings.Downloads_Description), (ToSettings, Strings.Settings_Advanced_Heading),
            (ToHome, Strings.NewProject_Open), (ToProjects, Strings.Projects_Description),
        })
        {
            await _hand.KeysAsync(key, control: true);
            Record($"Ctrl+{(int)key - (int)Key.D0} opens its page", await _hand.SeesAsync(title));
        }

        Require(Record("it goes on without its page, and the project runs", await _hand.SeesAsync(Running, TimeSpan.FromMinutes(5), isAll: true)));
        await _hand.PressAsync("shop");
        await SeesAsync("its first page was asked for, and the line says that it answers", Answers, "the project answers");
        await _hand.PressAsync(Strings.Projects_OpenSite);
        var opened = _windows.Done.LastOrDefault(done => done.StartsWith("opened ", StringComparison.Ordinal))?["opened ".Length..];
        var page = opened is null ? (0, "nothing was opened") : await GetAsync(new Uri(opened), cancellationToken);
        Record("its site opens in the browser", page is (200, _) && page.Item2.StartsWith("shop 8", StringComparison.Ordinal), $"{opened} {page}");
    }

    private static string Running => Strings.Get("ProjectStatus_Running");

    /// <summary>The beginning of the line that says how fast the first page was.</summary>
    private static string Answers => Strings.SiteCheck_Answers.Split('{')[0];

    // ----- something goes wrong -----------------------------------------------------------

    private async Task BreakAsync(CancellationToken cancellationToken)
    {
        await _hand.KeysAsync(ToHome, control: true);
        await SeesAsync("Home says that all is well", Strings.Home_State_Good, "Home");
        await _hand.KeysAsync(ToProjects, control: true);
        await _hand.PressAsync("shop");

        await File.WriteAllTextAsync(Path.Combine(_root, "work", "shop", "index.php"), "<?php\n\nload_the_cart();\n", cancellationToken);

        // PHP looks at a file again only after a moment.
        await Task.Delay(TimeSpan.FromSeconds(3), cancellationToken);
        await _hand.PressAsync(Strings.SiteCheck_Check);
        await SeesAsync("an error in the page is said with its place", "load_the_cart() (index.php", "the page is broken");
        await _hand.PressAsync(Strings.Projects_ShowLog);
        await SeesAsync("the button beside it opens the log that has it", "Uncaught Error: Call to undefined function load_the_cart()", "the log of the error");
        await File.WriteAllTextAsync(Path.Combine(_root, "work", "shop", "index.php"), "<?php echo 'shop again';", cancellationToken);

        // The web server goes on without what it needs.
        await _hand.KeysAsync(ToHome, control: true);
        await SeesAsync("Home says who the servers are for", Strings.Format(nameof(Strings.Home_Services_UsedBy), "shop"), "Home, with a page that is broken");
        Record("and what is wrong, with its reason", (await _hand.ReadAsync()).Any(text => text.StartsWith("shop: ", StringComparison.Ordinal) && text.Contains("load_the_cart()", StringComparison.Ordinal)));
        await _hand.PressAsync(Strings.Services_Stop, place: 2);
        await SeesAsync("a server that is stopped there leaves another one without what it needs, which Home says", Strings.Home_Services_RequirementNotRunning, "Home, with PHP stopped");
        await _hand.KeysAsync(ToProjects, control: true);
        Record("a server that is missing is offered beside the projects", await WaitAsync(() => _hand.CanPressAsync("PHP"), 20), await _hand.DescribeAsync());
        Record("Problems is marked", await WaitAsync(async () => (await _hand.ReadAsync()).Contains("!"), 20));
        await _hand.PictureAsync("PHP is stopped");
        await _hand.PressAsync("PHP");
        Record("started again, the project runs", await _hand.SeesAsync(Running, isAll: true));
        Record("and the mark goes by itself", await WaitAsync(async () => !(await _hand.ReadAsync()).Contains("!"), 20));
    }

    // ----- the menu while something is installed ------------------------------------------

    private async Task WhileItInstallsAsync()
    {
        await _hand.KeysAsync(ToPackages, control: true);
        await _hand.KeysAsync(Key.F, control: true);
        await _hand.TypeAsync(Strings.Packages_SearchTerm_Placeholder, "MariaDB");
        await _hand.PressAsync("MariaDB");
        await _hand.PressAsync(Strings.Packages_Install);
        await SeesAsync("a package is installed after a question of its own", Strings.Format("Approval_Title_PackageInstall", "MariaDB"), "may it be installed");
        await _hand.PressAsync(Strings.Get("Approval_Confirm_PackageInstall"));

        await _hand.CloseWindowAsync();
        await SeesAsync("closing the window asks what becomes of it", Strings.Leaving_Title, "closing while it installs");
        await _hand.PressAsync(Strings.Leaving_Stay);
        Record("and it can stay open", await _hand.CountAsync() is (true, 0));

        // In the middle of it. The window is made again, and what goes on is still there.
        await _hand.KeysAsync(ToSettings, control: true);
        await _hand.PressAsync(Strings.Settings_Theme_Light);
        await SpeakAsync(Strings.Settings_Language_Arabic, isFromTheRight: true);
        Record("the language is changed where the user is", await _hand.SeesAsync(Strings.Settings_Title));
        await _hand.PictureAsync("settings in Arabic");
        await _hand.KeysAsync(ToHome, control: true);
        await _hand.PictureAsync("Home in Arabic");
        await _hand.KeysAsync(ToProjects, control: true);
        await SeesAsync("the projects in Arabic", Strings.Projects_Description, "the projects in Arabic");
        await _hand.PressAsync("shop");
        await _hand.PictureAsync("a project in Arabic");
        await _hand.KeysAsync(ToSettings, control: true);
        await SpeakAsync(Strings.Settings_Language_English, isFromTheRight: false);
        await _hand.PressAsync(Strings.Settings_Theme_Dark);

        // A page is found as it was left.
        await _hand.KeysAsync(ToPackages, control: true);
        await _hand.KeysAsync(Key.F, control: true);
        await _hand.TypeAsync(Strings.Packages_SearchTerm_Placeholder, "MariaDB");
        await _hand.KeysAsync(ToDownloads, control: true);
        await _hand.KeysAsync(ToPackages, control: true);
        var packages = await _hand.DescribeAsync();
        Record("a page is as it was left", packages.Contains("= \"MariaDB\"", StringComparison.Ordinal), packages);
        await _hand.PressAsync("MariaDB");
        Require(Record("the installation ends meanwhile",
            await WaitAsync(async () => (await _hand.DescribeAsync()).Contains($"MariaDB, {Strings.Get("Packages_Install_State_Installed")}", StringComparison.Ordinal), 300)));
        await _hand.PictureAsync("the package is installed");
    }

    /// <summary>Chooses a language, and waits for it: every text here is compared in the language of the moment.</summary>
    private async Task SpeakAsync(string language, bool isFromTheRight)
    {
        await _hand.PressAsync(language);
        Require(await WaitAsync(() => Task.FromResult(Strings.Display.TextInfo.IsRightToLeft == isFromTheRight), 20));
        await _hand.SettleAsync();
    }

    // ----- databases ----------------------------------------------------------------------

    private async Task DatabasesAsync(CancellationToken cancellationToken)
    {
        await _hand.KeysAsync(ToDatabases, control: true);
        await _hand.PressAsync(Strings.Services_Start);
        await _hand.PressAsync(Strings.Databases_New);
        await _hand.TypeAsync(Strings.Databases_Name, "notes");
        await _hand.PressAsync(Strings.Databases_Create);
        Record("a database is made", await _hand.SeesAsync("notes"));

        var file = Path.Combine(_root, "work", "customers.sql");
        await File.WriteAllTextAsync(file, "CREATE TABLE customers (id INT PRIMARY KEY);\nINSERT INTO customers VALUES (1), (2);\n", cancellationToken);
        _windows.Chosen.Enqueue(file);
        await _hand.PressAsync(Strings.Databases_Import);
        await _hand.PictureAsync("importing a file");
        await _hand.PressAsync(Strings.Databases_Import_Start);
        Record("a file is imported", await _hand.SeesAsync(Strings.Databases_ImportDone));

        await _hand.PressAsync(Strings.Format(nameof(Strings.Databases_More), "customers"));
        await _hand.PictureAsync("the menu of a database");
        await _hand.PressAsync(Strings.Databases_Drop);
        await SeesAsync("deleting it asks first, and says that it is saved", Strings.Format(nameof(Strings.Databases_Drop_Title), "customers"), "deleting a database");
        await _hand.PressAsync(Strings.Databases_Drop_Confirm);
        Record("it is deleted, and its backup stays", await _hand.SeesAsync(Strings.Databases_Dropped));

        // One with a database of its own, from any page.
        var orders = await MakeAsync("orders",
            ("composer.json", """{ "require": { "laravel/framework": "^13.0" } }"""), ("vendor/autoload.php", "<?php"), ("artisan", Artisan), ("public/index.php", Page),
            (".env.example", "APP_KEY=base64:x\nDB_CONNECTION=mysql\nDB_HOST=127.0.0.1\nDB_PORT=3306\nDB_DATABASE=orders\nDB_USERNAME=root\nDB_PASSWORD=\n"));
        _windows.Chosen.Enqueue(orders);
        await _hand.KeysAsync(Key.O, control: true);
        await _hand.PressAsync(Strings.Projects_Prepare);
        await _hand.PressAsync(Strings.Projects_Prepare);
        Require(Record("a project with a database is prepared and answers", await _hand.SeesAsync(Answers, TimeSpan.FromMinutes(5)), await _hand.DescribeAsync()));

        await _hand.PressAsync(Strings.Projects_Remove_Heading);
        await _hand.PressAsync(Strings.Projects_Remove);
        await SeesAsync("removing it asks about its files and its database", "orders (MariaDB", "removing a project");
        await _hand.PressAsync(Strings.Get("Approval_TakeKept_KeepDatabase"));
        await _hand.PressAsync(Strings.Get("Approval_Further_ProjectRemove"));
        Record("it is gone with both", await _hand.SeesAsync(Strings.Format(nameof(Strings.Projects_DatabaseDeleted), "orders"), TimeSpan.FromMinutes(1)) && !Directory.Exists(orders));
        Record("its files are in the Recycle Bin", _windows.Done.Contains($"thrown away {orders}"));
    }

    private const string Page =
        """
        <?php
        $env = parse_ini_file(__DIR__ . '/../.env', false, INI_SCANNER_RAW);
        $database = new PDO("mysql:host={$env['DB_HOST']};port={$env['DB_PORT']};dbname={$env['DB_DATABASE']}", $env['DB_USERNAME'], $env['DB_PASSWORD']);
        echo 'orders ', $database->query('SELECT COUNT(*) FROM orders')->fetchColumn();
        """;

    private const string Artisan =
        """
        <?php
        $env = parse_ini_file(__DIR__ . '/.env', false, INI_SCANNER_RAW);
        $database = new PDO("mysql:host={$env['DB_HOST']};port={$env['DB_PORT']};dbname={$env['DB_DATABASE']}", $env['DB_USERNAME'], $env['DB_PASSWORD']);
        if ($argv[1] === 'migrate') { $database->exec('CREATE TABLE IF NOT EXISTS orders (id INT PRIMARY KEY)'); }
        """;

    // ----- folders from File Explorer -----------------------------------------------------

    private async Task FoldersAsync()
    {
        string[] names = ["alpha", "beta", "gamma"];
        var folders = new List<string>();

        foreach (var name in names)
        {
            folders.Add(await MakeAsync(name, ("index.php", $"<?php echo '{name}';"), ("inside/index.php", "<?php echo 'inside';")));
        }

        // One after another, faster than the first is ready.
        foreach (var folder in folders)
        {
            await _hand.DropAsync(folder);
        }

        Record("folders dropped one after another are all opened",
            await WaitAsync(async () => names.All(name => _windows.Done.Any(done => done.StartsWith($"opened http://{name}.", StringComparison.Ordinal))), 60), string.Join(", ", _windows.Done));
        Record("and the last one says so", await _hand.SeesAsync(Strings.Projects_AddedAndStarted.Split("{0}")[1].Split("{1}")[0]));
        await _hand.KeysAsync(Key.Left, alt: true);
        Record("Alt and the left arrow lead back to the list", await _hand.SeesAsync(Strings.Projects_Description));
        await SeesAsync("they are all on it", "gamma.localhost", "several projects");

        await _hand.DropAsync(Path.Combine(folders[0], "inside"));
        await SeesAsync("a folder inside a project asks", Strings.Format(nameof(Strings.Projects_Inside_Title), "alpha"), "a folder inside a project");
        await _hand.PressAsync(Strings.Common_Cancel);
        await _hand.DropAsync(Path.Combine(folders[0], "index.php"));
        Record("a file does nothing", await _hand.SeesAsync(Strings.Projects_Description) && await _hand.CountAsync() is (true, 0));
        await _hand.DropAsync(folders[1]);
        Record("one that is there is shown", await WaitAsync(() => _hand.CanPressAsync(Strings.Projects_Restart), 10));
        await _hand.KeysAsync(Key.Left, alt: true);
    }

    // ----- settings -----------------------------------------------------------------------

    private async Task SettingsAsync()
    {
        await _hand.KeysAsync(ToSettings, control: true);
        await SetAsync(Strings.Settings_Advanced_Show);
        Record("the page for advanced users comes into the menu", await WaitAsync(() => _hand.CanPressAsync(Strings.Nav_Environments), 10));
        await _hand.PressAsync(Strings.Nav_Environments);
        await SeesAsync("environments are listed", "nginx", "environments");
        await _hand.KeysAsync(ToServices, control: true);
        await _hand.PictureAsync("all services");

        // One more entry stands before it.
        await _hand.KeysAsync(ToSettings + 1, control: true);
        await SetAsync(Strings.Settings_Advanced_Show);
        Record("and goes again", await WaitAsync(async () => !await _hand.CanPressAsync(Strings.Nav_Environments), 10));

        // Only asked: what was downloaded belongs to whoever started this run.
        await _hand.KeysAsync(ToSettings, control: true);

        if (await WaitAsync(() => _hand.CanPressAsync(Strings.Storage_FreeUp), 20))
        {
            await _hand.PressAsync(Strings.Storage_FreeUp);
            await SeesAsync("freeing up space asks first", Strings.Storage_FreeUp_Title, "free up space");
            await _hand.PressAsync(Strings.Common_Cancel);
        }

        await _hand.KeysAsync(ToProblems, control: true);
        await _hand.PressAsync(Strings.Nav_Check);
        await _hand.PressAsync(Strings.Diagnostics_Report);
        Record("the problem report is shown before it is saved",
            await WaitAsync(async () => (await _hand.DescribeAsync()) is var said && said.Contains("DevServer problem report", StringComparison.Ordinal) &&
                !said.Contains($@"\{Environment.UserName}\", StringComparison.OrdinalIgnoreCase), 30));
        await _hand.PictureAsync("the problem report");
    }

    // ----- the menu beside the clock, and the end -----------------------------------------

    private async Task LeaveAsync(CancellationToken cancellationToken)
    {
        await _hand.KeysAsync(ToSettings, control: true);
        await SetAsync(Strings.Settings_Tray_Keep);
        await _hand.CloseWindowAsync();
        Record("the window goes behind the icon, and nothing ends", await WaitAsync(async () => !(await _hand.CountAsync()).IsWindowThere, 10) && !_ended.Task.IsCompleted);

        await InTrayAsync("alpha", Strings.Projects_Stop, "a project is stopped there", async () => await StatusAsync("alpha") is ProjectStatus.Stopped);
        await InTrayAsync("alpha", Strings.Projects_Start, "and started", async () => await StatusAsync("alpha") is ProjectStatus.Running);
        await InTrayAsync("alpha", Strings.Projects_OpenEditor, "its folder opens in the editor", () => Task.FromResult(_windows.Done.Any(done => done.EndsWith(@"\work\alpha", StringComparison.Ordinal) && done.StartsWith("Visual", StringComparison.Ordinal))));

        await _hand.ClickTrayAsync(isRight: false);
        Record("a click brings the window back", (await _hand.CountAsync()).IsWindowThere);

        // Waiting for something to end can be taken back.
        var file = Path.Combine(_root, "work", "large.sql");
        await File.WriteAllLinesAsync(file, Enumerable.Range(0, 4_000)
            .Select(part => $"INSERT INTO entries VALUES {string.Join(", ", Enumerable.Range(1, 50).Select(row => $"({(part * 50) + row}, 'a row of a large file')"))};")
            .Prepend("CREATE TABLE entries (id INT PRIMARY KEY, name VARCHAR(60));"), cancellationToken);
        _windows.Chosen.Enqueue(file);
        await _hand.KeysAsync(ToDatabases, control: true);
        await _hand.PressAsync(Strings.Databases_Import);
        await _hand.PressAsync(Strings.Databases_Import_Start);
        Require(await _hand.SeesAsync(Strings.Databases_Import_Importing.Split('{')[0], TimeSpan.FromMinutes(1)));
        await QuitAsync("Quit asks about an import", "quitting while it imports");
        await _hand.PressAsync(Strings.Leaving_Wait);
        await _hand.PressAsync(Strings.Leaving_Stay);
        Record("it stays open after all, and the import ends", await _hand.SeesAsync(Strings.Databases_ImportDone, TimeSpan.FromMinutes(3)) && !_ended.Task.IsCompleted);

        // And something can be stopped instead. The server is taken away for that and installed again.
        var site = await AddressAsync("alpha");
        await _hand.KeysAsync(ToPackages, control: true);
        await _hand.TypeAsync(Strings.Packages_SearchTerm_Placeholder, "MariaDB");
        await _hand.PressAsync("MariaDB");
        await _hand.PressAsync(Strings.Packages_Remove);
        await SeesAsync("removing a package asks first", Strings.Format("Approval_Title_PackageRemove", "MariaDB"), "removing a package");
        await _hand.PressAsync(Strings.Get("Approval_Confirm_PackageRemove"));
        Require(Record("it is removed", await WaitAsync(async () => (await _hand.DescribeAsync()).Contains($"MariaDB, {Strings.Get("Packages_Install_State_NotInstalled")}", StringComparison.Ordinal), 60)));
        await _hand.PressAsync(Strings.Packages_Install);
        await _hand.PressAsync(Strings.Get("Approval_Confirm_PackageInstall"));
        await QuitAsync("Quit asks about an installation", "quitting while it installs");
        var clock = Stopwatch.StartNew();
        await _hand.PressAsync(Strings.Leaving_Stop);
        Require(Record(
            "it is stopped, and DevServer ends",
            await Task.WhenAny(_ended.Task, Task.Delay(TimeSpan.FromSeconds(70), cancellationToken)) == _ended.Task && await _ended.Task == 0, Seconds(clock)));

        var installed = await _services.GetRequiredService<IVersionManager>().AllInstalledAsync(cancellationToken);
        var folder = Path.Combine(_paths.PackagesDirectory, "mariadb");
        var isRecorded = installed.Any(record => record.PackageId.Value == "mariadb");
        var isThere = Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any();

        // On a fast computer it was over before it was stopped. Then it is there, and all of it.
        Record("nothing half done is left of it", isRecorded == isThere, $"recorded: {isRecorded}, in its folder: {isThere}");
        Record("and the servers stay on", await GetAsync(site, cancellationToken) is (200, "alpha"));
    }

    private async Task QuitAsync(string what, string picture)
    {
        await _hand.ClickTrayAsync(isRight: true);
        await _hand.PressAsync(Strings.Tray_Quit);
        await SeesAsync(what, Strings.Leaving_Title, picture);
    }

    private async Task InTrayAsync(string project, string command, string what, Func<Task<bool>> isDone)
    {
        await _hand.ClickTrayAsync(isRight: true);

        if (command == Strings.Projects_Stop)
        {
            await _hand.PictureAsync("the menu beside the clock");
        }

        await _hand.PressAsync(project);
        await _hand.PressAsync(command);
        Record(what, await WaitAsync(isDone, 30));
    }

    private async Task<ProjectStatus?> StatusAsync(string name) =>
        (await _services.GetRequiredService<IProjectOperations>().StatusAsync(await IdAsync(name))).Value?.Status;

    private async Task<Uri> AddressAsync(string name) => (await _services.GetRequiredService<IProjectSites>().AddressesAsync())[await IdAsync(name)];

    private async Task<ProjectId> IdAsync(string name) =>
        (await _services.GetRequiredService<IProjectOperations>().ListAsync()).Single(project => project.Name == name).Id;

    // --------------------------------------------------------------------------------------

    /// <summary>Changes one setting on the page that has just been opened. It counts once it is written.</summary>
    private async Task SetAsync(string setting)
    {
        await _hand.PressAsync(setting);
        await _hand.SeesAsync(Strings.Settings_Saved);
    }

    /// <summary>A small project in a folder of this run.</summary>
    private async Task<string> MakeAsync(string name, params (string File, string Text)[] files)
    {
        var folder = Path.Combine(_root, "work", name);

        foreach (var (file, text) in files)
        {
            var path = Path.Combine(folder, file.Replace('/', '\\'));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await File.WriteAllTextAsync(path, text);
        }

        return folder;
    }

    /// <summary>Checks that a line is there, and keeps a picture of the window.</summary>
    private async Task SeesAsync(string what, string line, string picture)
    {
        var sees = await _hand.SeesAsync(line);
        await _hand.PictureAsync(picture);
        Require(Record(what, sees, sees ? null : await _hand.DescribeAsync()));
    }

    private bool Record(string what, bool passed, string? detail = null) => _report.Check(what, passed, passed ? string.Empty : detail ?? string.Empty);
}
