using DevServer.App.Presentation;
using DevServer.App.Resources;
using DevServer.App.Startup;
using DevServer.App.Services;
using DevServer.App.ViewModels;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.PackageManager;
using DevServer.Core.Results;
using DevServer.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DevServer.Tests.Presentation;

/// <summary>
/// The overview — the screen a user opens first, and the last one built.
/// </summary>
/// <remarks>
/// <para>
/// ViewModel-level and window-free, like every other screen test here: `14` §7.2 rule 5
/// keeps user-interface types out of a ViewModel precisely so that what a screen decides
/// can be tested without a dispatcher.
/// </para>
/// <para>
/// <b>What is asserted is the set of claims this screen is allowed to make</b>, not the
/// layout. Several of them look identical on screen and mean opposite things: a service
/// that is stopped versus one this application never managed to question; a version that is
/// installed versus the version the shell actually runs; "you are up to date" versus "a
/// newer version exists that this build refuses to install unverified"; and a directory
/// whose size is unknown versus one whose size is zero.
/// </para>
/// </remarks>
public sealed class HomeViewModelTests
{
    private static PackageId Id(string value)
    {
        Assert.True(PackageId.TryCreate(value, out var id));
        return id.Value;
    }

    internal static PackageSummary Summary(
        string packageId,
        string name,
        PackageType type = PackageType.DatabaseServer) => new()
        {
            PackageId = Id(packageId),
            Name = name,
            Type = type,
            Revision = "1",
            Versions = [],
        };

    internal static UpdateAvailability NoUpdate(string packageId) => new()
    {
        PackageId = Id(packageId),
        Reason = UpdateAvailabilityReason.AlreadyNewest,
        Newer = [],
    };

    /// <summary>
    /// The state every shipped Package used to be in, and some still are: a newer version
    /// exists and nothing has published a digest for it.
    /// </summary>
    /// <remarks>
    /// An ordinary answer rather than a failure. `14` §12.5 makes the trust chain
    /// non-negotiable, so a catalogued Package this build will not install is a designed
    /// outcome — and the overview has to render it as a sentence rather than as an error.
    /// </remarks>
    private static UpdateAvailability Unobtainable(string packageId, string installed) => new()
    {
        PackageId = Id(packageId),
        InstalledVersion = installed,
        Reason = UpdateAvailabilityReason.NewerVersionNotObtainable,
        Newer = [],
    };

    private static UpdateAvailability Available(string packageId, string installed, string selected) => new()
    {
        PackageId = Id(packageId),
        InstalledVersion = installed,
        SelectedVersion = selected,
        Reason = UpdateAvailabilityReason.UpdateAvailable,
        Newer = [],
    };

    internal static HomeViewModel Screen(
        FakePackageIndexSource? catalog = null,
        FakeVersionManager? versions = null,
        FakePackageOperations? packages = null,
        FakeServiceOperations? services = null,
        FakeUserPathRegistry? userPath = null,
        INavigationService? navigation = null,
        StartupReport? report = null,
        FakeDiskUsageReporter? diskUsage = null,
        FakeFixes? fixes = null,
        ProjectsViewModel? projects = null,
        FakeServiceUses? uses = null,
        FakeWebTools? tools = null,
        FakeDialogService? dialogs = null,
        FakePackageConfigurationStore? configuration = null,
        LiveWork? live = null) =>
        new(
            catalog ?? new FakePackageIndexSource(),
            versions ?? new FakeVersionManager(),
            packages ?? new FakePackageOperations(),
            configuration ?? new FakePackageConfigurationStore(),
            services ?? new FakeServiceOperations(),
            userPath ?? new FakeUserPathRegistry(),
            navigation ?? new FakeNavigationService(),
            report ?? new StartupReport(),
            new OverviewPaths(),
            diskUsage ?? new FakeDiskUsageReporter(),
            fixes ?? new FakeFixes(),
            uses ?? new FakeServiceUses(),
            tools ?? new FakeWebTools(),
            dialogs ?? new FakeDialogService(),
            projects ?? ProjectsViewModelTests.Screen(new FakeProjectOperations()),
            live ?? LiveWorks.Quiet(),
            NullLogger<HomeViewModel>.Instance);

    // ----- the projects (CR-75) -------------------------------------------------------

    private static Project AProject(string name)
    {
        Assert.True(ProjectType.TryCreate("php", out var type));
        return new Project
        {
            Id = ProjectId.New(), Name = name, Location = $@"D:\{name}", Type = type.Value, Origin = ProjectOrigin.Registered, RegisteredAt = DateTimeOffset.UnixEpoch,
        };
    }

    private static (FakeProjectOperations Operations, Project[] All) Registered(int count)
    {
        var operations = new FakeProjectOperations();
        var all = Enumerable.Range(1, count).Select(number => AProject($"site{number}")).ToArray();

        foreach (var project in all)
        {
            operations.With(project);
        }

        return (operations, all);
    }

    [Fact]
    public async Task The_running_projects_come_first_and_the_rest_is_one_press_away()
    {
        var (operations, all) = Registered(7);
        await operations.StartAsync(all[6].Id);
        var navigation = new FakeNavigationService();
        var screen = Screen(navigation: navigation, projects: ProjectsViewModelTests.Screen(operations));

        await screen.LoadCommand.ExecuteAsync(null);

        Assert.Equal(["site7", "site1", "site2", "site3", "site4"], screen.Projects.Select(project => project.Name));
        Assert.Equal(Strings.Format(nameof(Strings.Home_Projects_AllCount), 7), screen.AllProjectsText);
        Assert.False(screen.NothingRegistered);

        screen.OpenProjectsCommand.Execute(null);
        Assert.Equal(typeof(ProjectsViewModel), navigation.Destinations[^1]);
    }

