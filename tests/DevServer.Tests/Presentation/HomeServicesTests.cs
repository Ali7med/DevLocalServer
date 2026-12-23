using DevServer.App.Presentation;
using DevServer.App.Resources;
using DevServer.App.ViewModels;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.EnvironmentManager;
using DevServer.Tests.Support;
using Xunit;

namespace DevServer.Tests.Presentation;

/// <summary>Active services: what is going on, apart from what is merely installed (CR-82).</summary>
public sealed class HomeServicesTests
{
    private static readonly InstallationRecord Web = Record("nginx", "1.31");
    private static readonly InstallationRecord Php86 = Record("php", "8.6");
    private static readonly InstallationRecord Php85 = Record("php", "8.5");
    private static readonly InstallationRecord Store = Record("mysql", "8.4");

    private readonly FakeServiceOperations _services = new() { Startable = true };
    private readonly FakeServiceUses _uses = new();
    private readonly FakeWebTools _tools = new();
    private readonly FakeDialogService _dialogs = new();

    private static PackageId Id(string value) => PackageId.TryCreate(value, out var id) ? id.Value : default;

    private static InstallationRecord Record(string package, string version) => FakeVersionManager.Record(Id(package), version);

    private async Task<HomeViewModel> OpenAsync(params InstallationRecord[] running)
    {
        foreach (var record in new[] { Store, Web, Php86, Php85 })
        {
            _services.Declaring(record, running.Contains(record) ? ServiceRunState.Running : ServiceRunState.Stopped);
        }

        var screen = HomeViewModelTests.Screen(
            catalog: new FakePackageIndexSource
            {
                Packages = [HomeViewModelTests.Summary("mysql", "MySQL"), HomeViewModelTests.Summary("nginx", "nginx"), HomeViewModelTests.Summary("php", "PHP")],
            },
            versions: new FakeVersionManager
            {
                Installed = new Dictionary<PackageId, IReadOnlyList<InstallationRecord>>
                {
                    [Id("mysql")] = [Store], [Id("nginx")] = [Web], [Id("php")] = [Php86, Php85],
                },
            },
            packages: new FakePackageOperations
            {
                Updates = new[] { "mysql", "nginx", "php" }.ToDictionary(Id, HomeViewModelTests.NoUpdate),
            },
            services: _services, uses: _uses, tools: _tools, dialogs: _dialogs);

        await screen.LoadCommand.ExecuteAsync(null);
        return screen;
    }

    private static string[] Names(IEnumerable<HomeServiceItem> rows) => [.. rows.Select(row => $"{row.PackageName} {row.Version}")];

    [Fact]
    public async Task Only_what_runs_is_listed_and_the_rest_is_one_press_away()
    {
        var screen = await OpenAsync(Web, Php86);

        Assert.Equal(["nginx 1.31", "PHP 8.6"], Names(screen.ActiveServices));
        Assert.Equal(["MySQL 8.4", "PHP 8.5"], Names(screen.RestingServices));
        Assert.False(screen.IsRestingOpen);
        Assert.Equal(Strings.Format(nameof(Strings.Home_Services_Running), 2), screen.RunningText);
        Assert.Empty(screen.RestingNotice);

        screen.ToggleRestingCommand.Execute(null);
        Assert.True(screen.IsRestingOpen);
    }

    [Fact]
    public async Task A_row_that_was_pressed_stays_and_one_that_crashed_is_never_hidden()
    {
        var screen = await OpenAsync(Web, Php86);
        await screen.StopServiceCommand.ExecuteAsync(screen.ActiveServices[0]);

        Assert.Equal(["nginx 1.31", "PHP 8.6"], Names(screen.ActiveServices));
        Assert.False(screen.ActiveServices[0].IsRunning);

        _services.Declaring(Php86, ServiceRunState.Stopped, terminatedUnexpectedly: true);
        await screen.LookAgainAsync();

        Assert.Equal(ServiceIndicator.Terminated, screen.ActiveServices[1].Indicator);

        // Read again, the one that was only stopped is one of those that rest.
        await screen.LoadCommand.ExecuteAsync(null);
        Assert.Equal(["PHP 8.6"], Names(screen.ActiveServices));
    }

