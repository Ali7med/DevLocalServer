using DevServer.App.Presentation;
using DevServer.App.Resources;
using DevServer.App.ViewModels;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.EnvironmentManager;
using DevServer.Tests.Support;
using Xunit;

namespace DevServer.Tests.Presentation;

/// <summary>Active services: one card for each application, with all its versions (CR-82, CR-83).</summary>
public sealed class ServerGroupsTests
{
    private static readonly InstallationRecord Web = Record("nginx", "1.31");
    private static readonly InstallationRecord Php86 = Record("php", "8.6.1");
    private static readonly InstallationRecord Php85 = Record("php", "8.5.14");
    private static readonly InstallationRecord Php85Older = Record("php", "8.5.9");
    private static readonly InstallationRecord Store = Record("mysql", "8.4");

    private readonly FakeServiceOperations _services = new() { Startable = true };
    private readonly FakeServiceUses _uses = new();
    private readonly FakeWebTools _tools = new();
    private readonly FakeDialogService _dialogs = new();

    private static PackageId Id(string value) => PackageId.TryCreate(value, out var id) ? id.Value : default;

    private static InstallationRecord Record(string package, string version) => FakeVersionManager.Record(Id(package), version);

    private async Task<ServersViewModel> OpenAsync(params InstallationRecord[] running)
    {
        foreach (var record in new[] { Store, Web, Php86, Php85, Php85Older })
        {
            _services.Declaring(record, running.Contains(record) ? ServiceRunState.Running : ServiceRunState.Stopped);
        }

        var screen = ServersViewModelTests.Screen(
            catalog: new FakePackageIndexSource
            {
                Packages = [ServersViewModelTests.Summary("mysql", "MySQL"), ServersViewModelTests.Summary("nginx", "nginx"), ServersViewModelTests.Summary("php", "PHP")],
            },
            versions: new FakeVersionManager
            {
                Installed = new Dictionary<PackageId, IReadOnlyList<InstallationRecord>>
                {
                    [Id("mysql")] = [Store], [Id("nginx")] = [Web], [Id("php")] = [Php86, Php85, Php85Older],
                },
            },
            services: _services, uses: _uses, tools: _tools, dialogs: _dialogs);

        await screen.LoadCommand.ExecuteAsync(null);
        return screen;
    }

    /// <summary>The page in one line for each card: what runs, then what can be started.</summary>
    private static string[] Cards(ServersViewModel screen) =>
        [.. screen.ServiceGroups.Select(group =>
            $"{group.Name}: {string.Join(' ', group.Active.Select(row => row.Version))} | {string.Join(' ', group.Resting.Select(row => row.Version))}")];

    private static HomeServiceItem Row(ServersViewModel screen, InstallationRecord record) =>
        screen.Services.Single(row => row.Version == record.Version && row.Subject.Installation.PackageId == record.PackageId);

    [Fact]
    public async Task Every_application_is_one_card_and_those_that_run_come_first()
    {
        var screen = await OpenAsync(Web, Php86);

        Assert.Equal(["nginx: 1.31 | ", "PHP: 8.6.1 | 8.5.14 8.5.9", "MySQL:  | 8.4"], Cards(screen));
        Assert.Equal([true, true, false], screen.ServiceGroups.Select(group => group.HasActive));
        Assert.Equal(["", Strings.Format(nameof(Strings.Home_Services_Versions), 3), ""], screen.ServiceGroups.Select(group => group.VersionsText));
        Assert.Equal(Strings.Format(nameof(Strings.Home_Services_Running), 2), screen.RunningText);
        Assert.Empty(screen.RestingNotice);
    }

