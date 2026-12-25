using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using DevServer.App.Resources;
using DevServer.App.Services;
using DevServer.App.ViewModels;
using DevServer.Core.Abstractions;
using DevServer.Core.Capabilities;
using DevServer.Core.Domain;
using DevServer.Core.Modules.ServiceManager;
using DevServer.Core.Results;
using DevServer.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DevServer.Tests.Presentation;

/// <summary>What can be done from the icon beside the clock, with the window closed.</summary>
public sealed class TrayMenuTests
{
    private readonly FakeProjectOperations _projects = new();
    private readonly FakeProjectSites _sites = new();
    private readonly FakeApplicationSettingsService _settings = new();
    private readonly FakeDialogService _dialogs = new();
    private readonly Editors _editors = new();
    private readonly Preparation _preparation = new();
    private readonly RunningWork _work = new();

    private readonly FakeProjectBlueprints _blueprints = new();
    private readonly ProjectSiteTests.Check _site = new();
    private readonly SiteChecks _checks;

    public TrayMenuTests() => _checks = new SiteChecks(_site, _settings, NullLogger<SiteChecks>.Instance);

    private TrayProjects Latest() => new(
        _projects, _sites, new FakeSiteNames(), _preparation, new ProjectActivity(TimeProvider.System), new FakeSharedSites(),
        _blueprints, new LatestProjects(_settings), _checks, NullLogger<TrayProjects>.Instance);

    private Project Add(string name, int day)
    {
        var project = ProjectsViewModelTests.SampleProject() with { Id = ProjectId.New(), Name = name, RegisteredAt = DateTimeOffset.UnixEpoch.AddDays(day) };
        _projects.With(project);
        _sites.Addresses[project.Id] = new Uri($"http://{name.Replace('_', '-')}.localhost/");
        return project;
    }

    [Fact]
    public async Task The_menu_has_the_five_the_user_was_at_last_and_then_the_newest()
    {
        var all = Enumerable.Range(1, 7).Select(day => Add($"p{day}", day)).ToArray();
        var latest = new LatestProjects(_settings);
        Assert.Equal(["p7", "p6", "p5", "p4", "p3"], latest.Of(all).Select(project => project.Name));

        latest.Used(all[0].Id);
        latest.Used(all[3].Id);
        latest.Used(all[0].Id);
        Assert.Equal(["p1", "p4", "p7", "p6", "p5"], (await Latest().ReadAsync()).Select(item => item.Project.Name));

        // One that was removed makes room for another.
        Assert.Equal(["p4", "p7", "p6", "p5", "p3"], latest.Of([.. all.Skip(1)]).Select(project => project.Name));
    }

    [Fact]
    public void Each_project_offers_what_fits_its_state_and_an_underscore_is_part_of_its_name() => WindowThread.Run(() =>
    {
        var editor = new ProjectEditor(_editors, _settings);
        Assert.True(editor.LookAsync().IsCompletedSuccessfully);
        var (running, resting) = (Add("my_shop", 1), Add("blog", 2));
        var menu = Icon(editor).Menu(
        [
            new TrayProject(running, _sites.Addresses[running.Id], IsRunning: true, IsAtWork: false),
            new TrayProject(resting, _sites.Addresses[resting.Id], IsRunning: false, IsAtWork: true),
        ]);

        var items = menu.Items.OfType<MenuItem>().ToArray();
        Assert.Equal(4, items.Length);
        Assert.Equal(Strings.Format(nameof(Strings.Tray_Project_Running), "my__shop"), items[1].Header);
        Assert.Equal([Strings.Projects_OpenSite, Strings.Projects_Stop, Strings.Projects_OpenEditor], Texts(items[1]));
        Assert.Equal([Strings.Projects_Start, Strings.Projects_OpenEditor], Texts(items[2]));

        // It is being started already, or was left half made.
        Assert.False(items[2].Items.OfType<MenuItem>().First().IsEnabled);

        Press(items[1], 0);
        Assert.Equal(["http://my-shop.localhost/"], _dialogs.OpenedPages.Select(page => page.AbsoluteUri));
        Press(items[1], 2);
        Assert.Equal([running.Location], _editors.Opened);
        Assert.Equal(running.Id.Value, _settings.Current.LatestProjects[0]);

        static IEnumerable<object> Texts(MenuItem item) => item.Items.OfType<MenuItem>().Select(entry => entry.Header);
    });