    [Fact]
    public async Task Starting_one_from_here_moves_no_row()
    {
        var (operations, all) = Registered(3);
        foreach (var project in all)
        {
            await operations.AssignEnvironmentAsync(project.Id, EnvironmentId.New());
        }

        var screen = Screen(projects: ProjectsViewModelTests.Screen(operations));
        await screen.LoadCommand.ExecuteAsync(null);
        var third = screen.Projects[2];

        await screen.ProjectList.StartCommand.ExecuteAsync(third);

        Assert.True(third.IsRunning);
        Assert.Equal(["site1", "site2", "site3"], screen.Projects.Select(project => project.Name));
        Assert.Same(third, screen.Projects[2]);
    }

    /// <summary>Leads to a page that is there, as the application's own does.</summary>
    private sealed class LeadsTo(ProjectsViewModel page) : INavigationService
    {
        public CommunityToolkit.Mvvm.ComponentModel.ObservableObject? Current { get; private set; }

        public event EventHandler<CommunityToolkit.Mvvm.ComponentModel.ObservableObject>? Navigated;

        public void NavigateTo(Type viewModelType)
        {
            Current = page;
            Navigated?.Invoke(this, page);
        }
    }

    [Fact]
    public async Task A_projects_name_leads_to_its_own_page()
    {
        var (operations, _) = Registered(2);
        var page = ProjectsViewModelTests.Screen(operations);
        var screen = Screen(navigation: new LeadsTo(page), projects: ProjectsViewModelTests.Screen(operations));
        await screen.LoadCommand.ExecuteAsync(null);

        screen.OpenProjectCommand.Execute(screen.Projects[1]);

        // The page is new, and reads its list only now.
        Assert.Equal(ProjectsMode.List, page.Mode);
        await page.LoadCommand.ExecuteAsync(null);
        Assert.Equal((ProjectsMode.Project, "site2"), (page.Mode, page.Selected?.Name));

        page.BackCommand.Execute(null);
        screen.OpenProjectCommand.Execute(screen.Projects[0]);
        Assert.Equal("site1", page.Selected?.Name);
    }

    [Fact]
    public async Task One_that_is_being_made_comes_first_and_appears_by_itself()
    {
        var (operations, all) = Registered(6);
        await operations.StartAsync(all[5].Id);
        var activity = new DevServer.Core.Capabilities.ProjectActivity();
        using var live = new LiveProjects(activity);
        var screen = Screen(projects: ProjectsViewModelTests.Screen(operations, live: live));
        screen.Attach();
        await screen.LoadCommand.ExecuteAsync(null);
        Assert.Equal("site6", screen.Projects[0].Name);

        var made = AProject("new");
        var job = activity.Begin(ProjectJobKind.Make, "new");
        operations.With(made);
        operations.Unfinished.Add(made.Id);
        job.Concerns(made.Id);
        await Until(() => screen.Projects[0].Name == "new");

        Assert.Equal(["new", "site6", "site1", "site2", "site3"], screen.Projects.Select(project => project.Name));
        Assert.Equal((true, false), (screen.Projects[0].IsMaking, screen.ProjectList.StartCommand.CanExecute(screen.Projects[0])));

        operations.Unfinished.Remove(made.Id);
        job.Dispose();
        await Until(() => !screen.Projects[0].IsMaking && screen.ProjectList.IsIdle);
        Assert.True(screen.ProjectList.StartCommand.CanExecute(screen.Projects.Single(project => project.Name == "new")));
        screen.Detach();
    }

    /// <summary>For what a page does without being asked, and so gives nobody to wait for.</summary>
    private static async Task Until(Func<bool> condition)
    {
        for (var i = 0; i < 500 && !condition(); i++)
        {
            await Task.Delay(10);
        }

        Assert.True(condition());
    }

    [Fact]
    public async Task Without_projects_it_says_how_to_begin()
    {
        var screen = Screen();
        Assert.False(screen.NothingRegistered);

        await screen.LoadCommand.ExecuteAsync(null);

        Assert.True(screen.NothingRegistered);
        Assert.Empty(screen.Projects);
        Assert.Equal(Strings.Home_Projects_All, screen.AllProjectsText);
    }


    // ----- what is installed -------------------------------------------------------

    [Fact]
    public async Task Only_what_is_installed_is_listed()
    {
        var installed = FakeVersionManager.Record(Id("mysql"), "8.4.0");

        var screen = Screen(
            catalog: new FakePackageIndexSource
            {
                Packages = [Summary("mysql", "MySQL"), Summary("nginx", "nginx", PackageType.WebServer)],
            },
            versions: new FakeVersionManager
            {
                Installed = new Dictionary<PackageId, IReadOnlyList<InstallationRecord>>
                {
                    [Id("mysql")] = [installed],
                },
            },
            packages: new FakePackageOperations
            {
                Updates = new Dictionary<PackageId, UpdateAvailability> { [Id("mysql")] = NoUpdate("mysql") },
            });

        await screen.LoadCommand.ExecuteAsync(null);

        // The catalog offers two and the machine has one. This screen answers "what have I
        // got", so the one that is merely on offer is the catalog's business.
        var tool = Assert.Single(screen.Tools);

        Assert.Equal("MySQL", tool.Name);
        Assert.Equal("8.4.0", tool.InstalledVersion);
        Assert.False(screen.NothingInstalled);
    }

    [Fact]
    public async Task Nothing_installed_is_established_rather_than_inferred_from_a_short_list()
    {
        var screen = Screen(
            catalog: new FakePackageIndexSource { Packages = [Summary("mysql", "MySQL")] });

        Assert.False(screen.NothingInstalled);

        await screen.LoadCommand.ExecuteAsync(null);

        // Only after a completed read. Before it, an empty list means "not read yet", and
        // the two must not be drawn the same way.
        Assert.True(screen.NothingInstalled);
        Assert.True(screen.NothingControllable);
        Assert.True(screen.HasLoaded);
        Assert.Empty(screen.StatusMessage);
    }