    [Fact]
    public async Task A_version_is_started_from_its_button_and_becomes_one_again_when_it_is_stopped()
    {
        var screen = await OpenAsync(Php86);
        var cards = screen.ServiceGroups.ToArray();

        await screen.StartServiceCommand.ExecuteAsync(Row(screen, Php85));
        await screen.StartServiceCommand.ExecuteAsync(Row(screen, Store));

        // Two versions of one application at once, and no card has moved.
        Assert.Equal(["PHP: 8.6.1 8.5.14 | 8.5.9", "MySQL: 8.4 | ", "nginx:  | 1.31"], Cards(screen));
        Assert.Equal(cards, screen.ServiceGroups);

        await screen.StopServiceCommand.ExecuteAsync(Row(screen, Php86));
        Assert.Equal("PHP: 8.5.14 | 8.6.1 8.5.9", Cards(screen)[0]);
    }

    [Fact]
    public async Task One_that_crashed_or_would_not_start_stays_a_line_with_its_reason()
    {
        var screen = await OpenAsync(Php86);

        _services.Unstartable.Add("php");
        await screen.StartServiceCommand.ExecuteAsync(Row(screen, Php85));
        _services.Declaring(Php86, ServiceRunState.Stopped, terminatedUnexpectedly: true);
        await screen.LookAgainAsync();

        Assert.Equal("PHP: 8.6.1 8.5.14 | 8.5.9", Cards(screen)[0]);
        Assert.Equal(ServiceIndicator.Terminated, screen.ServiceGroups[0].Active[0].Indicator);
        Assert.NotEmpty(screen.ServiceGroups[0].Active[1].Failure);
    }

    [Fact]
    public async Task What_was_stopped_is_started_again_together()
    {
        var screen = await OpenAsync(Web, Php86);
        Assert.False(screen.StartAgainCommand.CanExecute(null));

        await screen.StopServiceCommand.ExecuteAsync(Row(screen, Web));
        await screen.StopAllCommand.ExecuteAsync(null);

        Assert.All(screen.ServiceGroups, group => Assert.False(group.HasActive));
        Assert.Equal(Strings.Format(nameof(Strings.Home_Services_Last), "nginx 1.31, PHP 8.6.1"), screen.RestingNotice);

        await screen.StartAgainCommand.ExecuteAsync(null);

        Assert.Equal(["nginx 1.31", "php 8.6.1"], _services.Starts.Select(start => $"{start.Subject.Installation.PackageId.Value} {start.Subject.Installation.Version}"));
        Assert.Equal(["nginx: 1.31 | ", "PHP: 8.6.1 | 8.5.14 8.5.9", "MySQL:  | 8.4"], Cards(screen));
        Assert.False(screen.HasLastSet);
    }

    [Fact]
    public async Task A_project_that_runs_again_by_what_a_button_started_says_so_at_once()
    {
        var operations = new FakeProjectOperations();
        var shop = ProjectsViewModelTests.SampleProject("shop");
        operations.With(shop);
        await operations.AssignEnvironmentAsync(shop.Id, EnvironmentId.New());
        var projects = ProjectsViewModelTests.Screen(operations);
        await projects.LoadCommand.ExecuteAsync(null);

        // The web server runs, and the PHP it needs is started by the button beside it.
        var fixes = new FakeFixes { Applying = () => operations.StartAsync(shop.Id).GetAwaiter().GetResult() };
        _services.Declaring(Web, ServiceRunState.Running);
        var screen = ServersViewModelTests.Screen(
            catalog: new FakePackageIndexSource { Packages = [ServersViewModelTests.Summary("nginx", "nginx")] },
            versions: new FakeVersionManager { Installed = new Dictionary<PackageId, IReadOnlyList<InstallationRecord>> { [Id("nginx")] = [Web] } },
            services: _services, fixes: fixes);
        screen.StandBeside(projects);
        await screen.LoadCommand.ExecuteAsync(null);
        screen.Services[0].Fix = FakeFixes.Item;

        await screen.FixCommand.ExecuteAsync(screen.Services[0]);

        Assert.Equal((1, true), (fixes.Applied, projects.Projects[0].IsRunning));
    }