    [Fact]
    public async Task One_that_is_not_ready_or_does_not_start_is_left_to_its_page()
    {
        var project = Add("shop", 1);

        // It was never given anything to run on. The page does that, and says what is missing.
        Assert.Equal(TrayStart.Failed, await Latest().StartAsync(project.Id));
        Assert.Empty(_projects.Operations);

        await _projects.AssignEnvironmentAsync(project.Id, EnvironmentId.New());
        var tray = Latest();
        Assert.Equal(TrayStart.Started, await tray.StartAsync(project.Id));
        Assert.True((await tray.ReadAsync())[0].IsRunning);

        // Its first page is asked for once, as after a start in the window. What it said goes with the next stop.
        await tray.CheckingSite;
        Assert.Equal([project.Id], _site.Asked);
        Assert.NotNull(_checks.Of(project.Id));
        Assert.True(await tray.StopAsync(project.Id));
        Assert.Null(_checks.Of(project.Id));

        await _settings.UpdateAsync(current => current with { ChecksSites = false });
        await tray.StartAsync(project.Id);
        await tray.CheckingSite;
        Assert.Single(_site.Asked);
        await tray.StopAsync(project.Id);

        _projects.Operations.Clear();
        _preparation.Needs = [new ProjectNeed(ProjectNeedKind.Folder, "vendor")];
        Assert.Equal(TrayStart.NotReady, await Latest().StartAsync(project.Id));

        // Its own file describes something else than it has.
        _preparation.Needs = [];
        _blueprints.Blueprint = new ProjectBlueprint { Packages = [] };
        Assert.Equal(TrayStart.NotReady, await Latest().StartAsync(project.Id));
        Assert.Empty(_projects.Operations);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Quit_ends_devserver_also_when_closing_the_window_does_not_and_asks_about_running_work(bool isWorking) => WindowThread.Run(() =>
    {
        using var backup = isWorking ? _work.Begin(RunningWorkKind.BackUpDatabase, "shop", canStop: true) : null;
        var leaving = new Leaving(_work, _dialogs, NullLogger<Leaving>.Instance);
        var (window, shown) = (new Window(), 0);
        App.App.KeepWhileWorking(window, leaving, () => window, () => true);
        var icon = new TrayIconService(
            new Healthy(), Dispatcher.CurrentDispatcher, NullLogger<TrayIconService>.Instance, leaving) { Shown = () => window, Show = _ => shown++ };

        Assert.Equal(Strings.Tray_Quit, icon.Menu().Items.OfType<MenuItem>().Last().Header);
        icon.Menu().Items.OfType<MenuItem>().Last().RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));

        // The question belongs in front of the window it is about, which may have been behind the icon.
        Assert.Equal((!isWorking, isWorking ? 1 : 0, isWorking ? 1 : 0), (leaving.IsDecided, _dialogs.Choices.Count, shown));
    });

    [Theory]
    [InlineData("en")]
    [InlineData("ar")]
    public void One_notification_names_however_many_ended_and_fits_what_Windows_has_room_for(string language) => WindowThread.Run(() =>
    {
        System.Globalization.CultureInfo.CurrentUICulture = System.Globalization.CultureInfo.GetCultureInfo(language);
        Assert.Contains("nginx", TrayIconService.Describe(["nginx"]).Title, StringComparison.Ordinal);

        var (title, text) = TrayIconService.Describe(["nginx", "MariaDB"]);
        Assert.Equal(Strings.Tray_Ended_Several, title);
        Assert.Contains("MariaDB", text, StringComparison.Ordinal);

        var (longTitle, longText) = TrayIconService.Describe([.. Enumerable.Repeat(new string('x', 90), 9)]);
        Assert.True(longTitle.Length <= 63 && longText.Length <= 255 && TrayIconService.Describe([new string('x', 90)]).Title.Length <= 63);
    });

    // ----- the page and the settings, which say the same ------------------------------------

    [Fact]
    public async Task A_project_is_opened_in_the_chosen_editor_and_without_one_there_is_no_button()
    {
        var project = Add("shop", 1);
        var page = Page();
        await page.LoadCommand.ExecuteAsync(null);
        Assert.Equal(Strings.Format(nameof(Strings.Projects_OpenEditor_In), "Editor One"), page.EditorText);

        page.OpenEditorCommand.Execute(page.Projects[0]);
        Assert.Equal(("Editor One", project.Location), (_editors.With, _editors.Opened[^1]));
        Assert.Equal(project.Id.Value, _settings.Current.LatestProjects[0]);

        // Chosen, and later removed from the computer.
        _settings.Current = _settings.Current with { Editor = "two" };
        page.OpenEditorCommand.Execute(page.Projects[0]);
        Assert.Equal("Editor Two", _editors.With);
        _editors.Found.RemoveAt(1);
        await page.LoadCommand.ExecuteAsync(null);
        Assert.Contains("Editor One", page.EditorText, StringComparison.Ordinal);

        _editors.Refuses = true;
        page.OpenEditorCommand.Execute(page.Projects[0]);
        Assert.NotEmpty(page.Projects[0].Failure);

        _editors.Found.Clear();
        await page.LoadCommand.ExecuteAsync(null);
        Assert.False(page.HasEditor);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_icon_opens_a_projects_page_and_starts_it_there_only_when_that_is_wanted(bool start)
    {
        var project = Add("shop", 1);
        await _projects.AssignEnvironmentAsync(project.Id, EnvironmentId.New());
        var page = Page();

        // The page is only just being opened, and has not read anything yet.
        page.OpenWhenListed(project.Id, start);
        await page.LoadCommand.ExecuteAsync(null);
        await (page.StartCommand.ExecutionTask ?? Task.CompletedTask);

        Assert.Equal((project.Id, start), (page.Selected?.Id, page.Selected?.IsRunning));
        await page.LoadCommand.ExecuteAsync(null);
        Assert.Equal(start ? 1 : 0, _projects.Operations.Count);
    }

    [Fact]
    public async Task Settings_keep_the_choice_of_an_editor_and_of_what_closing_does()
    {
        var editor = new ProjectEditor(_editors, _settings);
        SettingsViewModel Settings() => new(
            _settings, new FakeLocalHttps(), new FakeSiteNames(), new FakeDialogService(), TestAppPaths.At(@"C:\DevServer"), editor: editor);

        var settings = Settings();
        await settings.LookingForEditors;
        Assert.Equal((false, true, "one"), (settings.KeepsInTray, settings.HasEditorChoice, settings.ChosenEditor?.Id));

        // Looking at the page decides nothing.
        Assert.Null(_settings.Current.Editor);

        settings.ChosenEditor = settings.Editors[1];
        await settings.Applying;
        settings.KeepsInTray = true;
        await settings.Applying;
        Assert.Equal(("two", true), (_settings.Current.Editor, _settings.Current.KeepInTray));

        var again = Settings();
        await again.LookingForEditors;
        Assert.Equal((true, "two"), (again.KeepsInTray, again.ChosenEditor?.Id));

        _editors.Found.RemoveAt(0);
        var one = Settings();
        await one.LookingForEditors;
        Assert.False(one.HasEditorChoice);
    }

    [Fact]
    public async Task A_server_that_ended_by_itself_says_why_until_it_runs_again()
    {
        var fixes = new FakeFixes { Explanation = new ServiceFailure { Name = "nginx 1.31", Said = "host not found", Log = "a.log" } };
        fixes.Fixable.Add(ProblemCodes.ServiceTerminatedUnexpectedly);
        var record = FakeVersionManager.Record(PackageId.TryCreate("nginx", out var id) ? id.Value : default, "1.31");
        var row = new ServiceListItem(new ServiceSubject { Installation = record, ConfigurationValues = new Dictionary<string, string>() }, "nginx");
        var services = new FakeServiceOperations().Declaring(record, ServiceRunState.Stopped, terminatedUnexpectedly: true);

        row.Apply(await services.StatusAsync(row.Subject));
        await row.OfferAsync(fixes);
        await row.OfferAsync(fixes);
        Assert.Contains("host not found", row.Failure, StringComparison.Ordinal);
        Assert.DoesNotContain("did not start", row.Failure, StringComparison.Ordinal);
        Assert.Equal(1, fixes.Explained);
        Assert.NotNull(row.Fix);
        Assert.NotNull(row.Explanation);

        services.Declaring(record, ServiceRunState.Running);
        row.Apply(await services.StatusAsync(row.Subject));
        await row.OfferAsync(fixes);
        Assert.Equal((string.Empty, null, null), (row.Failure, row.Fix, row.Explanation));
    }

    private ProjectsViewModel Page() => ProjectsViewModelTests.Screen(
        _projects, sites: _sites, editor: new ProjectEditor(_editors, _settings), latest: new LatestProjects(_settings));

    [Fact]
    public void A_window_that_went_behind_the_icon_comes_back() => WindowThread.Run(() =>
    {
        // Where nobody sees it, and without the taskbar.
        var window = new Window
        {
            WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = -20000, Width = 200, Height = 100, ShowInTaskbar = false, ShowActivated = false,
        };
        window.Show();
        window.Hide();
        TrayIconService.ShowWindow(window);
        Assert.True(window.IsVisible);
        window.Close();
    });

    private TrayIconService Icon(ProjectEditor editor) => new(
        new Healthy(), Dispatcher.CurrentDispatcher, NullLogger<TrayIconService>.Instance, null, Latest(), editor, _dialogs) { Shown = () => null };

    private static void Press(MenuItem project, int entry) =>
        project.Items.OfType<MenuItem>().ElementAt(entry).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));

    internal sealed class Editors : IEditors
    {
        public List<Editor> Found { get; } = [new Editor("one", "Editor One", @"C:\one.exe"), new Editor("two", "Editor Two", @"C:\two.exe")];

        public List<string> Opened { get; } = [];

        public string? With { get; private set; }

        public bool Refuses { get; set; }

        public Task<IReadOnlyList<Editor>> FindAsync(CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<Editor>>([.. Found]);

        public bool Open(Editor editor, string folder)
        {
            With = editor.Name;
            Opened.Add(folder);
            return !Refuses;
        }
    }

    private sealed class Preparation : IProjectPreparation
    {
        public void Forget()
        {
        }

        public Task<OperationResult> MakeTablesAsync(
            ProjectId projectId, IProgress<BlueprintProgress>? progress = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public IReadOnlyList<ProjectNeed> Needs { get; set; } = [];

        public Task<ProjectReadiness> LookAsync(ProjectId projectId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new ProjectReadiness { IsKnown = true, Needs = Needs });

        public Task<IReadOnlyList<WantedPackage>> PackagesAsync(ProjectId projectId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<OperationResult<BlueprintOutcome>> PrepareAsync(
            ProjectId projectId, IProgress<BlueprintProgress>? progress = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class Healthy : IServiceHealthWatcher
    {
        public event EventHandler<ServiceHealthSnapshot>? HealthChanged
        {
            add { }
            remove { }
        }

        public event EventHandler<IReadOnlyList<string>>? Ended
        {
            add { }
            remove { }
        }

        public ServiceHealthSnapshot Current => ServiceHealthSnapshot.Healthy;

        public void Start()
        {
        }

        public void Dispose()
        {
        }
    }
}