    [Fact]
    public async Task A_catalogued_package_this_build_refuses_to_install_is_not_an_error()
    {
        var installed = FakeVersionManager.Record(Id("apache"), "2.4.62");

        var screen = Screen(
            catalog: new FakePackageIndexSource
            {
                Packages = [Summary("apache", "Apache HTTP Server", PackageType.WebServer)],
            },
            versions: new FakeVersionManager
            {
                Installed = new Dictionary<PackageId, IReadOnlyList<InstallationRecord>>
                {
                    [Id("apache")] = [installed],
                },
            },
            packages: new FakePackageOperations
            {
                Updates = new Dictionary<PackageId, UpdateAvailability>
                {
                    [Id("apache")] = Unobtainable("apache", "2.4.62"),
                },
            });

        await screen.LoadCommand.ExecuteAsync(null);

        var tool = Assert.Single(screen.Tools);

        // Not an update, not a failure, and above all not "up to date": the four causes of
        // "no update" are four different things to tell a user, and this one says a newer
        // version exists that this build will not install unverified.
        Assert.False(tool.IsUpdateAvailable);
        Assert.Equal(PackageInstallState.Installed, tool.InstallState);
        Assert.NotEqual(PackageText.UpdateReason(UpdateAvailabilityReason.AlreadyNewest), tool.UpdateText);
        Assert.Empty(screen.Notices);
        Assert.Empty(screen.StatusMessage);
    }

    [Fact]
    public async Task An_update_that_can_be_taken_is_marked_and_named()
    {
        var installed = FakeVersionManager.Record(Id("nginx"), "1.26.2");

        var screen = Screen(
            catalog: new FakePackageIndexSource
            {
                Packages = [Summary("nginx", "nginx", PackageType.WebServer)],
            },
            versions: new FakeVersionManager
            {
                Installed = new Dictionary<PackageId, IReadOnlyList<InstallationRecord>>
                {
                    [Id("nginx")] = [installed],
                },
            },
            packages: new FakePackageOperations
            {
                Updates = new Dictionary<PackageId, UpdateAvailability>
                {
                    [Id("nginx")] = Available("nginx", "1.26.2", "1.27.3"),
                },
            });

        await screen.LoadCommand.ExecuteAsync(null);

        var tool = Assert.Single(screen.Tools);

        Assert.True(tool.IsUpdateAvailable);
        Assert.Equal(PackageInstallState.UpdateAvailable, tool.InstallState);
        Assert.Equal("1.27.3", tool.UpdateVersion);
        Assert.True(tool.HasUpdateVersion);
    }

    // ----- which version the shell resolves, and CR-32 -----------------------------

    [Fact]
    public async Task The_version_the_shell_resolves_is_shown_apart_from_the_newest_installed()
    {
        var newest = FakeVersionManager.Record(Id("php"), "8.4.1");
        var older = FakeVersionManager.Record(Id("php"), "8.3.14");

        var screen = Screen(
            catalog: new FakePackageIndexSource { Packages = [Summary("php", "PHP", PackageType.Runtime)] },
            versions: new FakeVersionManager
            {
                Installed = new Dictionary<PackageId, IReadOnlyList<InstallationRecord>>
                {
                    [Id("php")] = [newest, older],
                },
                DefaultVersions = new Dictionary<PackageId, string> { [Id("php")] = "8.3.14" },
            },
            packages: new FakePackageOperations
            {
                Updates = new Dictionary<PackageId, UpdateAvailability> { [Id("php")] = NoUpdate("php") },
            });

        await screen.LoadCommand.ExecuteAsync(null);

        var tool = Assert.Single(screen.Tools);

        // The bug the owner reported, made visible: the newest version is installed and the
        // shell runs an older one. A row showing a single number would hide it.
        Assert.Equal("8.4.1", tool.InstalledVersion);
        Assert.Equal("8.3.14", tool.ResolvedVersion);
        Assert.True(tool.HasResolvedVersion);

        var chosen = Assert.Single(tool.Versions, version => version.IsResolved);
        Assert.Equal("8.3.14", chosen.Version);
    }

    [Fact]
    public async Task Nothing_on_the_search_path_is_said_rather_than_filled_in()
    {
        var installed = FakeVersionManager.Record(Id("php"), "8.4.1");

        var userPath = new FakeUserPathRegistry();

        var screen = Screen(
            catalog: new FakePackageIndexSource { Packages = [Summary("php", "PHP", PackageType.Runtime)] },
            versions: new FakeVersionManager
            {
                Installed = new Dictionary<PackageId, IReadOnlyList<InstallationRecord>>
                {
                    [Id("php")] = [installed],
                },
            },
            packages: new FakePackageOperations
            {
                Updates = new Dictionary<PackageId, UpdateAvailability> { [Id("php")] = NoUpdate("php") },
            },
            userPath: userPath);

        await screen.LoadCommand.ExecuteAsync(null);

        var tool = Assert.Single(screen.Tools);

        // Empty is the answer, not a gap the installed version may be substituted into.
        Assert.False(tool.HasResolvedVersion);
        Assert.Empty(tool.ResolvedVersion);

        // And nothing is claimed about precedence, because there is no installation for
        // anything to resolve ahead of.
        Assert.Empty(tool.ShadowNotice);
        Assert.Empty(userPath.ShadowQueries);
    }

    [Fact]
    public async Task What_the_shell_runs_instead_is_reported_against_the_version_that_resolves()
    {
        var newest = FakeVersionManager.Record(Id("composer"), "2.8.4");
        var older = FakeVersionManager.Record(Id("composer"), "2.7.9");

        var userPath = new FakeUserPathRegistry
        {
            Shadow = new ShadowedCommand("composer.bat", @"C:\ProgramData\ComposerSetup\bin", IsMachineWide: true),
        };

        var screen = Screen(
            catalog: new FakePackageIndexSource
            {
                Packages = [Summary("composer", "Composer", PackageType.CommandLineTool)],
            },
            versions: new FakeVersionManager
            {
                Installed = new Dictionary<PackageId, IReadOnlyList<InstallationRecord>>
                {
                    [Id("composer")] = [newest, older],
                },
                DefaultVersions = new Dictionary<PackageId, string> { [Id("composer")] = "2.7.9" },
            },
            packages: new FakePackageOperations
            {
                Updates = new Dictionary<PackageId, UpdateAvailability>
                {
                    [Id("composer")] = NoUpdate("composer"),
                },
            },
            userPath: userPath);

        await screen.LoadCommand.ExecuteAsync(null);

        var tool = Assert.Single(screen.Tools);

        Assert.True(tool.IsShadowed);
        Assert.Contains("composer.bat", tool.ShadowNotice, StringComparison.Ordinal);
        Assert.Contains(@"C:\ProgramData\ComposerSetup\bin", tool.ShadowNotice, StringComparison.Ordinal);

        // Asked of the installation the shell actually resolves, not of the newest one.
        // Both would produce a sentence; only one of them is about the copy that runs.
        Assert.Equal([older.InstallRoot], userPath.ShadowQueries);
    }