    [Fact]
    public async Task What_was_stopped_is_started_again_together()
    {
        var screen = await OpenAsync(Web, Php86);
        Assert.False(screen.StartAgainCommand.CanExecute(null));

        await screen.StopServiceCommand.ExecuteAsync(screen.ActiveServices[0]);
        await screen.StopAllCommand.ExecuteAsync(null);

        Assert.Empty(screen.ActiveServices);
        Assert.Equal(Strings.Format(nameof(Strings.Home_Services_Last), "nginx 1.31, PHP 8.6"), screen.RestingNotice);

        await screen.StartAgainCommand.ExecuteAsync(null);

        Assert.Equal(["nginx 1.31", "PHP 8.6"], _services.Starts.Select(start => $"{start.Subject.Installation.PackageId.Value} {start.Subject.Installation.Version}".Replace("php", "PHP")));
        Assert.Equal(["nginx 1.31", "PHP 8.6"], Names(screen.ActiveServices.Where(row => row.IsRunning)));
        Assert.False(screen.HasLastSet);
    }

    [Fact]
    public async Task After_the_computer_was_turned_off_the_last_set_is_offered()
    {
        _uses.Last = [ServiceName.Derive(Store.PackageId, Store.Version).Value, "DevServer_gone_1-0"];

        var screen = await OpenAsync();

        Assert.True(screen.StartAgainCommand.CanExecute(null));
        Assert.Equal(Strings.Format(nameof(Strings.Home_Services_Last), "MySQL 8.4"), screen.RestingNotice);
        Assert.False(screen.IsRestingOpen);
    }

    [Fact]
    public async Task The_first_time_everything_is_shown_to_choose_from()
    {
        var screen = await OpenAsync();

        Assert.False(screen.HasLastSet);
        Assert.True(screen.IsRestingOpen);
        Assert.Equal(Strings.Home_Services_NoneRunning, screen.RestingNotice);
        Assert.Equal(4, screen.RestingServices.Count);
    }

    [Fact]
    public async Task Each_row_says_which_projects_it_is_for()
    {
        _uses.Uses.AddRange(new[] { "blog", "notes", "shop", "store", "wiki" }.Select(name => (new SuppliedPackage { PackageId = Id("nginx"), Version = "1.31" }, name)));
        _uses.Uses.Add((new SuppliedPackage { PackageId = Id("php"), Version = "8.6" }, "shop"));

        var screen = await OpenAsync(Web, Php86, Store);

        Assert.Equal(
            ["", Strings.Format(nameof(Strings.Home_Services_UsedByMore), "blog, notes, shop", 2), Strings.Format(nameof(Strings.Home_Services_UsedBy), "shop")],
            screen.ActiveServices.Select(row => row.UsedBy));
        Assert.Equal(Strings.Home_Services_Unused, Assert.Single(screen.RestingServices).UsedBy);
    }

    [Fact]
    public async Task What_changes_elsewhere_is_seen_and_a_look_without_news_moves_nothing()
    {
        var screen = await OpenAsync(Web);
        var row = screen.ActiveServices[0];
        var moves = 0;
        screen.ActiveServices.CollectionChanged += (_, _) => moves++;

        await screen.LookAgainAsync();
        Assert.Equal(0, moves);

        _services.Declaring(Store, ServiceRunState.Running);
        await screen.LookAgainAsync();

        Assert.Equal(["MySQL 8.4", "nginx 1.31"], Names(screen.ActiveServices));
        Assert.Same(row, screen.ActiveServices[1]);
        Assert.Equal(1, moves);
        Assert.True(screen.StopAllCommand.CanExecute(null));
    }

    [Fact]
    public async Task A_database_is_opened_from_its_row()
    {
        _tools.Installed[Id("mysql")] = [new WebTool(Id("phpmyadmin"), "phpMyAdmin")];
        var screen = await OpenAsync(Store);

        var link = Assert.Single(screen.ActiveServices[0].Tools);
        await screen.OpenToolCommand.ExecuteAsync(link);

        Assert.Equal("8.4", Assert.Single(_tools.Opened).Database!.Installation.Version);
        Assert.Single(_dialogs.OpenedPages);
    }
}
