using DevServer.App.Presentation;
using DevServer.App.Resources;
using DevServer.App.ViewModels;
using DevServer.Core.Abstractions;
using DevServer.Core.Capabilities;
using DevServer.Core.Configuration;
using DevServer.Core.Domain;
using DevServer.Core.Modules.PackageManager;
using DevServer.Core.Modules.ServiceManager;
using DevServer.Core.Results;
using DevServer.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DevServer.Tests.Presentation;

/// <summary>Home: the sentence at its top is what the servers and the projects say, and every figure leads somewhere.</summary>
public sealed class HomeViewModelTests
{
    private static readonly InstallationRecord Web = FakeVersionManager.Record(Id("nginx"), "1.31.3");
    private static readonly InstallationRecord Store = FakeVersionManager.Record(Id("mysql"), "8.4.11");

    private readonly FakeProjectOperations _projects = new();
    private readonly FakeNavigationService _navigation = new();
    private readonly FakeServiceUses _uses = new();
    private readonly FakeDatabases _databases = new();
    private readonly FakeDatabaseBackups _backups = new();
    private readonly FakeApplicationSettingsService _settings = new();
    private readonly FakeDialogService _dialogs = new();
    private readonly Usage _usage = new();
    private IReadOnlyDictionary<PackageId, UpdateAvailability> _updates = new Dictionary<PackageId, UpdateAvailability>();

    private static PackageId Id(string value) => PackageId.TryCreate(value, out var id) ? id.Value : throw new ArgumentException(value);

    private HomeViewModel Home(FakeServiceOperations services, params InstallationRecord[] installed)
    {
        var catalog = new FakePackageIndexSource { Packages = [ServersViewModelTests.Summary("nginx", "nginx"), ServersViewModelTests.Summary("mysql", "MySQL")] };
        var versions = new FakeVersionManager
        {
            Installed = installed.GroupBy(record => record.PackageId).ToDictionary(group => group.Key, IReadOnlyList<InstallationRecord> (group) => [.. group]),
        };
        var servers = ServersViewModelTests.Screen(catalog, versions, services, _navigation, uses: _uses, dialogs: _dialogs);
        var updates = installed.Select(record => record.PackageId).Distinct()
            .ToDictionary(id => id, id => _updates.GetValueOrDefault(id) ?? ServersViewModelTests.NoUpdate(id.Value));

        return new HomeViewModel(
            ProjectsViewModelTests.Screen(_projects, dialogs: _dialogs, navigation: _navigation, running: servers),
            LiveWorks.Quiet(), _navigation, new InstalledServices(catalog, versions, new FakePackageConfigurationStore()),
            new FakePackageOperations { Updates = updates }, _databases, _backups, _usage, _settings, _dialogs, new TestClock(),
            NullLogger<HomeViewModel>.Instance);
    }

    private static async Task ShowAsync(HomeViewModel home)
    {
        home.Attach();
        await home.ProjectList.LoadCommand.ExecutionTask!;
        await home.Servers.LoadCommand.ExecutionTask!;
        await home.ReadingFacts;
        home.ShowState();
    }

    private static FakeServiceOperations Running(params InstallationRecord[] records)
    {
        var services = new FakeServiceOperations { Startable = true };

        foreach (var record in records)
        {
            services.Declaring(record, ServiceRunState.Running);
        }

        return services;
    }

    [Fact]
    public async Task With_nothing_here_it_is_the_ways_to_begin()
    {
        var home = Home(new FakeServiceOperations());
        Assert.Equal((HomeState.Unknown, false), (home.State, home.IsNew));

        await ShowAsync(home);

        Assert.Equal((HomeState.Resting, Strings.Home_State_New, true), (home.State, home.Headline, home.IsNew));
        Assert.False(home.HasServers || home.HasProjects || home.HasFacts);
    }

    [Fact]
    public async Task It_says_how_many_run_and_that_stopping_all_of_them_is_no_trouble()
    {
        _projects.With(ProjectsViewModelTests.SampleProject());
        _databases.Add(Store.PackageId, Store.Version, running: true);
        var home = Home(Running(Web, Store), Web, Store);
        await ShowAsync(home);

        Assert.Equal((HomeState.Good, Strings.Home_State_Good), (home.State, home.Headline));
        Assert.Equal(Strings.Format(nameof(Strings.Home_State_Good_Note), 2, 2, 0, 1), home.HeadlineNote);

        await home.Servers.StopAllCommand.ExecuteAsync(null);

        Assert.Equal((HomeState.Resting, Strings.Home_State_Resting), (home.State, home.Headline));
        Assert.Contains("nginx 1.31.3", home.HeadlineNote, StringComparison.Ordinal);

        await home.Servers.StartAgainCommand.ExecuteAsync(null);

        Assert.Equal(HomeState.Good, home.State);
    }