    [Fact]
    public async Task A_machine_wide_winner_and_a_user_scope_one_do_not_read_the_same()
    {
        static async Task<string> NoticeFor(bool machineWide)
        {
            var installed = FakeVersionManager.Record(Id("git"), "2.47.0");

            var screen = Screen(
                catalog: new FakePackageIndexSource
                {
                    Packages = [Summary("git", "Git", PackageType.DevelopmentTool)],
                },
                versions: new FakeVersionManager
                {
                    Installed = new Dictionary<PackageId, IReadOnlyList<InstallationRecord>>
                    {
                        [Id("git")] = [installed],
                    },
                    DefaultVersions = new Dictionary<PackageId, string> { [Id("git")] = "2.47.0" },
                },
                packages: new FakePackageOperations
                {
                    Updates = new Dictionary<PackageId, UpdateAvailability> { [Id("git")] = NoUpdate("git") },
                },
                userPath: new FakeUserPathRegistry
                {
                    Shadow = new ShadowedCommand("git.exe", @"C:\Program Files\Git\cmd", machineWide),
                });

            await screen.LoadCommand.ExecuteAsync(null);

            return Assert.Single(screen.Tools).ShadowNotice;
        }

        // One is something the user can reorder themselves; the other is one this
        // application cannot outrank without elevation. Telling them the same thing gives
        // the wrong instruction in one of the two.
        Assert.NotEqual(await NoticeFor(machineWide: false), await NoticeFor(machineWide: true));
    }

    [Fact]
    public async Task Choosing_a_version_re_reads_the_search_path_rather_than_assuming_the_write_took()
    {
        var newest = FakeVersionManager.Record(Id("php"), "8.4.1");
        var older = FakeVersionManager.Record(Id("php"), "8.3.14");

        var defaults = new Dictionary<PackageId, string> { [Id("php")] = "8.3.14" };

        var versions = new FakeVersionManager
        {
            Installed = new Dictionary<PackageId, IReadOnlyList<InstallationRecord>>
            {
                [Id("php")] = [newest, older],
            },
            DefaultVersions = defaults,
        };

        var screen = Screen(
            catalog: new FakePackageIndexSource { Packages = [Summary("php", "PHP", PackageType.Runtime)] },
            versions: versions,
            packages: new FakePackageOperations
            {
                Updates = new Dictionary<PackageId, UpdateAvailability> { [Id("php")] = NoUpdate("php") },
            });

        await screen.LoadCommand.ExecuteAsync(null);

        var tool = Assert.Single(screen.Tools);
        var target = tool.Versions.Single(version => version.Version == "8.4.1");

        // The path does not change under the write. This is the case a screen that trusted
        // its own request would get wrong, and it is not hypothetical: a user can edit their
        // own PATH between operations.
        await screen.MakeDefaultCommand.ExecuteAsync(target);

        Assert.Equal([(Id("php"), "8.4.1")], versions.DefaultsSet);
        Assert.Equal("8.3.14", tool.ResolvedVersion);
        Assert.False(target.IsResolved);

        // And when the path does change, the screen follows it.
        defaults[Id("php")] = "8.4.1";
        await screen.MakeDefaultCommand.ExecuteAsync(target);

        Assert.Equal("8.4.1", tool.ResolvedVersion);
        Assert.True(target.IsResolved);
    }

    // ----- services ----------------------------------------------------------------

    [Fact]
    public async Task Only_packages_that_declare_a_service_become_rows()
    {
        var server = FakeVersionManager.Record(Id("mariadb"), "11.4.4");
        var tool = FakeVersionManager.Record(Id("git"), "2.47.0");

        var services = new FakeServiceOperations().Declaring(server, ServiceRunState.Running);

        var screen = Screen(
            catalog: new FakePackageIndexSource
            {
                Packages =
                [
                    Summary("mariadb", "MariaDB"),
                    Summary("git", "Git", PackageType.DevelopmentTool),
                ],
            },
            versions: new FakeVersionManager
            {
                Installed = new Dictionary<PackageId, IReadOnlyList<InstallationRecord>>
                {
                    [Id("mariadb")] = [server],
                    [Id("git")] = [tool],
                },
            },
            packages: new FakePackageOperations
            {
                Updates = new Dictionary<PackageId, UpdateAvailability>
                {
                    [Id("mariadb")] = NoUpdate("mariadb"),
                    [Id("git")] = NoUpdate("git"),
                },
            },
            services: services);

        await screen.LoadCommand.ExecuteAsync(null);

        Assert.Equal(2, screen.Tools.Count);

        var row = Assert.Single(screen.Services);
        Assert.Equal("MariaDB", row.PackageName);
        Assert.Equal(ServiceIndicator.Running, row.Indicator);
    }

