using DevServer.App.Presentation;
using DevServer.App.Resources;
using DevServer.App.Startup;
using DevServer.App.Services;
using DevServer.App.ViewModels;
using DevServer.Core.Abstractions;
using DevServer.Core.Capabilities;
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
public sealed class ServersViewModelTests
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

    internal static ServersViewModel Screen(
        FakePackageIndexSource? catalog = null,
        FakeVersionManager? versions = null,
        FakeServiceOperations? services = null,
        INavigationService? navigation = null,
        StartupReport? report = null,
        FakeFixes? fixes = null,
        FakeServiceUses? uses = null,
        FakeWebTools? tools = null,
        FakeDialogService? dialogs = null,
        FakePackageConfigurationStore? configuration = null,
        LiveWork? live = null,
        FakeOutsideServers? outside = null) =>
        new(
            catalog ??= new FakePackageIndexSource(),
            new InstalledServices(catalog, versions ?? new FakeVersionManager(), configuration ?? new FakePackageConfigurationStore(), outside),
            services ?? new FakeServiceOperations(),
            navigation ?? new FakeNavigationService(),
            report ?? new StartupReport(),
            fixes ?? new FakeFixes(),
            uses ?? new FakeServiceUses(),
            tools ?? new FakeWebTools(),
            dialogs ?? new FakeDialogService(),
            live ?? LiveWorks.Quiet(),
            NullLogger<ServersViewModel>.Instance);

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
            services: services);

        await screen.LoadCommand.ExecuteAsync(null);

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
    public async Task Stop_all_leaves_a_server_alone_that_somebody_else_installed()
    {
        var own = FakeVersionManager.Record(Id("mysql"), "8.4.0");
        var other = FakeOutsideServers.Server("store", "ALPHA");
        var services = new FakeServiceOperations { Startable = true }
            .Declaring(own, ServiceRunState.Running)
            .Declaring(other.Record, ServiceRunState.Running);
        var screen = Screen(
            catalog: new FakePackageIndexSource { Packages = [Summary("mysql", "MySQL")] },
            versions: new FakeVersionManager { Installed = new Dictionary<PackageId, IReadOnlyList<InstallationRecord>> { [Id("mysql")] = [own] } },
            services: services,
            outside: new FakeOutsideServers(other));
        await screen.LoadCommand.ExecuteAsync(null);

        var row = screen.Services.Single(service => service.IsOutside);
        Assert.Equal(("Store Server", "ALPHA", Strings.Services_Outside, true), (row.PackageName, row.Version, row.PortText, row.IsRunning));

        await screen.StopAllCommand.ExecuteAsync(null);

        Assert.Equal("8.4.0", Assert.Single(services.Stops).Installation.Version);
        Assert.True(row.IsRunning);
        Assert.False(screen.StopAllCommand.CanExecute(null));

        // It has a button of its own.
        await screen.StopServiceCommand.ExecuteAsync(row);
        Assert.Equal("ALPHA", services.Stops[^1].Installation.Version);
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
            });

        await screen.LoadCommand.ExecuteAsync(null);

        // CR-10: one broken file must not deny the user every Package, and the reason the
        // list may be incomplete belongs on screen with it.
        Assert.False(screen.NothingInstalled);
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
    public void The_way_to_all_of_them_leads_to_the_page_that_has_them()
    {
        var navigation = new FakeNavigationService();
        var screen = Screen(navigation: navigation);

        screen.OpenServicesCommand.Execute(null);

        Assert.Equal([typeof(ServicesViewModel)], navigation.Destinations);
    }

    [Fact]
    public async Task What_is_installed_is_asked_once_and_what_the_catalog_no_longer_knows_has_no_row()
    {
        var versions = new FakeVersionManager
        {
            Installed = new Dictionary<PackageId, IReadOnlyList<InstallationRecord>>
            {
                [Id("gone")] = [FakeVersionManager.Record(Id("gone"), "1.0")],
                [Id("php")] = [FakeVersionManager.Record(Id("php"), "8.6"), FakeVersionManager.Record(Id("php"), "8.5")],
                [Id("nginx")] = [FakeVersionManager.Record(Id("nginx"), "1.31")],
            },
        };
        var services = new FakeServiceOperations();

        foreach (var record in versions.Installed.Values.SelectMany(records => records))
        {
            services.Declaring(record, ServiceRunState.Stopped);
        }

        var screen = Screen(
            catalog: new FakePackageIndexSource { Packages = [Summary("nginx", "nginx"), Summary("mysql", "MySQL"), Summary("php", "PHP")] },
            versions: versions,
            services: services);

        await screen.LoadCommand.ExecuteAsync(null);

        // One row for each version that declares a service, called by the name the catalog has for it.
        Assert.Equal(["nginx 1.31", "PHP 8.6", "PHP 8.5"], screen.Services.Select(row => $"{row.PackageName} {row.Version}"));
        Assert.Equal(1, versions.AllAsked);
        Assert.Empty(versions.Queries);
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
}