    [Fact]
    public async Task What_is_wrong_goes_before_what_runs_and_is_named()
    {
        _projects.With(ProjectsViewModelTests.SampleProject("shop"));
        var services = Running(Web);
        services.Declaring(Store, ServiceRunState.Stopped, terminatedUnexpectedly: true);
        var home = Home(services, Web, Store);
        await ShowAsync(home);

        Assert.Equal((HomeState.Attention, Strings.Home_State_Attention), (home.State, home.Headline));
        Assert.Contains("MySQL 8.4.11", home.HeadlineNote, StringComparison.Ordinal);

        // One thing alone is said with its reason. Of several there is room for the names.
        Assert.EndsWith(Strings.Home_Services_Terminated, home.HeadlineNote, StringComparison.Ordinal);
        Assert.DoesNotContain("nginx", home.HeadlineNote, StringComparison.Ordinal);

        home.ProjectList.Projects[0].IsSiteWrong = true;
        home.ShowState();

        Assert.EndsWith(", shop", home.HeadlineNote, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_figures_say_what_is_newer_what_is_saved_and_how_much_there_is()
    {
        _updates = new Dictionary<PackageId, UpdateAvailability>
        {
            [Store.PackageId] = ServersViewModelTests.NoUpdate("mysql") with { Reason = UpdateAvailabilityReason.UpdateAvailable, SelectedVersion = "8.4.13" },
        };
        _databases.Add(Store.PackageId, Store.Version, running: true, "shop");
        _settings.Current = new ApplicationSettings { BackupSchedule = BackupSchedule.Off };
        _usage.Now = new DiskUsage(OperationResult<long>.Success(3L << 30), OperationResult<long>.Success(1L << 30), default);
        var home = Home(Running(Web, Store), Web, Store);
        await ShowAsync(home);

        Assert.Equal(
            [
                new HomeFact(Strings.Home_Fact_Updates, Strings.Format(nameof(Strings.Home_Fact_Updates_Some), 1), "MySQL", typeof(PackagesViewModel)),
                new HomeFact(Strings.Home_Fact_Backup, Strings.Home_Fact_Backup_None, Strings.Home_Fact_Backup_Off, typeof(DatabasesViewModel)),
                new HomeFact(
                    Strings.Home_Fact_Storage, SizeText.Of(4L << 30), Strings.Format(nameof(Strings.Home_Fact_Storage_Note), SizeText.Of(1L << 30)), typeof(SettingsViewModel)),
            ],
            home.Facts);

        home.OpenFactCommand.Execute(home.Facts[1]);
        Assert.Equal([typeof(DatabasesViewModel)], _navigation.Destinations);
    }

    [Fact]
    public async Task Whoever_leaves_stops_the_measuring()
    {
        _usage.IsSlow = true;
        var home = Home(Running(Web), Web);
        home.Attach();
        await _usage.Asked.Task;

        home.Detach();

        await home.ReadingFacts.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(_usage.WasStopped);
    }

    [Fact]
    public async Task The_running_projects_come_first_no_more_than_five_and_stay_where_they_are()
    {
        var all = Enumerable.Range(1, 7).Select(number => ProjectsViewModelTests.SampleProject($"p{number}")).ToArray();
        Array.ForEach(all, project => _projects.With(project));
        _projects.Elsewhere(all[6].Id, running: true);
        var home = Home(Running(Web), Web);
        await ShowAsync(home);

        Assert.Equal(["p7", "p1", "p2", "p3", "p4"], home.Projects.Select(project => project.Name));
        Assert.Equal(Strings.Format(nameof(Strings.Home_Projects_AllCount), 7), home.AllProjectsText);

        await home.ProjectList.StartCommand.ExecuteAsync(home.Projects[3]);
        home.ShowState();

        Assert.Equal(["p7", "p1", "p2", "p3", "p4"], home.Projects.Select(project => project.Name));
    }

    [Fact]
    public async Task A_card_and_the_ways_to_begin_lead_to_the_projects_page()
    {
        _projects.With(ProjectsViewModelTests.SampleProject());
        var home = Home(Running(Web), Web);
        await ShowAsync(home);

        home.ProjectList.OpenCommand.Execute(home.Projects[0]);
        home.ShowNewCommand.Execute(null);
        home.ShowImportCommand.Execute(null);

        // Asked for in Windows' own window and closed there: nobody is led anywhere.
        home.OpenFolderCommand.Execute(null);

        Assert.Equal(Enumerable.Repeat(typeof(ProjectsViewModel), 3), _navigation.Destinations);
    }

    private sealed class Usage : IKeptDiskUsage
    {
        public DiskUsage? Now { get; set; }

        public bool IsSlow { get; set; }

        public bool WasStopped { get; private set; }

        public TaskCompletionSource Asked { get; } = new();

        public DiskUsage? Last => null;

        public bool IsCurrent => false;

        public async Task<DiskUsage?> RefreshAsync(CancellationToken cancellationToken = default)
        {
            Asked.TrySetResult();

            if (IsSlow)
            {
                try
                {
                    await Task.Delay(Timeout.Infinite, cancellationToken);
                }
                catch (OperationCanceledException)
                {
                    WasStopped = true;
                    return null;
                }
            }

            return Now;
        }

        public void Forget()
        {
        }
    }
}