    [Theory]
    [InlineData(ServiceRunState.Running, ServiceIndicator.Running)]
    [InlineData(ServiceRunState.Stopped, ServiceIndicator.Stopped)]
    [InlineData(ServiceRunState.Starting, ServiceIndicator.Settling)]
    [InlineData(ServiceRunState.Stopping, ServiceIndicator.Settling)]
    [InlineData(ServiceRunState.NotRegistered, ServiceIndicator.NotRegistered)]
    [InlineData(ServiceRunState.Unknown, ServiceIndicator.Unestablished)]
    public async Task A_light_says_only_what_the_machine_said(ServiceRunState state, ServiceIndicator expected)
    {
        var record = FakeVersionManager.Record(Id("mysql"), "8.4.0");

        var screen = Screen(
            catalog: new FakePackageIndexSource { Packages = [Summary("mysql", "MySQL")] },
            versions: new FakeVersionManager
            {
                Installed = new Dictionary<PackageId, IReadOnlyList<InstallationRecord>>
                {
                    [Id("mysql")] = [record],
                },
            },
            packages: new FakePackageOperations
            {
                Updates = new Dictionary<PackageId, UpdateAvailability> { [Id("mysql")] = NoUpdate("mysql") },
            },
            services: new FakeServiceOperations().Declaring(
                record, state, isRegistered: state != ServiceRunState.NotRegistered));

        await screen.LoadCommand.ExecuteAsync(null);

        var row = Assert.Single(screen.Services);

        // The one that matters most is Unknown: a state this application could not read
        // must not be drawn as Stopped, and neither may ever be drawn as Running.
        Assert.Equal(expected, row.Indicator);
        Assert.NotEmpty(row.State);
        Assert.Equal(state == ServiceRunState.Running, row.IsRunning);
    }

    [Fact]
    public async Task A_service_that_died_after_being_started_here_outranks_what_the_machine_says()
    {
        var record = FakeVersionManager.Record(Id("mysql"), "8.4.0");

        var screen = Screen(
            catalog: new FakePackageIndexSource { Packages = [Summary("mysql", "MySQL")] },
            versions: new FakeVersionManager
            {
                Installed = new Dictionary<PackageId, IReadOnlyList<InstallationRecord>>
                {
                    [Id("mysql")] = [record],
                },
            },
            packages: new FakePackageOperations
            {
                Updates = new Dictionary<PackageId, UpdateAvailability> { [Id("mysql")] = NoUpdate("mysql") },
            },
            services: new FakeServiceOperations().Declaring(
                record, ServiceRunState.Stopped, terminatedUnexpectedly: true));

        await screen.LoadCommand.ExecuteAsync(null);

        var row = Assert.Single(screen.Services);

        // CR-34 consequence 4. The Service Control Manager says Stopped and is not wrong;
        // it simply does not know anybody expected otherwise, and the correction has to be
        // as visible as the claim it replaces.
        Assert.Equal(ServiceIndicator.Terminated, row.Indicator);
        Assert.False(row.IsRunning);
    }

    [Fact]
    public async Task A_service_running_without_something_it_needs_is_not_drawn_as_working()
    {
        // CR-40 consequence 1, and the reason this is a light rather than only a sentence
        // in the row's detail: the machine says Running and is right, and a green dot beside
        // it is this screen telling the user their site works while every dynamic page on it
        // fails. A status that is decorative here is a status that is wrong.
        var record = FakeVersionManager.Record(Id("mysql"), "8.4.0");

        var screen = Screen(
            catalog: new FakePackageIndexSource { Packages = [Summary("mysql", "MySQL")] },
            versions: new FakeVersionManager
            {
                Installed = new Dictionary<PackageId, IReadOnlyList<InstallationRecord>>
                {
                    [Id("mysql")] = [record],
                },
            },
            packages: new FakePackageOperations
            {
                Updates = new Dictionary<PackageId, UpdateAvailability> { [Id("mysql")] = NoUpdate("mysql") },
            },
            services: new FakeServiceOperations().Declaring(
                record,
                ServiceRunState.Running,
                requirementNotRunning: true,
                problems: Problem.Warning(ProblemCodes.ServiceRequirementNotRunning, "sample")));

        await screen.LoadCommand.ExecuteAsync(null);

        var row = Assert.Single(screen.Services);

        Assert.Equal(ServiceIndicator.Impaired, row.Indicator);

        // The word beside the light still says what the machine said. What is withdrawn is
        // the colour, and what is added is a sentence — never a state nobody established.
        Assert.NotEmpty(row.State);
        Assert.NotEmpty(row.Notices);

        // And it is still something to stop. A "stop everything" that skipped it would leave
        // a server holding its port while the screen reported nothing left to stop.
        Assert.True(row.IsRunning);
        Assert.True(screen.AnyServiceRunning);
    }

    [Fact]
    public async Task Opening_the_screen_starts_nothing()
    {
        var record = FakeVersionManager.Record(Id("mysql"), "8.4.0");

        var services = new FakeServiceOperations().Declaring(record, ServiceRunState.Stopped);

        var screen = Screen(
            catalog: new FakePackageIndexSource { Packages = [Summary("mysql", "MySQL")] },
            versions: new FakeVersionManager
            {
                Installed = new Dictionary<PackageId, IReadOnlyList<InstallationRecord>>
                {
                    [Id("mysql")] = [record],
                },
            },
            packages: new FakePackageOperations
            {
                Updates = new Dictionary<PackageId, UpdateAvailability> { [Id("mysql")] = NoUpdate("mysql") },
            },
            services: services);

        // CR-16. The double throws on a start, so a load that reached one would fail here
        // rather than in somebody's environment.
        await screen.LoadCommand.ExecuteAsync(null);

        Assert.Empty(services.Stops);
        Assert.False(screen.AnyServiceRunning);
        Assert.False(screen.StopAllCommand.CanExecute(null));
    }

    [Fact]
    public async Task One_service_is_started_and_stopped_from_its_own_row_and_the_others_are_left_alone()
    {
        var server = FakeVersionManager.Record(Id("nginx"), "1.31");
        var runtime = FakeVersionManager.Record(Id("php"), "8.5");
        var services = new FakeServiceOperations { Startable = true }
            .Declaring(server, ServiceRunState.Stopped)
            .Declaring(runtime, ServiceRunState.Running);

        var screen = Screen(
            catalog: new FakePackageIndexSource
            {
                Packages = [Summary("nginx", "nginx", PackageType.WebServer), Summary("php", "PHP")],
            },
            versions: new FakeVersionManager
            {
                Installed = new Dictionary<PackageId, IReadOnlyList<InstallationRecord>>
                {
                    [Id("nginx")] = [server],
                    [Id("php")] = [runtime],
                },
            },
            services: services);

        await screen.LoadCommand.ExecuteAsync(null);
        var row = screen.Services.Single(item => item.PackageName == "nginx");

        await screen.StartServiceCommand.ExecuteAsync(row);
        Assert.True(row.IsRunning);

        await screen.StopServiceCommand.ExecuteAsync(row);
        Assert.False(row.IsRunning);

        Assert.Equal(["start:nginx", "stop:nginx"], services.Operations);
        Assert.True(screen.AnyServiceRunning);
    }