    [Fact]
    public async Task After_the_computer_was_turned_off_the_last_set_is_offered()
    {
        _uses.Last = [ServiceName.Derive(Store.PackageId, Store.Version).Value, "DevServer_gone_1-0"];

        var screen = await OpenAsync();

        Assert.True(screen.StartAgainCommand.CanExecute(null));
        Assert.Equal(Strings.Format(nameof(Strings.Home_Services_Last), "MySQL 8.4"), screen.RestingNotice);
    }

    [Fact]
    public async Task The_first_time_every_application_is_there_to_choose_from()
    {
        var screen = await OpenAsync();

        Assert.False(screen.HasLastSet);
        Assert.Equal(Strings.Home_Services_NoneRunning, screen.RestingNotice);
        Assert.Equal(["MySQL:  | 8.4", "nginx:  | 1.31", "PHP:  | 8.6.1 8.5.14 8.5.9"], Cards(screen));
    }

    [Fact]
    public async Task Each_version_says_which_projects_it_is_for()
    {
        _uses.Uses.AddRange(new[] { "blog", "notes", "shop", "store", "wiki" }.Select(name => (new SuppliedPackage { PackageId = Id("nginx"), Version = "1.31" }, name)));
        _uses.Uses.Add((new SuppliedPackage { PackageId = Id("php"), Version = "8.5.14" }, "old shop"));

        var screen = await OpenAsync(Web);

        Assert.Equal(
            Strings.Format(nameof(Strings.Home_Services_UsedBy), Strings.Format(nameof(Strings.Home_Services_NamesMore), "blog, notes, shop", 2)),
            Row(screen, Web).UsedBy);
        Assert.Equal(Strings.Format(nameof(Strings.Home_Services_NamesMore), "blog", 4), Row(screen, Web).RestingNote);

        // For somebody, for nobody, and for nobody with a newer one of its line beside it.
        Assert.Equal("old shop", Row(screen, Php85).RestingNote);
        Assert.Equal(Strings.Home_Services_Unused, Row(screen, Php86).RestingNote);
        Assert.Equal(Strings.Home_Services_Older, Row(screen, Php85Older).RestingNote);
        Assert.StartsWith(Strings.Format(nameof(Strings.Home_Services_Start), "PHP", "8.5.14"), Row(screen, Php85).StartText, StringComparison.Ordinal);
        Assert.Contains("old shop", Row(screen, Php85).StartText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Without_projects_nobody_is_told_that_a_version_is_unused()
    {
        var screen = await OpenAsync(Web);

        Assert.Empty(Row(screen, Php86).RestingNote);
        Assert.Equal(Strings.Home_Services_Older, Row(screen, Php85Older).RestingNote);
    }

    [Fact]
    public async Task What_changes_elsewhere_is_seen_and_a_look_without_news_moves_nothing()
    {
        var screen = await OpenAsync(Php86);
        var php = screen.ServiceGroups[0];
        var row = php.Active[0];
        var moves = 0;
        php.Active.CollectionChanged += (_, _) => moves++;

        await screen.LookAgainAsync();
        Assert.Equal(0, moves);

        _services.Declaring(Php85, ServiceRunState.Running);
        await screen.LookAgainAsync();

        Assert.Equal("PHP: 8.6.1 8.5.14 | 8.5.9", Cards(screen)[0]);
        Assert.Same(row, php.Active[0]);
        Assert.Equal(1, moves);
    }

    [Fact]
    public async Task A_database_is_opened_from_its_row()
    {
        _tools.Installed[Id("mysql")] = [new WebTool(Id("phpmyadmin"), "phpMyAdmin")];
        var screen = await OpenAsync(Store);

        var link = Assert.Single(Row(screen, Store).Tools);
        await screen.OpenToolCommand.ExecuteAsync(link);

        Assert.Equal("8.4", Assert.Single(_tools.Opened).Database!.Installation.Version);
        Assert.Single(_dialogs.OpenedPages);
    }
}