    [Fact]
    public async Task Stopping_everything_acts_only_on_what_is_running_and_asks_again_afterwards()
    {
        var running = FakeVersionManager.Record(Id("mysql"), "8.4.0");
        var stopped = FakeVersionManager.Record(Id("mariadb"), "11.4.4");

        var services = new FakeServiceOperations()
            .Declaring(running, ServiceRunState.Running)
            .Declaring(stopped, ServiceRunState.Stopped);

        var screen = Screen(
            catalog: new FakePackageIndexSource
            {
                Packages = [Summary("mysql", "MySQL"), Summary("mariadb", "MariaDB")],
            },
            versions: new FakeVersionManager
            {
                Installed = new Dictionary<PackageId, IReadOnlyList<InstallationRecord>>
                {
                    [Id("mysql")] = [running],
                    [Id("mariadb")] = [stopped],
                },
            },
            packages: new FakePackageOperations
            {
                Updates = new Dictionary<PackageId, UpdateAvailability>
                {
                    [Id("mysql")] = NoUpdate("mysql"),
                    [Id("mariadb")] = NoUpdate("mariadb"),
                },
            },
            services: services);

        await screen.LoadCommand.ExecuteAsync(null);

        Assert.True(screen.AnyServiceRunning);
        Assert.True(screen.StopAllCommand.CanExecute(null));

        var readsAfterLoad = services.StatusReads;

        await screen.StopAllCommand.ExecuteAsync(null);

        // Only the one that was running. Asking a stopped service to stop would report a
        // refusal the user did not cause.
        var stop = Assert.Single(services.Stops);
        Assert.Equal("8.4.0", stop.Installation.Version);

        // And the machine is asked again rather than the request being taken as the answer.
        Assert.True(services.StatusReads > readsAfterLoad);
        Assert.False(screen.AnyServiceRunning);
        Assert.All(screen.Services, service => Assert.False(service.IsRunning));
    }

    [Fact]
    public async Task A_stop_that_did_not_take_leaves_the_row_saying_what_is_true()
    {
        var running = FakeVersionManager.Record(Id("mysql"), "8.4.0");

        var services = new FakeServiceOperations
        {
            StopRefusal = Problem.Warning(ProblemCodes.ServiceStopFailed, component: "mysql"),
        }.Declaring(running, ServiceRunState.Running);

        var screen = Screen(
            catalog: new FakePackageIndexSource { Packages = [Summary("mysql", "MySQL")] },
            versions: new FakeVersionManager
            {
                Installed = new Dictionary<PackageId, IReadOnlyList<InstallationRecord>>
                {
                    [Id("mysql")] = [running],
                },
            },
            packages: new FakePackageOperations
            {
                Updates = new Dictionary<PackageId, UpdateAvailability> { [Id("mysql")] = NoUpdate("mysql") },
            },
            services: services);

        await screen.LoadCommand.ExecuteAsync(null);
        await screen.StopAllCommand.ExecuteAsync(null);

        var row = Assert.Single(screen.Services);

        // The service is still running and the screen still says so. A dashboard that
        // reported the request would show a stopped database the user could still connect
        // to.
        Assert.Equal(ServiceIndicator.Running, row.Indicator);
        Assert.True(row.IsRunning);
        Assert.NotEmpty(row.Notices);
    }

    // ----- how the read can fail ---------------------------------------------------

    [Fact]
    public async Task A_catalog_that_could_not_be_read_is_not_an_empty_machine()
    {
        var screen = Screen(catalog: new FakePackageIndexSource { Fails = true });

        await screen.LoadCommand.ExecuteAsync(null);

        // "Nothing is installed" and "this application could not find out" are different
        // sentences, and only one of them invites the user to go and install something.
        Assert.False(screen.NothingInstalled);
        Assert.False(screen.NothingControllable);
        Assert.Empty(screen.Tools);
        Assert.Equal(Strings.Home_LoadFailed, screen.StatusMessage);
    }

    [Fact]
    public async Task A_dropped_declaration_is_reported_beside_the_list_rather_than_instead_of_it()
    {
        var installed = FakeVersionManager.Record(Id("mysql"), "8.4.0");

        var screen = Screen(
            catalog: new FakePackageIndexSource
            {
                Packages = [Summary("mysql", "MySQL")],
                LoadProblems = [Problem.Warning(ProblemCodes.DeclarationMalformed, component: "sample")],
            },
            versions: new FakeVersionManager
            {
                Installed = new Dictionary<PackageId, IReadOnlyList<InstallationRecord>>
                {
                    [Id("mysql")] = [installed],
                },
            },
            packages: new FakePackageOperations
            {
                Updates = new Dictionary<PackageId, UpdateAvailability> { [Id("mysql")] = NoUpdate("mysql") },
            });

        await screen.LoadCommand.ExecuteAsync(null);

        // CR-10: one broken file must not deny the user every Package, and the reason the
        // list may be incomplete belongs on screen with it.
        Assert.Single(screen.Tools);
        Assert.True(screen.HasNotices);
        Assert.Single(screen.Notices);
        Assert.Empty(screen.StatusMessage);
    }

    [Fact]
    public async Task A_defect_in_the_read_is_a_sentence_rather_than_a_crash()
    {
        var installed = FakeVersionManager.Record(Id("mysql"), "8.4.0");

        var screen = Screen(
            catalog: new FakePackageIndexSource { Packages = [Summary("mysql", "MySQL")] },
            versions: new FakeVersionManager
            {
                Installed = new Dictionary<PackageId, IReadOnlyList<InstallationRecord>>
                {
                    [Id("mysql")] = [installed],
                },
            },
            packages: new FakePackageOperations
            {
                Updates = new Dictionary<PackageId, UpdateAvailability> { [Id("mysql")] = NoUpdate("mysql") },
            },
            services: new FakeServiceOperations { Unavailable = new InvalidOperationException("gone") });

        await screen.LoadCommand.ExecuteAsync(null);

        // §17.2: an exception is a defect, and a defect in a read must not take the window
        // down with it. The user gets one sentence with no path and no exception text.
        Assert.Equal(Strings.Home_LoadFailed, screen.StatusMessage);
        Assert.Empty(screen.Services);
        Assert.False(screen.IsLoading);
    }

    // ----- getting somewhere else --------------------------------------------------

    [Fact]
    public void Every_quick_action_asks_the_navigation_service_and_nothing_else()
    {
        var navigation = new FakeNavigationService();
        var screen = Screen(navigation: navigation);

        screen.OpenPackagesCommand.Execute(null);
        screen.OpenCatalogCommand.Execute(null);
        screen.OpenServicesCommand.Execute(null);
        screen.OpenSettingsCommand.Execute(null);

        Assert.Equal(
            [
                typeof(PackagesViewModel),
                typeof(PackageBrowserViewModel),
                typeof(ServicesViewModel),
                typeof(SettingsViewModel),
            ],
            navigation.Destinations);
    }

    // ----- the foundation report ---------------------------------------------------

    [Fact]
    public void A_degraded_startup_stage_stays_visible_on_the_screen_that_replaced_the_one_reporting_it()
    {
        var report = new StartupReport();
        var screen = Screen(report: report);

        // §14.3 rule 4: a degraded stage must not degrade silently. The overview took this
        // screen's place, so it carries the report rather than dropping it.
        Assert.Equal(Strings.Home_Status_Degraded, screen.ConfigurationStatus);
        Assert.False(screen.ConfigurationIsReady);
        Assert.False(screen.HasStartupNotices);
    }

    // ----- how much disk is used ---------------------------------------------------

    [Fact]
    public async Task Both_storage_areas_report_what_they_hold()
    {
        var disk = new FakeDiskUsageReporter()
            .Answer(DiskArea.InstalledPackages, OperationResult<long>.Success(3L * 1024 * 1024 * 1024))
            .Answer(DiskArea.RetrievedArtifacts, OperationResult<long>.Success(512 * 1024));

        var screen = Screen(diskUsage: disk);

        await screen.LoadCommand.ExecuteAsync(null);

        // The question the owner asked, answered. Both areas are measured, and the figure is
        // written in the largest unit that leaves a number a person can read.
        Assert.Equal(new[] { DiskArea.InstalledPackages, DiskArea.RetrievedArtifacts }, disk.Asked);
        Assert.Equal(Strings.Format(nameof(Strings.Home_Storage_Gigabytes), 3.0), screen.PackagesUsage);
        Assert.Equal(Strings.Format(nameof(Strings.Home_Storage_Kilobytes), 512.0), screen.CacheUsage);

        Assert.False(screen.IsMeasuringDiskUsage);
        Assert.False(screen.HasStorageNotices);
    }

    [Fact]
    public async Task An_area_that_could_not_be_read_is_reported_and_never_shown_as_zero()
    {
        var disk = new FakeDiskUsageReporter()
            .Answer(
                DiskArea.InstalledPackages,
                OperationResult<long>.Failure(
                    Problem.Warning(ProblemCodes.DiskUsageUnreadable, "InstalledPackages")));

        var screen = Screen(diskUsage: disk);

        await screen.LoadCommand.ExecuteAsync(null);

        // The claim this whole capability exists to prevent. A folder this application could
        // not read has to read as unavailable — "0 bytes" would tell the user they are
        // storing nothing at all, which is a stronger statement than silence and a false one.
        Assert.Equal(Strings.Home_Storage_Unavailable, screen.PackagesUsage);
        Assert.NotEqual(Strings.Format(nameof(Strings.Home_Storage_Bytes), 0L), screen.PackagesUsage);

        // And it is reported rather than merely omitted: a figure that vanished with no
        // reason beside it is a screen that looks broken instead of one that explains itself.
        Assert.True(screen.HasStorageNotices);
        Assert.Contains(
            ProblemText.Describe(Problem.Warning(ProblemCodes.DiskUsageUnreadable)),
            screen.StorageNotices);
    }

    [Fact]
    public async Task A_partly_readable_area_shows_what_was_counted_and_says_it_is_short()
    {
        var disk = new FakeDiskUsageReporter()
            .Answer(
                DiskArea.RetrievedArtifacts,
                OperationResult<long>.SuccessWithProblems(
                    2048,
                    Problem.Warning(ProblemCodes.DiskUsagePartiallyMeasured, "RetrievedArtifacts")));

        var screen = Screen(diskUsage: disk);

        await screen.LoadCommand.ExecuteAsync(null);

        // The bytes that were counted are real, so they are shown — and the sentence saying
        // the total is an undercount is shown with them. Discarding a usable figure because
        // one subfolder was locked would report nothing far more often than necessary.
        Assert.Equal(Strings.Format(nameof(Strings.Home_Storage_Kilobytes), 2.0), screen.CacheUsage);
        Assert.Contains(
            ProblemText.Describe(Problem.Warning(ProblemCodes.DiskUsagePartiallyMeasured)),
            screen.StorageNotices);
    }

    [Fact]
    public async Task A_missing_area_reports_a_zero_that_says_why_it_is_zero()
    {
        var disk = new FakeDiskUsageReporter()
            .Answer(
                DiskArea.InstalledPackages,
                OperationResult<long>.SuccessWithProblems(
                    0,
                    Problem.Warning(ProblemCodes.DiskUsageAreaMissing, "InstalledPackages")));

        var screen = Screen(diskUsage: disk);

        await screen.LoadCommand.ExecuteAsync(null);

        // The other kind of zero, and the reason the two must not look alike: nothing is
        // stored there, which is true and measurable, and the sentence beside it says the
        // folder is absent rather than leaving the user to guess which zero this is.
        Assert.Equal(Strings.Format(nameof(Strings.Home_Storage_Bytes), 0L), screen.PackagesUsage);
        Assert.Contains(
            ProblemText.Describe(Problem.Warning(ProblemCodes.DiskUsageAreaMissing)),
            screen.StorageNotices);
    }

    [Fact]
    public async Task One_condition_reported_by_both_areas_is_said_once()
    {
        var unreadable = Problem.Warning(ProblemCodes.DiskUsageUnreadable);

        var disk = new FakeDiskUsageReporter()
            .Answer(DiskArea.InstalledPackages, OperationResult<long>.Failure(unreadable))
            .Answer(DiskArea.RetrievedArtifacts, OperationResult<long>.Failure(unreadable));

        var screen = Screen(diskUsage: disk);

        await screen.LoadCommand.ExecuteAsync(null);

        // Both areas live under the same user folder, so one permission problem is one thing
        // to tell the user. A card repeating the same sentence twice reads as two faults.
        Assert.Single(screen.StorageNotices);
        Assert.Equal(Strings.Home_Storage_Unavailable, screen.PackagesUsage);
        Assert.Equal(Strings.Home_Storage_Unavailable, screen.CacheUsage);
    }

    [Fact]
    public async Task Nothing_is_measured_until_the_overview_is_already_on_screen()
    {
        var installed = FakeVersionManager.Record(Id("mysql"), "8.4.0");

        var disk = new FakeDiskUsageReporter();
        var loadingWhenAsked = true;
        var toolsWhenAsked = -1;

        var screen = Screen(
            catalog: new FakePackageIndexSource { Packages = [Summary("mysql", "MySQL")] },
            versions: new FakeVersionManager
            {
                Installed = new Dictionary<PackageId, IReadOnlyList<InstallationRecord>>
                {
                    [Id("mysql")] = [installed],
                },
            },
            packages: new FakePackageOperations
            {
                Updates = new Dictionary<PackageId, UpdateAvailability> { [Id("mysql")] = NoUpdate("mysql") },
            },
            diskUsage: disk);

        disk.WhenAsked = () =>
        {
            loadingWhenAsked = screen.IsLoading;
            toolsWhenAsked = screen.Tools.Count;
        };

        await screen.LoadCommand.ExecuteAsync(null);

        // Walking a packages root means walking every installed runtime in it. Doing that
        // before the lists were bound would hold the dashboard blank for the whole of it, and
        // the size is the least urgent thing on the screen — so the measurement starts only
        // once the read has finished and what it found is already bound.
        Assert.False(loadingWhenAsked);
        Assert.Equal(1, toolsWhenAsked);
    }

    [Fact]
    public async Task A_cancelled_measurement_leaves_the_figures_alone_and_says_nothing()
    {
        var disk = new FakeDiskUsageReporter()
            .Answer(DiskArea.InstalledPackages, OperationResult<long>.Cancelled())
            .Answer(DiskArea.RetrievedArtifacts, OperationResult<long>.Cancelled());

        var screen = Screen(diskUsage: disk);

        await screen.LoadCommand.ExecuteAsync(null);

        // A user who navigated away is not waiting for this. Nothing was established, so
        // nothing is claimed and nothing is reported to them.
        Assert.Equal(Strings.Home_Storage_NotMeasured, screen.PackagesUsage);
        Assert.Equal(Strings.Home_Storage_NotMeasured, screen.CacheUsage);
        Assert.False(screen.HasStorageNotices);
        Assert.False(screen.IsMeasuringDiskUsage);
    }

    // ----- both shipped languages --------------------------------------------------

    /// <summary>Every fixed string this screen names.</summary>
    /// <remarks>
    /// Reflected rather than listed, because a list is the thing somebody adds a string
    /// without updating — which is precisely the omission being tested for.
    /// </remarks>
    public static TheoryData<string> EveryOverviewString
    {
        get
        {
            var data = new TheoryData<string>();

            foreach (var property in typeof(Strings).GetProperties(
                         System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static))
            {
                if (property.Name.StartsWith("Home_", StringComparison.Ordinal))
                {
                    data.Add(property.Name);
                }
            }

            return data;
        }
    }

    [Theory]
    [MemberData(nameof(EveryOverviewString))]
    public void Every_word_on_this_screen_exists_in_both_shipped_languages(string key)
    {
        var english = In("en", () => Strings.Get(key));
        var arabic = In("ar", () => Strings.Get(key));

        // Strings.Get answers with the key when the lookup misses, so getting the key back
        // means there is no text at all.
        Assert.NotEqual(key, english);
        Assert.NotEqual(key, arabic);

        // Arabic is a shipped language rather than a translation to be filled in later: a
        // key the Arabic file does not hold falls back to English without complaint, so
        // "there is text" and "there is Arabic text" are different assertions. This is the
        // screen `14` §7.2 rule 12 is most likely to be broken on, because it is the one
        // with the most new words.
        Assert.NotEqual(english, arabic);
    }

    private static string In(string culture, Func<string> read)
    {
        var previous = System.Globalization.CultureInfo.CurrentUICulture;

        try
        {
            System.Globalization.CultureInfo.CurrentUICulture =
                new System.Globalization.CultureInfo(culture);

            return read();
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentUICulture = previous;
        }
    }

    /// <summary>The locations the overview reports, none of which it composes itself.</summary>
    private sealed class OverviewPaths : IAppPaths
    {
        private const string Unreached = "The overview reports only the five directories it shows.";

        public string ConfigurationDirectory => "configuration";

        public string DataDirectory => "data";

        public string LogDirectory => "logs";

        public string DefaultDownloadDirectory => "cache";

        public string PackagesDirectory => "packages";

        public string PackageDataDirectory => throw new NotSupportedException(Unreached);

        public string SharedProgramsDirectory => throw new NotSupportedException(Unreached);

        public string ApplicationSettingsFile => throw new NotSupportedException(Unreached);

        public string OperationalStoreFile => throw new NotSupportedException(Unreached);

        public string InstallationContentDirectory => throw new NotSupportedException(Unreached);

        public OperationResult EnsureDirectories() => throw new NotSupportedException(Unreached);
    }
}
