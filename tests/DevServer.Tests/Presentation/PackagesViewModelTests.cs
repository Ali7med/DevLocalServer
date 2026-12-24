using DevServer.App.Presentation;
using DevServer.App.Resources;
using DevServer.App.Services;
using DevServer.App.ViewModels;
using DevServer.Core.Abstractions;
using DevServer.Core.Capabilities;
using DevServer.Core.Domain;
using DevServer.Core.Modules.PackageManager;
using DevServer.Core.Modules.ServiceManager;
using DevServer.Core.Modules.RepositoryManager;
using DevServer.Core.Results;
using DevServer.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DevServer.Tests.Presentation;

/// <summary>
/// The Packages screen — the first capability view (slices 2.8, 2.11, 2.12, 4.3) and the
/// first one that changes anything (slices 2.9, 2.13, 2.14, 4.5).
/// </summary>
/// <remarks>
/// <para>
/// ViewModel-level and window-free. `14` §7.2 rule 5 keeps every user-interface type out of
/// a ViewModel precisely so that what a screen decides can be tested without a dispatcher,
/// and a test that needed one would be testing WPF rather than this application.
/// </para>
/// <para>
/// <b>What is asserted here is the set of distinctions a user acts on</b>, not the layout.
/// Several of them look identical on screen if they are got wrong and mean opposite things:
/// a list that has not loaded versus a catalog that is empty; an empty catalog versus a
/// catalog that could not be read; "you are up to date" versus "a newer version exists that
/// this application refuses to install unverified"; a removal that kept your data versus one
/// that left nothing behind; a repair that ran versus a repair that worked; and a refusal
/// with nothing changed versus a failure part-way through.
/// </para>
/// </remarks>
public sealed class PackagesViewModelTests
{
    private static PackageId Id(string value)
    {
        Assert.True(PackageId.TryCreate(value, out var id));
        return id.Value;
    }

    private static PackageSearchResult Found(string packageId, string name = "PHP") => new()
    {
        PackageId = Id(packageId),
        Name = name,
        Type = PackageType.Runtime,
        LatestVersion = "8.3.14",
        ObtainableVersionCount = 0,
    };

    /// <summary>One declared version, in the state every shipped Package used to be in.</summary>
    /// <remarks>
    /// Unobtainable by default, because that is the honest default for a catalog entry
    /// whose digest nobody has published — and a helper that defaulted to obtainable would
    /// quietly arrange away the refusal most of these tests exist to describe.
    /// </remarks>
    private static AvailableVersion Declared(string version) => new()
    {
        Version = version,
        InLocalCache = false,
        Availability = VersionAvailability.NoPublishedIntegrity,
    };

    private static PackagesViewModel Screen(
        FakeRepositoryOperations? repositories = null,
        FakePackageOperations? packages = null,
        FakePackageOperationPlanner? planner = null,
        FakeVersionManager? versions = null,
        FakePackageConfigurationStore? configuration = null,
        FakeApplicationSettingsService? settings = null,
        FakeUserPathRegistry? userPath = null,
        FakeMachinePathRegistry? machinePath = null,
        FakeNavigationService? navigation = null,
        IDeclaredRuntimeAddressSource? runtimeAddresses = null,
        FakeProviderReleases? releases = null,
        FakePortProbe? ports = null,
        FakeWebTools? tools = null,
        FakeDialogService? dialogs = null,
        FakeServiceOperations? services = null,
        IReadOnlyList<RuntimeAddress>? runtimes = null,
        IPackageModules? modules = null,
        IProjectUpdates? projects = null,
        LiveWork? live = null) =>
        new(
            repositories ?? new FakeRepositoryOperations(),
            packages ?? new FakePackageOperations(),
            planner ?? new FakePackageOperationPlanner(),
            releases ?? new FakeProviderReleases(),
            runtimeAddresses ?? new FakeDeclaredRuntimeAddressSource(),
            versions ?? new FakeVersionManager(),
            configuration ?? new FakePackageConfigurationStore(),
            ports ?? new FakePortProbe(),
            new ScreenPaths(),
            settings ?? new FakeApplicationSettingsService(),
            userPath ?? new FakeUserPathRegistry(),
            machinePath ?? new FakeMachinePathRegistry(),
            navigation ?? new FakeNavigationService(),
            tools ?? new FakeWebTools(),
            dialogs ?? new FakeDialogService(),
            services ?? new FakeServiceOperations(),
            new Runtimes(runtimes ?? []),
            new EveryFileIsTheUsers(),
            modules ?? new Modules([]),
            projects ?? new FakeProjectUpdates(),
            live ?? LiveWorks.Quiet(),
            NullLogger<PackagesViewModel>.Instance);

    /// <summary>
    /// A Package with one declared version, one installed version, and a record for it.
    /// </summary>
    /// <remarks>
    /// The arrangement most of the operation tests need, in one place: the screen has to have
    /// something selected, a version to install, an installed version to act on, and a record
    /// behind that version — because every operation reads the record at the moment it runs.
    /// </remarks>
    private static (FakeRepositoryOperations Repositories, FakePackageOperations Packages, FakeVersionManager Versions)
        Installed(string packageId = "php", string version = "8.3.14")
    {
        var id = Id(packageId);

        return (
            new FakeRepositoryOperations
            {
                Found = [Found(packageId)],
                Versions = new Dictionary<PackageId, IReadOnlyList<AvailableVersion>>
                {
                    [id] =
                    [
                        new()
                        {
                            Version = version,
                            InLocalCache = false,
                            Availability = VersionAvailability.NoPublishedIntegrity,
                        },
                    ],
                },
            },
            new FakePackageOperations
            {
                Installed = new Dictionary<PackageId, IReadOnlyList<string>> { [id] = [version] },
            },
            new FakeVersionManager
            {
                Installed = new Dictionary<PackageId, IReadOnlyList<InstallationRecord>>
                {
                    [id] = [FakeVersionManager.Record(id, version)],
                },
            });
    }

    // ==========================================================================
    // Loading, empty, and unreadable are three answers, not one
    // ==========================================================================

    [Fact]
    public void The_catalog_can_be_browsed_whole_from_the_list()
    {
        // The chooser docked under this list is a flat set of names; it cannot say what kinds
        // of thing the catalog holds, and it only offers what this build happened to ship
        // with. The button beside Refresh is the route to the page that can, and it goes
        // through the navigation contract rather than opening anything itself — a ViewModel
        // that reached for a window would fail the layer rules for the reason those rules
        // exist (§7.2 rule 2).
        var navigation = new FakeNavigationService();

        Screen(navigation: navigation).BrowseCatalogCommand.Execute(null);

        Assert.Equal([typeof(PackageBrowserViewModel)], navigation.Destinations);
    }

    [Fact]
    public async Task Nothing_claims_to_have_loaded_before_a_read_has_run()
    {
        // A screen that reports "loaded" from construction shows an empty list as a fact
        // about the machine before it has looked at one.
        var screen = Screen();

        Assert.False(screen.HasLoaded);
        Assert.False(screen.IsEmpty);
        Assert.Empty(screen.Packages);

        await screen.LoadCommand.ExecuteAsync(null);

        Assert.True(screen.HasLoaded);
    }

    [Fact]
    public async Task The_loading_state_is_cleared_however_the_read_ended()
    {
        // Set before the first await and cleared in a finally. A spinner that never stops is
        // how a screen that failed reads as a screen that is still working.
        var screen = Screen();

        await screen.LoadCommand.ExecuteAsync(null);

        Assert.False(screen.IsLoading);
    }

    [Fact]
    public async Task A_catalog_that_is_genuinely_empty_says_so()
    {
        var screen = Screen();

        await screen.LoadCommand.ExecuteAsync(null);

        Assert.True(screen.IsEmpty);
        Assert.False(screen.HasNotices);
        Assert.Empty(screen.Packages);
    }

    [Fact]
    public async Task An_empty_list_with_a_reported_condition_is_not_the_empty_state()
    {
        // `14` §12.1: "nothing found" and "nothing found because the only enabled repository
        // is unreachable" look identical to a user and mean opposite things. Reporting the
        // second as an empty catalog tells the user there is nothing to install when what
        // happened is that this application could not look.
        var screen = Screen(new FakeRepositoryOperations
        {
            SearchProblems = [Problem.Error(ProblemCodes.RepositoryUnavailable, component: "Official")],
        });

        await screen.LoadCommand.ExecuteAsync(null);

        Assert.False(screen.IsEmpty);
        Assert.True(screen.HasNotices);
        Assert.Single(screen.Notices);
    }

    // ==========================================================================
    // What reaches the user's eyes
    // ==========================================================================

    [Fact]
    public async Task A_reported_condition_is_localized_and_carries_no_internals()
    {
        // `11` forbids surfacing machine internals. The condition is rendered from its
        // stable code, and Problem.Detail — which holds paths and exception text — is never
        // read. A detail that reached a screen would arrive here as its own content.
        var screen = Screen(new FakeRepositoryOperations
        {
            SearchProblems =
            [
                Problem.Error(
                    ProblemCodes.RepositoryUnavailable,
                    component: "Official",
                    detail: @"C:\Users\someone\AppData\Local\DevServer\cache"),
            ],
        });

        await screen.LoadCommand.ExecuteAsync(null);

        var notice = Assert.Single(screen.Notices);

        Assert.DoesNotContain(@"C:\", notice, StringComparison.Ordinal);
        Assert.DoesNotContain("AppData", notice, StringComparison.Ordinal);
        Assert.DoesNotContain(ProblemCodes.RepositoryUnavailable, notice, StringComparison.Ordinal);
        Assert.NotEmpty(notice);
    }

    [Fact]
    public async Task One_condition_met_on_every_package_is_said_once()
    {
        // Four questions are asked per Package, and an unreachable repository answers all of
        // them. A screen that repeated one condition eleven times would read as eleven
        // separate failures.
        var screen = Screen(
            new FakeRepositoryOperations
            {
                Found = [Found("php"), Found("mariadb", "MariaDB"), Found("git", "Git")],
                VersionProblems = [Problem.Error(ProblemCodes.RepositoryUnavailable, component: "Official")],
            });

        await screen.LoadCommand.ExecuteAsync(null);

        Assert.Single(screen.Notices);
    }

    [Fact]
    public async Task A_newer_version_that_cannot_be_verified_does_not_read_as_up_to_date()
    {
        // The distinction `14` §12.5 exists for, and the state every shipped Package is in
        // today. One says the user has the newest version; the other says a newer one exists
        // and this application refuses to install it unverified. A screen that showed the
        // same words for both would have the user stop looking for an update that is there.
        var php = Id("php");
        var git = Id("git");

        var screen = Screen(
            new FakeRepositoryOperations { Found = [Found("php"), Found("git", "Git")] },
            new FakePackageOperations
            {
                Installed = new Dictionary<PackageId, IReadOnlyList<string>>
                {
                    [php] = ["8.3.14"],
                    [git] = ["2.45.0"],
                },
                Updates = new Dictionary<PackageId, UpdateAvailability>
                {
                    [php] = new()
                    {
                        PackageId = php,
                        InstalledVersion = "8.3.14",
                        Reason = UpdateAvailabilityReason.AlreadyNewest,
                        Newer = [],
                    },
                    [git] = new()
                    {
                        PackageId = git,
                        InstalledVersion = "2.45.0",
                        Reason = UpdateAvailabilityReason.NewerVersionNotObtainable,
                        Newer = [],
                    },
                },
            });

        await screen.LoadCommand.ExecuteAsync(null);

        var upToDate = screen.Packages.Single(row => row.PackageId == php);
        var unverifiable = screen.Packages.Single(row => row.PackageId == git);

        Assert.NotEqual(upToDate.UpdateText, unverifiable.UpdateText);
        Assert.False(upToDate.IsUpdateAvailable);
        Assert.False(unverifiable.IsUpdateAvailable);
        Assert.NotEmpty(upToDate.UpdateText);
        Assert.NotEmpty(unverifiable.UpdateText);
    }

    [Fact]
    public async Task A_package_row_shows_what_is_installed_and_which_version_resolves()
    {
        // Slices 2.11 and 2.12 becoming observable: until this row existed, a Package's
        // state and its resolved version were reachable only from a test.
        var php = Id("php");

        var screen = Screen(
            new FakeRepositoryOperations
            {
                Found = [Found("php")],
                Versions = new Dictionary<PackageId, IReadOnlyList<AvailableVersion>>
                {
                    [php] =
                    [
                        new() { Version = "8.3.14", InLocalCache = false, Availability = VersionAvailability.NoPublishedIntegrity },
                        new() { Version = "8.2.20", InLocalCache = true, Availability = VersionAvailability.Cached },
                    ],
                },
            },
            new FakePackageOperations
            {
                Installed = new Dictionary<PackageId, IReadOnlyList<string>> { [php] = ["8.3.14", "8.2.20"] },
            });

        await screen.LoadCommand.ExecuteAsync(null);

        var row = Assert.Single(screen.Packages);

        Assert.Equal("PHP", row.Name);
        Assert.True(row.HasInstalledVersions);
        Assert.Equal(["8.3.14", "8.2.20"], row.InstalledVersions);
        Assert.True(row.HasResolvedVersion);
        Assert.Equal("8.3.14", row.ResolvedVersion);
        Assert.NotEmpty(row.StateText);

        // Slice 4.3: the declared versions, visible, each with its own availability.
        Assert.True(row.HasVersions);
        Assert.Equal(2, row.Versions.Count);
    }

    [Fact]
    public async Task Nothing_installed_shows_as_a_state_rather_than_as_a_blank()
    {
        // A blank beside a label reads as a value that failed to load. Nothing installed is
        // an ordinary state of a Package (`03`), and the screen has to say which it is.
        var screen = Screen(new FakeRepositoryOperations { Found = [Found("php")] });

        await screen.LoadCommand.ExecuteAsync(null);

        var row = Assert.Single(screen.Packages);

        Assert.False(row.HasInstalledVersions);
        Assert.False(row.HasResolvedVersion);
        Assert.NotEmpty(row.StateText);
        Assert.NotEmpty(row.UpdateText);
    }

    // ==========================================================================
    // What one row answers without being opened
    // ==========================================================================

    [Fact]
    public async Task Every_row_says_whether_it_is_installed_whether_there_is_an_update_and_what_the_newest_is()
    {
        // The three questions a user scanning a catalog is actually asking. Before this,
        // answering any of them meant selecting the Package and reading four separate
        // fields — so a catalog of a dozen entries had to be opened a dozen times to find
        // the one thing that needed attention.
        //
        // Three rows, one in each state, asserted together: the point is that they are
        // distinguishable, and a test that checked one state in isolation would pass just
        // as well if all three produced the same answer.
        var php = Id("php");
        var git = Id("git");
        var node = Id("node");

        var screen = Screen(
            new FakeRepositoryOperations
            {
                Found = [Found("php"), Found("git", "Git"), Found("node", "Node.js")],
                Versions = new Dictionary<PackageId, IReadOnlyList<AvailableVersion>>
                {
                    [php] = [Declared("8.3.14"), Declared("8.2.20")],
                    [git] = [Declared("2.47.1")],
                    [node] = [Declared("24.18.1"), Declared("22.23.2")],
                },
            },
            new FakePackageOperations
            {
                Installed = new Dictionary<PackageId, IReadOnlyList<string>>
                {
                    [php] = ["8.3.14"],
                    [node] = ["22.23.2"],
                },
                Updates = new Dictionary<PackageId, UpdateAvailability>
                {
                    [php] = new()
                    {
                        PackageId = php,
                        InstalledVersion = "8.3.14",
                        Reason = UpdateAvailabilityReason.AlreadyNewest,
                        Newer = [],
                    },
                    [node] = new()
                    {
                        PackageId = node,
                        InstalledVersion = "22.23.2",
                        SelectedVersion = "24.18.1",
                        Reason = UpdateAvailabilityReason.UpdateAvailable,
                        Newer = [],
                    },
                },
            });

        await screen.LoadCommand.ExecuteAsync(null);

        var installed = screen.Packages.Single(row => row.PackageId == php);
        var absent = screen.Packages.Single(row => row.PackageId == git);
        var stale = screen.Packages.Single(row => row.PackageId == node);

        Assert.Equal(PackageInstallState.Installed, installed.InstallState);
        Assert.Equal(PackageInstallState.NotInstalled, absent.InstallState);
        Assert.Equal(PackageInstallState.UpdateAvailable, stale.InstallState);

        // Which version is on the machine, and the newest the catalog knows of — both on
        // the row, so neither needs the Package to be opened.
        Assert.Equal("8.3.14", installed.InstalledVersion);
        Assert.Equal("8.3.14", installed.LatestVersion);

        Assert.Equal(string.Empty, absent.InstalledVersion);
        Assert.Equal("2.47.1", absent.LatestVersion);

        Assert.Equal("22.23.2", stale.InstalledVersion);
        Assert.Equal("24.18.1", stale.LatestVersion);

        // And each state reads as itself in words, because `11` forbids meaning carried by
        // colour alone — the chip is coloured, but the colour only reinforces the label.
        Assert.NotEqual(installed.InstallStateText, absent.InstallStateText);
        Assert.NotEqual(installed.InstallStateText, stale.InstallStateText);
        Assert.NotEqual(absent.InstallStateText, stale.InstallStateText);
    }

    [Fact]
    public async Task Nothing_installed_is_never_shown_as_having_an_update()
    {
        // The order the rollup is decided in, asserted rather than assumed. An update is
        // only meaningful against something installed, and a row that showed "update
        // available" for a Package with nothing on the machine would offer the user an
        // action the Update command refuses.
        //
        // The arrangement is deliberately incoherent — a selected newer version with
        // nothing installed — because the point is that the screen cannot be talked into
        // it by an answer from below.
        var php = Id("php");

        var screen = Screen(
            new FakeRepositoryOperations { Found = [Found("php")] },
            new FakePackageOperations
            {
                Updates = new Dictionary<PackageId, UpdateAvailability>
                {
                    [php] = new()
                    {
                        PackageId = php,
                        SelectedVersion = "9.0.0",
                        Reason = UpdateAvailabilityReason.UpdateAvailable,
                        Newer = [],
                    },
                },
            });

        await screen.LoadCommand.ExecuteAsync(null);

        var row = Assert.Single(screen.Packages);

        Assert.False(row.HasInstalledVersions);
        Assert.Equal(PackageInstallState.NotInstalled, row.InstallState);
    }

    [Fact]
    public async Task The_newest_version_is_the_one_the_repository_ordered_first_and_is_not_re_sorted_here()
    {
        // One ordering rule, in one place. CatalogIndexSource orders the declared versions
        // with the version comparison rather than with string ordering, and says in its own
        // remarks why: string ordering puts 8.3.9 after 8.3.14, so a second consumer doing
        // it again would eventually offer a downgrade and call it the latest.
        //
        // So this asserts that the screen takes the head of the list it was given, even
        // when that head is not what a naive comparison would choose. Asserting the
        // "correct" answer instead would pass whether the ordering was borrowed or
        // reinvented, which is the one thing worth knowing.
        var php = Id("php");

        var screen = Screen(new FakeRepositoryOperations
        {
            Found = [Found("php")],
            Versions = new Dictionary<PackageId, IReadOnlyList<AvailableVersion>>
            {
                [php] = [Declared("8.3.14"), Declared("8.3.9")],
            },
        });

        await screen.LoadCommand.ExecuteAsync(null);

        var row = Assert.Single(screen.Packages);

        Assert.True(row.HasLatestVersion);
        Assert.Equal("8.3.14", row.LatestVersion);
        Assert.Equal(row.Versions[0].Version, row.LatestVersion);
    }

    [Fact]
    public async Task A_package_the_catalog_declares_no_version_of_names_no_newest_rather_than_an_empty_one()
    {
        // An empty version beside a label reads as a value that failed to load. The screen
        // has to be able to tell "there is no such version" from "there is one and it did
        // not arrive", so the absence is its own flag rather than an empty string the view
        // has to interpret.
        var screen = Screen(new FakeRepositoryOperations { Found = [Found("php")] });

        await screen.LoadCommand.ExecuteAsync(null);

        var row = Assert.Single(screen.Packages);

        Assert.False(row.HasLatestVersion);
        Assert.Equal(string.Empty, row.LatestVersion);
    }

    // ==========================================================================
    // Selection
    // ==========================================================================

    [Fact]
    public async Task A_loaded_list_selects_something_so_the_detail_is_never_blank()
    {
        var screen = Screen(new FakeRepositoryOperations { Found = [Found("php"), Found("git", "Git")] });

        await screen.LoadCommand.ExecuteAsync(null);

        Assert.True(screen.HasSelection);
        Assert.NotNull(screen.SelectedPackage);
    }

    [Fact]
    public async Task An_empty_list_selects_nothing()
    {
        var screen = Screen();

        await screen.LoadCommand.ExecuteAsync(null);

        Assert.False(screen.HasSelection);
        Assert.Null(screen.SelectedPackage);
    }

    [Fact]
    public async Task A_refresh_keeps_the_user_where_they_were()
    {
        // The rows are rebuilt by a read, so the previous selection can only be found again
        // by identity. Without that, refreshing throws the user back to the top of the list
        // — which is the one thing that makes a refresh button unusable.
        var screen = Screen(new FakeRepositoryOperations { Found = [Found("php"), Found("git", "Git")] });

        await screen.LoadCommand.ExecuteAsync(null);

        screen.SelectedPackage = screen.Packages.Single(row => row.PackageId == Id("git"));

        await screen.LoadCommand.ExecuteAsync(null);

        Assert.Equal(Id("git"), screen.SelectedPackage!.PackageId);
    }

    [Fact]
    public async Task A_typed_search_term_narrows_the_list_to_matching_packages()
    {
        var screen = Screen(new FakeRepositoryOperations
        {
            Found = [Found("php"), Found("git", "Git"), Found("node", "Node.js")],
        });

        screen.SearchTerm = "git";

        await screen.LoadCommand.ExecuteAsync(null);

        var row = Assert.Single(screen.Packages);
        Assert.Equal(Id("git"), row.PackageId);
    }

    [Fact]
    public async Task The_list_follows_what_is_typed_and_the_chosen_row_stays()
    {
        var repositories = new FakeRepositoryOperations { Found = [Found("php"), Found("git", "Git"), Found("node", "Node.js")] };
        var screen = Screen(repositories);
        await screen.LoadCommand.ExecuteAsync(null);
        screen.SelectedPackage = screen.Packages[2];
        var chosen = screen.SelectedPackage;

        screen.SearchTerm = " NODE ";
        Assert.Same(chosen, Assert.Single(screen.Packages));
        Assert.Same(chosen, screen.SelectedPackage);

        screen.SearchTerm = "nothing like it";
        Assert.Empty(screen.Packages);
        Assert.True(screen.NothingMatches);
        Assert.False(screen.IsEmpty);

        screen.SearchTerm = string.Empty;
        Assert.Equal(["php", "git", "node"], screen.Packages.Select(row => row.PackageId.Value));
        Assert.False(screen.NothingMatches);
    }

    [Fact]
    public async Task The_list_can_show_what_is_installed_or_what_has_an_update()
    {
        var packages = new FakePackageOperations
        {
            Installed = new Dictionary<PackageId, IReadOnlyList<string>> { [Id("php")] = ["8.5.9"], [Id("git")] = ["2.55.0"] },
            Updates = new Dictionary<PackageId, UpdateAvailability>
            {
                [Id("php")] = new() { PackageId = Id("php"), InstalledVersion = "8.5.9", SelectedVersion = "8.5.14", NextLineVersion = "8.6.1", Reason = UpdateAvailabilityReason.UpdateAvailable, Newer = [] },
            },
        };
        var screen = Screen(new FakeRepositoryOperations { Found = [Found("php"), Found("git", "Git"), Found("node", "Node.js")] }, packages);
        await screen.LoadCommand.ExecuteAsync(null);

        Assert.True(screen.ShowsAll);
        Assert.Equal(3, screen.Packages.Count);
        Assert.Equal(Strings.Format(nameof(Strings.Packages_Filter_UpdatesCount), 1), screen.UpdatesFilterText);

        screen.ShowsInstalled = true;
        Assert.Equal(["php", "git"], screen.Packages.Select(row => row.PackageId.Value));

        screen.ShowsUpdates = true;
        var php = Assert.Single(screen.Packages);
        Assert.Equal("8.5.9 \u2192 8.5.14", php.RowVersion);

        // The newer line is offered, and not as an update.
        Assert.True(php.HasNextLine);
        Assert.Contains("8.6.1", php.NextLineText, StringComparison.Ordinal);
        Assert.Contains("8.6.1", screen.NextLineButtonText, StringComparison.Ordinal);
        Assert.Contains("8.5.14", screen.UpdateButtonText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_empty_search_term_lists_every_package_again()
    {
        var screen = Screen(new FakeRepositoryOperations
        {
            Found = [Found("php"), Found("git", "Git")],
        });

        screen.SearchTerm = "git";
        await screen.LoadCommand.ExecuteAsync(null);
        Assert.Single(screen.Packages);

        screen.SearchTerm = string.Empty;
        await screen.LoadCommand.ExecuteAsync(null);

        Assert.Equal(2, screen.Packages.Count);
    }

    [Fact]
    public async Task Choosing_a_package_chooses_a_version_of_that_package_and_nothing_else()
    {
        // A version number means nothing outside the Package that declares it. Carrying the
        // previous selection across would point an installation at a version this Package may
        // also declare and the user never chose.
        var (repositories, packages, versions) = Installed();

        var screen = Screen(repositories, packages, versions: versions);

        await screen.LoadCommand.ExecuteAsync(null);

        Assert.NotNull(screen.SelectedVersion);
        Assert.Equal("8.3.14", screen.SelectedVersion!.Version);
        Assert.Equal("8.3.14", screen.SelectedInstalledVersion);

        screen.SelectedPackage = null;

        Assert.Null(screen.SelectedVersion);
        Assert.Null(screen.SelectedInstalledVersion);
    }

    // ==========================================================================
    // Reading changes nothing
    // ==========================================================================

    [Fact]
    public async Task Opening_the_screen_runs_no_operation()
    {
        // Asserted rather than trusted: the Package Manager double throws on any operation a
        // test has not arranged, so a read that reached one fails here instead of doing it.
        var packages = new FakePackageOperations();
        var planner = new FakePackageOperationPlanner();

        var screen = Screen(new FakeRepositoryOperations { Found = [Found("php")] }, packages, planner);

        await screen.LoadCommand.ExecuteAsync(null);

        Assert.Empty(packages.Repairs);
        Assert.Empty(packages.Installs);
        Assert.Empty(planner.Installs);
        Assert.Single(screen.Packages);
    }

    [Fact]
    public async Task Every_package_in_the_list_is_asked_about_once()
    {
        // Four questions per Package is acceptable only because none of them costs network
        // traffic (`14` §12.2). Asking twice would double that for nothing, and it is the
        // kind of thing that is invisible until a catalog grows.
        var repositories = new FakeRepositoryOperations
        {
            Found = [Found("php"), Found("git", "Git"), Found("mariadb", "MariaDB")],
        };

        var screen = Screen(repositories);

        await screen.LoadCommand.ExecuteAsync(null);

        Assert.Equal(["php", "git", "mariadb"], repositories.VersionQueries.Select(id => id.Value));
    }

    [Fact]
    public async Task The_screens_own_text_is_localized()
    {
        // Nothing user-visible is a literal in a view or a ViewModel — CR-7's answer is that
        // every string this application shows reads as itself in Arabic and in English.
        var screen = Screen();

        await screen.LoadCommand.ExecuteAsync(null);

        Assert.Equal(Strings.Packages_Title, screen.Title);
        Assert.Equal(Strings.Packages_Description, screen.Description);
        Assert.NotEmpty(screen.Title);
        Assert.NotEmpty(screen.Description);
    }

    // ==========================================================================
    // Nothing composes a request except the planner
    // ==========================================================================

    [Fact]
    public async Task An_installation_is_composed_by_the_planner_and_by_nothing_else()
    {
        // Rule 3, `14` §7.2 rule 2: a request names a location, an integrity reference and
        // the work to do, and all three are stated by a declaration — which only the Package
        // Definition layer may read. A screen that produced one itself would have read one.
        var (repositories, packages, versions) = Installed("php", "8.3.14");
        var planner = new FakePackageOperationPlanner();

        var installed = new FakePackageOperations
        {
            Installed = packages.Installed,
            Installing = (request, _) => Task.FromResult(new InstallReport
            {
                PackageId = request.PackageId,
                Version = request.Version,
                Result = OperationResult.Success(),
            }),
        };

        var screen = Screen(repositories, installed, planner, versions);

        await screen.LoadCommand.ExecuteAsync(null);
        await screen.InstallCommand.ExecuteAsync(null);

        var planned = Assert.Single(planner.Installs);

        Assert.Equal(Id("php"), planned.PackageId);
        Assert.Equal("8.3.14", planned.Version);

        // The base directory the application supplies, never a path composed on this screen.
        Assert.Equal(new ScreenPaths().PackagesDirectory, planned.PackagesRoot);

        // And what reached the module is what the planner produced.
        var executed = Assert.Single(installed.Installs);

        Assert.Equal(planned.PackageId, executed.PackageId);
        Assert.Equal(planned.Version, executed.Version);
    }

    [Fact]
    public async Task A_package_with_two_ports_never_gets_the_same_one_twice()
    {
        var repositories = new FakeRepositoryOperations
        {
            Found = [Found("inbox", "Inbox")],
            Versions = new Dictionary<PackageId, IReadOnlyList<AvailableVersion>> { [Id("inbox")] = [Declared("1.0")] },
        };
        var planner = new FakePackageOperationPlanner
        {
            Requires = new DeclaredValues
            {
                Values = [new() { Name = "port", DefaultValue = "8025" }, new() { Name = "mailPort", DefaultValue = "8025" }],
                RequiresDataDirectory = false,
            },
        };
        var packages = new FakePackageOperations { Installing = (_, _) => throw new OperationCanceledException() };
        var screen = Screen(repositories, packages, planner, ports: new FakePortProbe { InUse = [8025] });

        await screen.LoadCommand.ExecuteAsync(null);
        await screen.InstallCommand.ExecuteAsync(null);

        var values = Assert.Single(planner.Installs).SuppliedValues;
        Assert.Equal(("8026", "8027"), (values["port"], values["mailPort"]));
    }

    [Fact]
    public async Task The_address_for_mail_is_shown_with_what_to_do_with_it()
    {
        var (repositories, packages, versions) = Installed();
        var store = new FakePackageConfigurationStore().With(
            new PackageConfiguration
            {
                PackageId = Id("php"),
                Version = "8.3.14",
                DeclarationRevision = "1",
                Values = new Dictionary<string, string> { ["port"] = "8025", ["mailPort"] = "1026" },
            },
            "packages/php/8.3.14");
        var screen = Screen(
            repositories, packages, versions: versions, configuration: store, tools: new FakeWebTools { Pages = { Id("php") } });

        await screen.LoadCommand.ExecuteAsync(null);
        await screen.ShowingPage;

        var mail = Assert.Single(screen.Places, place => place.Value == "127.0.0.1:1026");
        Assert.Contains("MAIL_PORT=1026", mail.Hint, StringComparison.Ordinal);
        Assert.DoesNotContain(screen.Places, place => place.Value == "127.0.0.1:8025");
    }

    [Fact]
    public async Task The_address_for_files_is_shown_with_what_to_do_with_it()
    {
        var (repositories, packages, versions) = Installed("rustfs", "1.1.0");
        var store = new FakePackageConfigurationStore().With(
            new PackageConfiguration
            {
                PackageId = Id("rustfs"),
                Version = "1.1.0",
                DeclarationRevision = "1",
                Values = new Dictionary<string, string> { ["port"] = "9001", ["filesPort"] = "9005" },
            },
            "packages/rustfs/1.1.0");
        var screen = Screen(
            repositories, packages, versions: versions, configuration: store, tools: new FakeWebTools { Pages = { Id("rustfs") } });

        await screen.LoadCommand.ExecuteAsync(null);
        await screen.ShowingPage;

        var files = Assert.Single(screen.Places, place => place.Value == "127.0.0.1:9005");
        Assert.Contains("AWS_ENDPOINT=http://127.0.0.1:9005", files.Hint, StringComparison.Ordinal);

        // Its page asks who is there.
        Assert.Contains(screen.Places, place => place.Kind == PackagePlaceKind.Page && place.Hint.Contains("devserver", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("9000", "9000", null, "9001")]   // the other version has it
    [InlineData("9000", "9500", null, "9500")]
    [InlineData("80", null, null, "80")]
    [InlineData("80", null, 80, "8080")]         // another program has the suggested one
    [InlineData("80", "80", null, "8080")]
    [InlineData("80", "8085", 8085, "8085")]     // typed by the user, who may be about to free it
    public async Task A_taken_port_is_replaced_before_installing(string suggested, string? typed, int? held, string used)
    {
        var (repositories, packages, versions) = Installed("php", "8.3.14");
        var planner = new FakePackageOperationPlanner
        {
            Requires = new DeclaredValues { Values = [new DeclaredValue { Name = "port", DefaultValue = suggested }], RequiresDataDirectory = false },
        };

        var installing = new FakePackageOperations
        {
            Installed = packages.Installed,
            Installing = (request, _) => Task.FromResult(new InstallReport
            {
                PackageId = request.PackageId,
                Version = request.Version,
                Result = OperationResult.Success(),
            }),
        };

        var ports = new FakePortProbe { InUse = held is { } port ? [port] : [] };
        var installedOn = suggested == typed ? suggested : "7000";
        var screen = Screen(repositories, installing, planner, versions, InstalledOnPort(installedOn), ports: ports);

        await screen.LoadCommand.ExecuteAsync(null);
        Assert.Single(screen.RequiredValues).Text = typed ?? suggested;
        await screen.InstallCommand.ExecuteAsync(null);

        Assert.Equal(used, Assert.Single(planner.Installs).SuppliedValues["port"]);
    }

    [Fact]
    public async Task Discovery_can_be_started_with_no_version_chosen_and_is_composed_by_the_planner()
    {
        // CR-17. Discovery answers "is this on the machine already" before a version is
        // decided, so it must not wait on SelectedVersion the way Install does.
        var repositories = new FakeRepositoryOperations { Found = [Found("php")] };
        var planner = new FakePackageOperationPlanner();

        var packages = new FakePackageOperations
        {
            Discovering = (request, _) => Task.FromResult(new DiscoveryOutcome
            {
                PackageId = request.PackageId,
                Found = [],
            }),
        };

        var screen = Screen(repositories, packages, planner);

        await screen.LoadCommand.ExecuteAsync(null);
        screen.SelectedPackage = Assert.Single(screen.Packages);

        Assert.True(screen.DiscoverCommand.CanExecute(null));
        Assert.Null(screen.SelectedVersion);

        await screen.LookingElsewhere;
        await screen.DiscoverCommand.ExecuteAsync(null);

        // Twice: once by itself after the list loaded, and once because the user asked.
        Assert.Equal([Id("php"), Id("php")], planner.Discoveries);
        Assert.Equal([Id("php"), Id("php")], packages.Discoveries.Select(request => request.PackageId));
    }

    private static ProviderRelease Release(string packageId, string version) => new()
    {
        PackageId = Id(packageId),
        Version = version,
        Source = $"https://vendor.example/{version}.zip",
        Hash = new string('a', 64),
    };

    [Fact]
    public async Task Asking_the_providers_says_what_was_found_and_reads_the_list_again()
    {
        var repositories = new FakeRepositoryOperations { Found = [Found("node")] };
        var releases = new FakeProviderReleases
        {
            Checking = () => new ProviderCheck { Added = [Release("node", "24.24.0")], Unread = ["MySQL"] },
        };
        var screen = Screen(repositories, releases: releases);

        await screen.LoadCommand.ExecuteAsync(null);
        var reads = repositories.VersionQueries.Count;

        await screen.CheckVersionsCommand.ExecuteAsync(null);

        Assert.True(repositories.VersionQueries.Count > reads);
        Assert.Contains("1", screen.VersionCheckText, StringComparison.Ordinal);
        Assert.Contains("MySQL", screen.VersionCheckText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_providers_are_asked_by_themselves_only_when_the_last_answer_is_old()
    {
        var now = new DateTimeOffset(2026, 12, 23, 12, 0, 0, TimeSpan.Zero);
        var releases = new FakeProviderReleases();
        var screen = Screen(releases: releases);

        await screen.CheckVersionsWhenDueAsync(now);
        Assert.Equal(1, releases.Checks);

        releases.LastChecked = now - TimeSpan.FromHours(1);
        await screen.CheckVersionsWhenDueAsync(now);
        Assert.Equal(1, releases.Checks);

        releases.LastChecked = now - TimeSpan.FromHours(7);
        await screen.CheckVersionsWhenDueAsync(now);
        Assert.Equal(2, releases.Checks);
    }

    private static FakePackageOperations AlreadyHaving(string packageId, string? version) => new()
    {
        Discovering = (request, _) => Task.FromResult(new DiscoveryOutcome
        {
            PackageId = request.PackageId,
            Found = request.PackageId != Id(packageId)
                ? []
                :
                [
                    new DiscoveredInstallation
                    {
                        Root = @"C:\Program Files\nodejs",
                        ExecutablePath = @"C:\Program Files\nodejs\node.exe",
                        Source = "path",
                        Version = version,
                    },
                ],
        }),
    };

    [Fact]
    public async Task A_package_the_user_installed_themselves_is_shown_without_being_asked_for()
    {
        var repositories = new FakeRepositoryOperations { Found = [Found("node"), Found("git")] };
        var screen = Screen(repositories, AlreadyHaving("node", "26.12.1"));

        await screen.LoadCommand.ExecuteAsync(null);
        await screen.LookingElsewhere;

        var node = screen.Packages.Single(row => row.PackageId == Id("node"));

        Assert.Equal(PackageInstallState.Elsewhere, node.InstallState);
        Assert.Equal(PackageText.InstallState(PackageInstallState.Elsewhere), node.InstallStateText);
        Assert.Equal("26.12.1", node.ShownVersion);
        Assert.Contains(@"C:\Program Files\nodejs", node.ElsewhereNote, StringComparison.Ordinal);

        Assert.Equal(
            PackageInstallState.NotInstalled,
            screen.Packages.Single(row => row.PackageId == Id("git")).InstallState);
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 1)]
    public async Task A_copy_the_user_has_already_is_asked_about_before_another_is_installed(bool isWanted, int installs)
    {
        // It came after the list was read, so only the look before the install can know of it (CR-86).
        var isThere = false;
        var having = AlreadyHaving("node", "26.12.1");
        var packages = new FakePackageOperations
        {
            Discovering = (request, token) => isThere
                ? having.Discovering!(request, token)
                : Task.FromResult(new DiscoveryOutcome { PackageId = request.PackageId, Found = [] }),
            Installing = (_, _) => throw new OperationCanceledException(),
        };
        var repositories = new FakeRepositoryOperations
        {
            Found = [Found("node")],
            Versions = new Dictionary<PackageId, IReadOnlyList<AvailableVersion>> { [Id("node")] = [Declared("26.0.0")] },
        };
        var planner = new FakePackageOperationPlanner();
        var screen = Screen(repositories, packages, planner, dialogs: new FakeDialogService { ConfirmResult = isWanted });
        await screen.LoadCommand.ExecuteAsync(null);
        await screen.LookingElsewhere;
        Assert.Equal(PackageInstallState.NotInstalled, screen.SelectedPackage!.InstallState);

        isThere = true;
        await screen.InstallCommand.ExecuteAsync(null);

        Assert.Equal(installs, planner.Installs.Count);
        Assert.Equal(1, screen.Packages.Count(row => row.InstallState == PackageInstallState.Elsewhere || installs == 1));
    }

    [Fact]
    public async Task A_copy_whose_version_is_unknown_is_still_shown_as_present()
    {
        var screen = Screen(
            new FakeRepositoryOperations { Found = [Found("node")] },
            AlreadyHaving("node", version: null));

        await screen.LoadCommand.ExecuteAsync(null);
        await screen.LookingElsewhere;

        var node = Assert.Single(screen.Packages);

        Assert.Equal(PackageInstallState.Elsewhere, node.InstallState);
        Assert.True(node.HasShownVersion);
    }

    [Fact]
    public async Task A_copy_the_user_installed_can_be_neither_removed_nor_repaired_here()
    {
        // CR-45. This application did not create those files, so finding them must not make
        // them its own to delete.
        var screen = Screen(
            new FakeRepositoryOperations { Found = [Found("node")] },
            AlreadyHaving("node", "26.12.1"));

        await screen.LoadCommand.ExecuteAsync(null);
        await screen.LookingElsewhere;
        screen.SelectedPackage = Assert.Single(screen.Packages);

        Assert.False(screen.SelectedPackage!.HasInstalledVersions);
        Assert.False(screen.RemoveCommand.CanExecute(null));
        Assert.False(screen.RepairCommand.CanExecute(null));
    }

    [Fact]
    public async Task Nothing_can_be_selected_and_discovery_is_not_offered()
    {
        // An empty catalog, not a populated one — Publish auto-selects the sole row when
        // there is exactly one, the same convenience a single-Package catalog gets after any
        // load. Nothing to select is the only case where the button should stay disabled.
        var screen = Screen(new FakeRepositoryOperations { Found = [] });

        await screen.LoadCommand.ExecuteAsync(null);

        Assert.Null(screen.SelectedPackage);
        Assert.False(screen.DiscoverCommand.CanExecute(null));
    }

    [Fact]
    public async Task A_planning_refusal_stops_discovery_before_the_module_is_reached()
    {
        var repositories = new FakeRepositoryOperations { Found = [Found("php")] };
        var planner = new FakePackageOperationPlanner
        {
            RefusesDiscovery = Problem.Error(ProblemCodes.PackageNotInCatalog, "php"),
        };
        var packages = new FakePackageOperations();

        var screen = Screen(repositories, packages, planner);

        await screen.LoadCommand.ExecuteAsync(null);
        screen.SelectedPackage = Assert.Single(screen.Packages);

        await screen.DiscoverCommand.ExecuteAsync(null);

        Assert.Empty(packages.Discoveries);

        var outcome = screen.Outcome;

        Assert.NotNull(outcome);
        Assert.True(outcome!.IsRefused);
    }

    [Fact]
    public async Task Finding_nothing_is_a_complete_answer_and_the_list_is_not_re_read()
    {
        // A Package that is not on the machine is a real answer, not a lesser one — and
        // discovery never changes anything a refresh could reflect.
        var repositories = new FakeRepositoryOperations { Found = [Found("php")] };
        var planner = new FakePackageOperationPlanner();

        var packages = new FakePackageOperations
        {
            Discovering = (request, _) => Task.FromResult(new DiscoveryOutcome
            {
                PackageId = request.PackageId,
                Found = [],
            }),
        };

        var screen = Screen(repositories, packages, planner);

        await screen.LoadCommand.ExecuteAsync(null);
        screen.SelectedPackage = Assert.Single(screen.Packages);

        var readsAfterLoad = repositories.VersionQueries.Count;

        await screen.DiscoverCommand.ExecuteAsync(null);

        var outcome = screen.Outcome;

        Assert.NotNull(outcome);
        Assert.True(outcome!.IsCompleted);
        Assert.Equal(readsAfterLoad, repositories.VersionQueries.Count);
    }

    [Fact]
    public async Task Finding_an_installation_reports_its_version_and_no_path()
    {
        var repositories = new FakeRepositoryOperations { Found = [Found("php")] };
        var planner = new FakePackageOperationPlanner();

        var packages = new FakePackageOperations
        {
            Discovering = (request, _) => Task.FromResult(new DiscoveryOutcome
            {
                PackageId = request.PackageId,
                Found =
                [
                    new DiscoveredInstallation
                    {
                        Root = @"C:\Program Files\php",
                        ExecutablePath = @"C:\Program Files\php\php.exe",
                        Source = "registry",
                        Version = "8.3.14",
                    },
                ],
            }),
        };

        var screen = Screen(repositories, packages, planner);

        await screen.LoadCommand.ExecuteAsync(null);
        screen.SelectedPackage = Assert.Single(screen.Packages);

        await screen.DiscoverCommand.ExecuteAsync(null);

        var outcome = screen.Outcome;

        Assert.NotNull(outcome);
        Assert.True(outcome!.IsCompleted);

        var detail = Assert.Single(outcome.Details);
        Assert.Contains("8.3.14", detail, StringComparison.Ordinal);
        Assert.DoesNotContain(@"C:\", detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_probe_that_could_not_run_is_reported_and_the_answer_is_incomplete()
    {
        var repositories = new FakeRepositoryOperations { Found = [Found("php")] };
        var planner = new FakePackageOperationPlanner();

        var packages = new FakePackageOperations
        {
            Discovering = (request, _) => Task.FromResult(new DiscoveryOutcome
            {
                PackageId = request.PackageId,
                Found = [],
                Problems = [Problem.Error(ProblemCodes.DiscoveryProbeFailed, "php")],
            }),
        };

        var screen = Screen(repositories, packages, planner);

        await screen.LoadCommand.ExecuteAsync(null);
        screen.SelectedPackage = Assert.Single(screen.Packages);

        await screen.DiscoverCommand.ExecuteAsync(null);

        var outcome = screen.Outcome;

        Assert.NotNull(outcome);
        Assert.True(outcome!.IsIncomplete);
        Assert.NotEmpty(outcome.Details);
    }

    [Fact]
    public async Task An_operation_reads_the_installation_record_when_it_runs_and_not_before()
    {
        // Removal and repair act on the record — what this installation actually created, on
        // this machine (§10.4). A record cached with the list would describe an installation
        // that may since have been removed, and the difference is invisible except in when
        // the question is asked.
        var (repositories, packages, versions) = Installed();
        var whenRemoving = 0;

        var removing = new FakePackageOperations
        {
            Installed = packages.Installed,
            Removing = (request, _) =>
            {
                whenRemoving = versions.Queries.Count;

                return Task.FromResult(new RemovalReport
                {
                    PackageId = request.InstallationRecord.PackageId,
                    Version = request.InstallationRecord.Version,
                    Result = OperationResult.Success(),
                });
            },
        };

        var screen = Screen(repositories, removing, versions: versions);

        await screen.LoadCommand.ExecuteAsync(null);

        // Selecting a row reads the record for display, before the operation and again after
        // it. So this counts at the moment of removal: the property under test is that the
        // operation reads it *again*, not that nothing else ever does.
        var beforeOperation = versions.Queries.Count;

        await screen.RemoveCommand.ExecuteAsync(null);

        Assert.Equal(beforeOperation + 1, whenRemoving);
    }

    [Fact]
    public async Task The_record_a_removal_acts_on_is_read_again_rather_than_reused_from_the_display()
    {
        // The distinction the test above turns on, stated on its own. A screen that reused
        // the record it read to show the path would act on an installation that may since
        // have been removed — §10.4, and the reason the display read is deliberately not
        // cached for the operation to borrow.
        var (repositories, packages, versions) = Installed();

        var screen = Screen(repositories, Removing(packages), versions: versions);

        await screen.LoadCommand.ExecuteAsync(null);
        await screen.RemoveCommand.ExecuteAsync(null);
        await screen.RemoveCommand.ExecuteAsync(null);

        // Two operations, two reads on top of whatever the display asked for. A cached
        // record would leave this at the display's count.
        Assert.True(versions.Queries.Count >= 2);
    }

    [Fact]
    public async Task Clearing_a_declared_value_withdraws_removal_and_repair()
    {
        // The guarantee that keeps a defect unreachable rather than fixed. Raised 2026-08-02:
        // the planner's ServiceDefinitionOf resolves a defineService step against the caller's
        // raw supplied values, so an empty {port} would resolve to nothing and the service
        // definition would be captured as null — a removal that could not re-register the
        // service it tore down. It cannot be reached from this screen, because a value the
        // declaration substitutes — the service's port among them — is surfaced as a field,
        // and clearing any field withdraws every protected operation before it can be planned.
        //
        // If this ever fails, the "unreachable" conclusion has stopped being true and the
        // planner's raw-values resolution has become a real defect that needs the fix.
        var (repositories, packages, versions) = Installed();

        // One declared value, pre-filled with its suggestion the way PublishRequiredValues
        // fills every field across every operation. It stands for the service's port.
        var planner = new FakePackageOperationPlanner
        {
            Requires = new DeclaredValues
            {
                Values = [new DeclaredValue { Name = "port", DefaultValue = "9000" }],
                RequiresDataDirectory = false,
            },
        };

        var screen = Screen(repositories, packages, planner, versions: versions);

        await screen.LoadCommand.ExecuteAsync(null);

        var port = Assert.Single(screen.RequiredValues);
        Assert.Equal("9000", port.Text);

        // Pre-filled and installed: both protected operations are offered, so what changes
        // below is the clearing and nothing else.
        Assert.True(screen.RemoveCommand.CanExecute(null));
        Assert.True(screen.RepairCommand.CanExecute(null));

        // The exact keystroke the defect needs: the developer clears the port before removing.
        port.Text = string.Empty;

        // The screen withdraws both, so the disabled button is never clickable and the planner
        // is never handed a dictionary missing the port. The defect stays out of reach.
        Assert.False(screen.RemoveCommand.CanExecute(null));
        Assert.False(screen.RepairCommand.CanExecute(null));
    }

    // ==========================================================================
    // Consent, and what happens when it is withheld
    // ==========================================================================

    [Fact]
    public async Task A_declined_approval_changes_nothing_and_says_nothing()
    {
        // A refusal is an outcome rather than an error (C23), and the pipeline reports it as
        // a cancelled result. The user just answered the question; telling them their own
        // answer back as an outcome is how a confirmation dialog comes to look like a fault.
        var (repositories, packages, versions) = Installed();

        var declined = new FakePackageOperations
        {
            Installed = packages.Installed,
            Installing = (request, _) => Task.FromResult(new InstallReport
            {
                PackageId = request.PackageId,
                Version = request.Version,
                Result = OperationResult.Cancelled(),
            }),
        };

        var screen = Screen(repositories, declined, versions: versions);

        await screen.LoadCommand.ExecuteAsync(null);

        var readsBefore = repositories.VersionQueries.Count;

        await screen.InstallCommand.ExecuteAsync(null);

        Assert.False(screen.HasOutcome);
        Assert.Null(screen.Outcome);
        Assert.False(screen.IsBusy);

        // Nothing changed, so nothing is re-read: a refreshed list would replace the state
        // the user is looking at with an identical one for no reason.
        Assert.Equal(readsBefore, repositories.VersionQueries.Count);
    }

    [Fact]
    public async Task A_cancelled_operation_is_not_reported_as_a_failure()
    {
        // Two ways cancellation arrives, and neither is a failure: a cancelled result from
        // the pipeline, and an OperationCanceledException from a token the user tripped.
        var (repositories, packages, versions) = Installed();

        var cancelled = new FakePackageOperations
        {
            Installed = packages.Installed,
            Installing = (_, _) => throw new OperationCanceledException(),
        };

        var screen = Screen(repositories, cancelled, versions: versions);

        await screen.LoadCommand.ExecuteAsync(null);
        await screen.InstallCommand.ExecuteAsync(null);

        Assert.Null(screen.Outcome);
        Assert.False(screen.HasOutcome);
        Assert.False(screen.IsBusy);
        Assert.Empty(screen.StatusMessage);
    }

    [Fact]
    public async Task No_other_action_can_start_while_one_is_running()
    {
        // One operation at a time, because what the flag guards is the machine rather than
        // the button: two operations on one versioned root would leave the pipeline's restore
        // point protecting one of them.
        var (repositories, packages, versions) = Installed();
        var gate = new TaskCompletionSource<InstallReport>(TaskCreationOptions.RunContinuationsAsynchronously);

        var slow = new FakePackageOperations
        {
            Installed = packages.Installed,
            Installing = (_, _) => gate.Task,
        };

        var screen = Screen(repositories, slow, versions: versions);

        await screen.LoadCommand.ExecuteAsync(null);

        Assert.True(screen.InstallCommand.CanExecute(null));
        Assert.True(screen.RemoveCommand.CanExecute(null));

        var running = screen.InstallCommand.ExecuteAsync(null);

        Assert.True(screen.IsBusy);
        Assert.False(screen.IsIdle);
        Assert.False(screen.InstallCommand.CanExecute(null));
        Assert.False(screen.UpdateCommand.CanExecute(null));
        Assert.False(screen.RemoveCommand.CanExecute(null));
        Assert.False(screen.RepairCommand.CanExecute(null));
        Assert.False(screen.LoadCommand.CanExecute(null));

        // And there is a way out of the wait while it is running, which `13` §11.2 requires
        // of every long operation.
        Assert.True(screen.CancelOperationCommand.CanExecute(null));

        gate.SetResult(new InstallReport
        {
            PackageId = Id("php"),
            Version = "8.3.14",
            Result = OperationResult.Cancelled(),
        });

        await running;

        Assert.False(screen.IsBusy);
        Assert.True(screen.InstallCommand.CanExecute(null));
        Assert.False(screen.CancelOperationCommand.CanExecute(null));
    }

    // ==========================================================================
    // The refusal every user of this build meets
    // ==========================================================================

    [Fact]
    public async Task An_artifact_that_cannot_be_verified_is_explained_and_carries_no_internals()
    {
        // The expected outcome of this capability against the shipped catalog: the user
        // presses Install, approves, and retrieval stops at the integrity index because
        // nobody has published a digest. It is the trust chain working, so it is graded as
        // refused — nothing was changed — rather than as a failure, and the sentence comes
        // from the stable code with no path, no exception text and no code in it (`11`).
        var (repositories, packages, versions) = Installed();

        var refusing = new FakePackageOperations
        {
            Installed = packages.Installed,
            Installing = (request, _) => Task.FromResult(new InstallReport
            {
                PackageId = request.PackageId,
                Version = request.Version,
                Result = OperationResult.Failure(Problem.Error(
                    ProblemCodes.RepositoryIntegrityEntryPlaceholder,
                    component: "php",
                    detail: @"C:\Program Files\DevServer\Content\Integrity\index.json")),
            }),
        };

        var screen = Screen(repositories, refusing, versions: versions);

        await screen.LoadCommand.ExecuteAsync(null);
        await screen.InstallCommand.ExecuteAsync(null);

        var outcome = screen.Outcome;

        Assert.NotNull(outcome);
        Assert.True(outcome!.IsRefused);
        Assert.False(outcome.IsCompleted);
        Assert.False(outcome.IsIncomplete);
        Assert.NotEmpty(outcome.Headline);

        var reason = Assert.Single(outcome.Details);

        Assert.NotEmpty(reason);
        Assert.DoesNotContain(@"C:\", reason, StringComparison.Ordinal);
        Assert.DoesNotContain("index.json", reason, StringComparison.Ordinal);
        Assert.DoesNotContain("Exception", reason, StringComparison.Ordinal);
        Assert.DoesNotContain(
            ProblemCodes.RepositoryIntegrityEntryPlaceholder,
            reason,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_unmet_dependency_refuses_installation_before_anything_is_planned()
    {
        // T-210: apache declares it requires php (`17` §3.3 dependsOn), and the shipped
        // declaration names no version range -- any installed copy would satisfy it, so the
        // only way to see this refusal is for php to be entirely absent, the case arranged
        // here. Checked from the declaration itself, before the planner is ever asked, so
        // nothing on the machine is touched for an installation that could not have worked.
        var (repositories, packages, versions) = Installed("apache", "2.4.58");
        var planner = new FakePackageOperationPlanner();

        var unmetDependency = new FakePackageOperations
        {
            Installed = packages.Installed,
            OwnDependencies = new Dictionary<PackageId, OperationResult<DependencyReport>>
            {
                [Id("apache")] = OperationResult<DependencyReport>.Success(new DependencyReport
                {
                    PackageId = Id("apache"),
                    Unmet =
                    [
                        new UnmetRequirement
                        {
                            Requirement = new PackageRequirement { PackageId = Id("php") },
                            Reason = UnmetReason.NotInstalled,
                            InstalledVersions = [],
                        },
                    ],
                    Conflicts = [],
                }),
            },
        };

        var screen = Screen(repositories, unmetDependency, planner, versions);

        await screen.LoadCommand.ExecuteAsync(null);
        await screen.InstallCommand.ExecuteAsync(null);

        var outcome = screen.Outcome;

        Assert.NotNull(outcome);
        Assert.True(outcome!.IsRefused);
        Assert.False(outcome.IsCompleted);
        Assert.False(outcome.IsIncomplete);
        Assert.NotEmpty(outcome.Headline);
        Assert.NotEmpty(outcome.Details);

        // The core guarantee T-210 exists for: the refusal happens before a plan is even
        // composed, let alone approved -- the same standing CR-28's repair refusal already
        // holds for a missing artifact.
        Assert.Empty(planner.Installs);
        Assert.Empty(unmetDependency.Installs);
    }

    [Fact]
    public async Task A_repair_that_needs_an_artifact_is_refused_before_anything_is_approved()
    {
        // CR-28: repair resolves immediately and retrieves nothing, and every shipped repair
        // re-extracts an archive or re-runs a vendor installer. The refusal happens while
        // planning — before approval, before a restore point — so the module is never
        // reached at all, and that is what this asserts rather than the message.
        var (repositories, packages, versions) = Installed();

        var planner = new FakePackageOperationPlanner
        {
            RefusesRepair = Problem.Error(ProblemCodes.StepArtifactMissing, "php", "extractArchive"),
        };

        var screen = Screen(repositories, packages, planner, versions);

        await screen.LoadCommand.ExecuteAsync(null);
        await screen.RepairCommand.ExecuteAsync(null);

        Assert.Single(planner.Repairs);
        Assert.Empty(packages.Repairs);

        var outcome = screen.Outcome;

        Assert.NotNull(outcome);
        Assert.True(outcome!.IsRefused);
        Assert.NotEmpty(Assert.Single(outcome.Details));
    }

    [Fact]
    public async Task An_update_with_no_verifiable_version_reports_the_reason_rather_than_a_failure()
    {
        // The command stays enabled so the user learns why nothing is offered. What they are
        // told is the module's own reason — "a newer version exists and cannot be verified"
        // is not "you are up to date", and a general failure message would say neither.
        var php = Id("php");
        var (repositories, packages, versions) = Installed();

        var reporting = new FakePackageOperations
        {
            Installed = packages.Installed,
            Updates = new Dictionary<PackageId, UpdateAvailability>
            {
                [php] = new()
                {
                    PackageId = php,
                    InstalledVersion = "8.3.14",
                    Reason = UpdateAvailabilityReason.NewerVersionNotObtainable,
                    Newer = [],
                },
            },
        };

        var planner = new FakePackageOperationPlanner();
        var screen = Screen(repositories, reporting, planner, versions);

        await screen.LoadCommand.ExecuteAsync(null);

        Assert.True(screen.UpdateCommand.CanExecute(null));

        await screen.UpdateCommand.ExecuteAsync(null);

        // Nothing was planned and nothing was run: there is no version to move to.
        Assert.Empty(planner.Updates);
        Assert.Empty(reporting.UpdatesRun);

        var outcome = screen.Outcome;

        Assert.NotNull(outcome);
        Assert.True(outcome!.IsRefused);
        Assert.Equal(screen.SelectedPackage!.UpdateText, Assert.Single(outcome.Details));
    }

    // ==========================================================================
    // What the reports distinguish, kept distinct on screen
    // ==========================================================================

    [Fact]
    public async Task A_removal_that_kept_something_is_not_shown_as_a_clean_success()
    {
        // CR-14 rule 3. Retention is a decision rather than a failure, so the result stays
        // successful — and the screen still has to say the removal was not total, or a user
        // who later finds a data directory on disk deletes it by hand without knowing what
        // it was. The reason is named; the path is not, because a retained path is absolute.
        var (repositories, packages, versions) = Installed();

        var removing = new FakePackageOperations
        {
            Installed = packages.Installed,
            Removing = (request, _) => Task.FromResult(new RemovalReport
            {
                PackageId = request.InstallationRecord.PackageId,
                Version = request.InstallationRecord.Version,
                Result = OperationResult.Success(),
                Retained =
                [
                    new RetainedPath
                    {
                        Path = @"C:\Users\someone\AppData\Local\DevServer\data\php",
                        Reason = RetentionReason.DataDirectory,
                    },
                ],
            }),
        };

        var screen = Screen(repositories, removing, versions: versions);

        await screen.LoadCommand.ExecuteAsync(null);
        await screen.RemoveCommand.ExecuteAsync(null);

        var outcome = screen.Outcome;

        Assert.NotNull(outcome);
        Assert.False(outcome!.IsCompleted);
        Assert.True(outcome.IsIncomplete);
        Assert.False(outcome.IsRefused);

        var kept = Assert.Single(outcome.Details);

        Assert.NotEmpty(kept);
        Assert.DoesNotContain(@"C:\", kept, StringComparison.Ordinal);
        Assert.DoesNotContain("AppData", kept, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_removal_that_left_nothing_behind_is_shown_as_complete()
    {
        // The other half of the distinction. If both read the same, the one above says
        // nothing.
        var (repositories, packages, versions) = Installed();

        var removing = new FakePackageOperations
        {
            Installed = packages.Installed,
            Removing = (request, _) => Task.FromResult(new RemovalReport
            {
                PackageId = request.InstallationRecord.PackageId,
                Version = request.InstallationRecord.Version,
                Result = OperationResult.Success(),
            }),
        };

        var screen = Screen(repositories, removing, versions: versions);

        await screen.LoadCommand.ExecuteAsync(null);
        await screen.RemoveCommand.ExecuteAsync(null);

        Assert.True(screen.Outcome!.IsCompleted);
        Assert.Empty(screen.Outcome.Details);
    }

    [Fact]
    public async Task A_repair_that_ran_without_fixing_anything_is_not_shown_as_a_success()
    {
        // `13` slice 2.13 and the failure mode `07` exists to prevent: a repair reported as
        // successful without checking tells the user to stop investigating a problem that is
        // still there. The paths are named because RepairReport states they are relative to
        // the versioned root and never absolute.
        var (repositories, packages, versions) = Installed();

        var unverified = new FakePackageOperations
        {
            Installed = packages.Installed,
            StillMissing = ["ext/php_openssl.dll"],
        };

        var screen = Screen(repositories, unverified, versions: versions);

        await screen.LoadCommand.ExecuteAsync(null);
        await screen.RepairCommand.ExecuteAsync(null);

        var outcome = screen.Outcome;

        Assert.NotNull(outcome);
        Assert.False(outcome!.IsCompleted);
        Assert.True(outcome.IsIncomplete);
        Assert.Contains("ext/php_openssl.dll", Assert.Single(outcome.Details), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_repair_that_verified_is_shown_as_complete()
    {
        var (repositories, packages, versions) = Installed();

        var screen = Screen(repositories, packages, versions: versions);

        await screen.LoadCommand.ExecuteAsync(null);
        await screen.RepairCommand.ExecuteAsync(null);

        Assert.True(screen.Outcome!.IsCompleted);
    }

    [Fact]
    public async Task An_update_names_what_it_carried_forward_what_it_dropped_and_what_is_still_installed()
    {
        // CR-25 and `17` §4.4. A dropped value is named rather than lost quietly, and the
        // previous version being retained is said outright rather than left to be inferred —
        // it is the property that makes an update safe to attempt.
        var php = Id("php");
        var (repositories, packages, versions) = Installed();

        var updating = new FakePackageOperations
        {
            Installed = packages.Installed,
            Updates = new Dictionary<PackageId, UpdateAvailability>
            {
                [php] = new()
                {
                    PackageId = php,
                    InstalledVersion = "8.3.14",
                    SelectedVersion = "8.4.1",
                    Reason = UpdateAvailabilityReason.UpdateAvailable,
                    Newer = [],
                },
            },
            Updating = (request, _) => Task.FromResult(new UpdateReport
            {
                PackageId = request.Current.PackageId,
                FromVersion = request.Current.Version,
                ToVersion = request.Target.Version,
                Result = OperationResult.Success(),
                CarriedForward = ["port"],
                Dropped = ["legacyTimeout"],
            }),
        };

        var planner = new FakePackageOperationPlanner();
        var screen = Screen(repositories, updating, planner, versions);

        await screen.LoadCommand.ExecuteAsync(null);
        await screen.UpdateCommand.ExecuteAsync(null);

        // Both places, because only the declaration knows which one this Package belongs in.
        var planned = Assert.Single(planner.Updates);
        Assert.Equal("programs", planned.SharedProgramsRoot);

        var outcome = screen.Outcome;

        Assert.NotNull(outcome);

        // Dropped settings are a real loss, so this is not a plain success.
        Assert.True(outcome!.IsIncomplete);

        var text = string.Join("\n", outcome.Details);

        Assert.Contains("port", text, StringComparison.Ordinal);
        Assert.Contains("legacyTimeout", text, StringComparison.Ordinal);

        // The version that is still installed, said rather than inferred.
        Assert.Contains("8.3.14", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public async Task An_update_takes_the_projects_along_and_says_what_became_of_them(bool moved, bool fails)
    {
        var (repositories, packages, versions) = Installed();
        var projects = new FakeProjectUpdates
        {
            WouldMove = ["Blog", "Shop", "Till", "Wiki", "Yard"],
            Outcome = moved
                ? new ProjectsMoved { Moved = ["Blog", "Shop"] }
                : new ProjectsMoved { Staying = ["Blog", "Shop"], Problems = fails ? [Problem.Error(ProblemCodes.ServiceStartFailed)] : [] },
        };
        var updating = new FakePackageOperations
        {
            Installed = packages.Installed,
            Updates = new Dictionary<PackageId, UpdateAvailability>
            {
                [Id("php")] = new()
                {
                    PackageId = Id("php"),
                    InstalledVersion = "8.3.14",
                    SelectedVersion = "8.3.33",
                    Reason = UpdateAvailabilityReason.UpdateAvailable,
                    Newer = [],
                },
            },
            Updating = (request, _) => Task.FromResult(new UpdateReport
            {
                PackageId = request.Current.PackageId,
                FromVersion = request.Current.Version,
                ToVersion = request.Target.Version,
                Result = OperationResult.Success(),
            }),
        };
        var screen = Screen(repositories, updating, versions: versions, projects: projects);

        await screen.LoadCommand.ExecuteAsync(null);
        await screen.ShowingProjects;

        // Said before it is pressed.
        Assert.Contains("Blog, Shop, Till", screen.UpdateProjectsText, StringComparison.Ordinal);
        Assert.Contains("2", screen.UpdateProjectsText, StringComparison.Ordinal);
        Assert.DoesNotContain("Wiki", screen.UpdateProjectsText, StringComparison.Ordinal);

        await screen.UpdateCommand.ExecuteAsync(null);

        Assert.Equal($"php 8.3.14 {Assert.Single(updating.UpdatesRun).Target.Version}", Assert.Single(projects.Moves));
        Assert.Contains("Blog, Shop", screen.Outcome!.Details[0], StringComparison.Ordinal);
        Assert.Equal(fails, screen.Outcome.IsIncomplete);
        Assert.Equal(fails ? 3 : 2, screen.Outcome.Details.Count);
    }

    [Fact]
    public async Task An_update_that_did_not_happen_moves_no_project()
    {
        var (repositories, packages, versions) = Installed();
        var projects = new FakeProjectUpdates();
        var updating = new FakePackageOperations
        {
            Installed = packages.Installed,
            Updates = new Dictionary<PackageId, UpdateAvailability>
            {
                [Id("php")] = new()
                {
                    PackageId = Id("php"),
                    InstalledVersion = "8.3.14",
                    SelectedVersion = "8.3.33",
                    Reason = UpdateAvailabilityReason.UpdateAvailable,
                    Newer = [],
                },
            },
            Updating = (request, _) => Task.FromResult(new UpdateReport
            {
                PackageId = request.Current.PackageId,
                FromVersion = request.Current.Version,
                ToVersion = request.Target.Version,
                Result = OperationResult.Failure(Problem.Error(ProblemCodes.ServiceStartFailed)),
            }),
        };
        var screen = Screen(repositories, updating, versions: versions, projects: projects);

        await screen.LoadCommand.ExecuteAsync(null);
        await screen.UpdateCommand.ExecuteAsync(null);

        Assert.Empty(screen.UpdateProjectsText);
        Assert.Empty(projects.Moves);
    }

    [Fact]
    public async Task A_partial_operation_names_what_ran_and_what_did_not()
    {
        // Rule 13. A caller that knows only "it failed" cannot tell the user what state their
        // environment is now in, and a partial outcome is exactly the state where that
        // matters.
        var (repositories, packages, versions) = Installed();

        var partial = new FakePackageOperations
        {
            Installed = packages.Installed,
            Installing = (request, _) => Task.FromResult(new InstallReport
            {
                PackageId = request.PackageId,
                Version = request.Version,
                Result = OperationResult.Partial(
                    ["1:extractArchive"],
                    ["2:renderTemplate"],
                    Problem.Error(ProblemCodes.StepTemplateWriteFailed, "php")),
            }),
        };

        var screen = Screen(repositories, partial, versions: versions);

        await screen.LoadCommand.ExecuteAsync(null);
        await screen.InstallCommand.ExecuteAsync(null);

        var outcome = screen.Outcome;

        Assert.NotNull(outcome);
        Assert.True(outcome!.IsIncomplete);
        Assert.False(outcome.IsRefused);

        var text = string.Join("\n", outcome.Details);

        Assert.Contains("1:extractArchive", text, StringComparison.Ordinal);
        Assert.Contains("2:renderTemplate", text, StringComparison.Ordinal);
    }

    // ==========================================================================
    // What this build cannot establish — CR-29
    // ==========================================================================

    [Fact]
    public async Task A_removal_is_planned_with_the_dependants_the_Version_Manager_reports()
    {
        // CR-29a closed the gap this section was written against: the dependants are read
        // immediately before the plan and travel on it, so the approval names what the
        // removal breaks. CR-14 rule 5 — named, never used to block — so the removal still
        // proceeds to the approval rather than being refused here.
        var (repositories, packages, _) = Installed();
        var planner = new FakePackageOperationPlanner();

        var versions = new FakeVersionManager
        {
            Installed = new Dictionary<PackageId, IReadOnlyList<InstallationRecord>>
            {
                [Id("php")] = [FakeVersionManager.Record(Id("php"), "8.3.14")],
            },
            DependantsByPackage = new Dictionary<PackageId, IReadOnlyList<PackageId>>
            {
                [Id("php")] = [Id("sample-consumer")],
            },
        };

        var screen = Screen(repositories, Removing(packages), planner, versions);

        await screen.LoadCommand.ExecuteAsync(null);
        await screen.RemoveCommand.ExecuteAsync(null);

        Assert.Equal(
            [Id("sample-consumer")],
            Assert.Single(planner.Removals).Dependants);

        // Nothing is unknown, so the screen says nothing. A standing sentence here would be
        // telling the user this application cannot answer a question it just answered.
        Assert.Empty(screen.RemovalNotice);
    }

    [Fact]
    public async Task A_removal_says_it_cannot_list_what_it_may_break_when_the_declarations_cannot_be_read()
    {
        // The case that stays genuinely unanswerable: installed, but no longer declared, so
        // its requirements cannot be read at all. An empty list and silence would report the
        // reassuring answer in exactly the case where nothing is known.
        var (repositories, packages, _) = Installed();
        var planner = new FakePackageOperationPlanner();

        var versions = new FakeVersionManager
        {
            Installed = new Dictionary<PackageId, IReadOnlyList<InstallationRecord>>
            {
                [Id("php")] = [FakeVersionManager.Record(Id("php"), "8.3.14")],
            },
            DependantsUnknown = true,
        };

        var screen = Screen(repositories, Removing(packages), planner, versions);

        await screen.LoadCommand.ExecuteAsync(null);
        await screen.RemoveCommand.ExecuteAsync(null);

        Assert.NotEmpty(screen.RemovalNotice);

        // Rendered from its stable code, so it reads as itself in both shipped languages and
        // carries neither the code nor a path (§17.3 rule 5).
        Assert.DoesNotContain(
            ProblemCodes.RemovalDependantsUnknown,
            screen.RemovalNotice,
            StringComparison.Ordinal);
        Assert.DoesNotContain(@"C:\", screen.RemovalNotice, StringComparison.Ordinal);

        // Named, never used to block: the removal still ran.
        Assert.Empty(Assert.Single(planner.Removals).Dependants);
    }

    [Fact]
    public async Task A_machine_wide_copy_that_wins_the_search_path_is_reported()
    {
        // CR-32, and the sentence the application owed the user: an installation can succeed
        // and still not be the thing a shell runs. Reported rather than left to be discovered
        // by typing the tool's name and reading an older version number.
        var (repositories, packages, versions) = Installed();

        var userPath = new FakeUserPathRegistry
        {
            Shadow = new ShadowedCommand("php.exe", @"C:\xampp\php", IsMachineWide: true),
        };

        var screen = Screen(repositories, packages, versions: versions, userPath: userPath);

        await screen.LoadCommand.ExecuteAsync(null);

        Assert.True(screen.IsShadowed);

        // Both facts appear, because either alone is unactionable: the command tells them
        // what to type to see it, the directory tells them what to uninstall.
        Assert.Contains("php.exe", screen.ShadowNotice, StringComparison.Ordinal);
        Assert.Contains(@"C:\xampp\php", screen.ShadowNotice, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Nothing_is_said_when_this_installation_is_the_one_that_runs()
    {
        // The ordinary case. A standing warning would train the user to ignore the one that
        // matters.
        var (repositories, packages, versions) = Installed();

        var screen = Screen(repositories, packages, versions: versions);

        await screen.LoadCommand.ExecuteAsync(null);

        Assert.False(screen.IsShadowed);
        Assert.Empty(screen.ShadowNotice);
    }

    [Fact]
    public async Task Switching_to_another_Package_clears_what_the_last_operation_said()
    {
        // The outcome describes the Package it ran against. Carried across a selection change
        // it becomes a report about the Package now on screen — "removed successfully" beside
        // a name nothing was removed from, and nothing on screen says it is stale.
        var (repositories, packages, versions) = Installed();

        var screen = Screen(repositories, Removing(packages), versions: versions);

        await screen.LoadCommand.ExecuteAsync(null);
        await screen.RemoveCommand.ExecuteAsync(null);

        Assert.NotNull(screen.Outcome);

        // A second row, standing in for the user clicking away.
        screen.SelectedPackage = null;

        Assert.Null(screen.Outcome);
    }

    [Fact]
    public async Task An_operation_keeps_its_own_result_through_the_refresh_that_follows_it()
    {
        // The trap the clear above walks into: a completed operation reloads the list and the
        // reload re-selects the row, which is a selection change. Clearing on every change
        // would wipe each operation's result at the moment it produced one.
        var (repositories, packages, versions) = Installed();

        var screen = Screen(repositories, Removing(packages), versions: versions);

        await screen.LoadCommand.ExecuteAsync(null);
        await screen.RemoveCommand.ExecuteAsync(null);

        Assert.NotNull(screen.Outcome);
    }

    /// <summary>Two Packages, the first of which installs when the test says so.</summary>
    private static (PackagesViewModel Screen, TaskCompletionSource<InstallReport> Gate, FakePackageOperations Packages) TwoPackages(
        LiveWork? live = null, FakePackageOperationPlanner? planner = null)
    {
        var gate = new TaskCompletionSource<InstallReport>(TaskCreationOptions.RunContinuationsAsynchronously);

        var packages = new FakePackageOperations
        {
            Installing = async (_, _) => await gate.Task,
        };

        var repositories = new FakeRepositoryOperations
        {
            Found = [Found("first", "First"), Found("second", "Second")],
            Versions = new Dictionary<PackageId, IReadOnlyList<AvailableVersion>>
            {
                [Id("first")] = [Declared("1.0")],
                [Id("second")] = [Declared("2.0")],
            },
        };

        return (Screen(repositories, packages, planner, live: live), gate, packages);
    }

    private static InstallReport InstalledFirst() => new()
    {
        PackageId = Id("first"),
        Version = "1.0",
        Result = OperationResult.Success(),
    };

    [Fact]
    public async Task A_page_that_is_opened_again_shows_the_install_another_one_began()
    {
        SynchronizationContext.SetSynchronizationContext(null);
        var activity = new PackageActivity();
        var live = LiveWorks.Over(new Downloads(), activity);
        var repositories = new FakeRepositoryOperations
        {
            Found = [Found("first", "First"), Found("second", "Second")],
            Versions = new Dictionary<PackageId, IReadOnlyList<AvailableVersion>> { [Id("first")] = [Declared("1.0")], [Id("second")] = [Declared("2.0")] },
        };
        var work = activity.Begin(Id("second"), PackageWorkKind.Install);
        var page = Screen(repositories, live: live);
        page.Attach();
        await page.LoadCommand.ExecuteAsync(null);

        // It is the one that is shown first, and it cannot be begun twice.
        Assert.Equal("Second", page.SelectedPackage!.Name);
        Assert.Equal(Strings.Work_Install, page.SelectedPackage.Progress!.Text);
        Assert.True(page.IsWorkingHere);
        Assert.False(page.InstallCommand.CanExecute(null));
        Assert.True(page.CancelOperationCommand.CanExecute(null));

        // Another one is free, as it was before.
        page.SelectedPackage = page.Packages[0];
        Assert.False(page.IsWorkingHere);
        Assert.True(page.InstallCommand.CanExecute(null));

        page.SelectedPackage = page.Packages[1];
        page.CancelOperationCommand.Execute(null);
        Assert.True(work.Token.IsCancellationRequested);

        var before = page.SelectedPackage;
        work.Dispose();
        Assert.NotSame(before, page.SelectedPackage);
        Assert.False(page.SelectedPackage!.HasProgress);
        Assert.True(page.InstallCommand.CanExecute(null));
    }

    [Fact]
    public async Task What_an_install_came_to_waits_for_the_page_to_be_opened_again()
    {
        var live = LiveWorks.Quiet();
        var (page, gate, _) = TwoPackages(live);
        page.Attach();
        await page.LoadCommand.ExecuteAsync(null);
        var running = page.InstallCommand.ExecuteAsync(null);
        page.Detach();
        gate.SetResult(InstalledFirst());
        await running;

        var (next, _, _) = TwoPackages(live);
        next.Attach();
        await next.LoadCommand.ExecuteAsync(null);
        Assert.Equal("First", next.SelectedPackage!.Name);
        Assert.NotNull(next.Outcome);

        // Once.
        var (last, _, _) = TwoPackages(live);
        last.Attach();
        await last.LoadCommand.ExecuteAsync(null);
        Assert.Null(last.Outcome);
    }

    [Fact]
    public async Task Progress_stays_with_its_own_package_when_another_is_chosen()
    {
        var (screen, gate, _) = TwoPackages();
        await screen.LoadCommand.ExecuteAsync(null);

        var running = screen.InstallCommand.ExecuteAsync(null);
        screen.OperationProgress = new PackageOperationProgress(new RetrievalProgress { BytesReceived = 32, TotalBytes = 100 });

        Assert.True(screen.IsWorkingHere);
        Assert.False(screen.HasElsewhere);

        screen.SelectedPackage = screen.Packages[1];

        Assert.False(screen.IsWorkingHere);
        Assert.Contains("First", screen.ElsewhereText, StringComparison.Ordinal);
        Assert.Equal(32, screen.Packages[0].Progress!.Percent);
        Assert.Null(screen.Packages[1].Progress);

        screen.SelectedPackage = screen.Packages[0];

        Assert.True(screen.IsWorkingHere);
        Assert.False(screen.HasElsewhere);

        gate.SetResult(InstalledFirst());
        await running;

        Assert.False(screen.IsWorkingHere);
        Assert.All(screen.Packages, row => Assert.Null(row.Progress));
    }

    [Fact]
    public async Task A_result_that_arrives_while_another_package_is_chosen_waits_beside_its_own()
    {
        var (screen, gate, _) = TwoPackages();
        await screen.LoadCommand.ExecuteAsync(null);

        var running = screen.InstallCommand.ExecuteAsync(null);
        screen.SelectedPackage = screen.Packages[1];
        gate.SetResult(InstalledFirst());
        await running;

        Assert.Equal("second", screen.SelectedPackage!.PackageId.Value);
        Assert.Null(screen.Outcome);
        Assert.StartsWith("First: ", screen.ElsewhereText, StringComparison.Ordinal);

        screen.SelectedPackage = screen.Packages[0];
        Assert.True(screen.Outcome!.IsCompleted);
        Assert.False(screen.HasElsewhere);

        // Read, so it does not follow the user around.
        screen.SelectedPackage = screen.Packages[1];
        Assert.Null(screen.Outcome);
        Assert.False(screen.HasElsewhere);
    }

    [Fact]
    public async Task Choosing_another_package_does_not_change_the_settings_an_installation_uses()
    {
        var planner = new FakePackageOperationPlanner
        {
            Requires = Suggesting("port", "2222"),
        };

        var (screen, gate, _) = TwoPackages(planner: planner);
        await screen.LoadCommand.ExecuteAsync(null);

        Assert.Single(screen.RequiredValues).Text = "1111";

        // Pressed, and moved on before the plan was made.
        screen.PropertyChanged += (_, changed) =>
        {
            if (changed.PropertyName == nameof(screen.IsBusy) && screen.IsBusy)
            {
                screen.SelectedPackage = screen.Packages[1];
            }
        };

        var running = screen.InstallCommand.ExecuteAsync(null);
        gate.SetResult(InstalledFirst());
        await running;

        var plan = Assert.Single(planner.Installs);
        Assert.Equal("first", plan.PackageId.Value);
        Assert.Equal("1111", plan.SuppliedValues["port"]);
    }

    [Fact]
    public async Task An_installed_page_can_be_opened_from_its_own_details()
    {
        var tools = new FakeWebTools { Pages = { Id("php") } };
        var dialogs = new FakeDialogService();
        var (repositories, packages, versions) = Installed();
        var screen = Screen(repositories, packages, versions: versions, tools: tools, dialogs: dialogs);

        // As a button knows it: asked only when it is told that the answer may have changed.
        var enabled = false;
        screen.OpenPageCommand.CanExecuteChanged += (_, _) => enabled = screen.OpenPageCommand.CanExecute(null);

        await screen.LoadCommand.ExecuteAsync(null);
        await screen.ShowingPage;

        Assert.True(enabled);

        Assert.True(screen.HasPage);
        Assert.Equal("http://page.localhost/", screen.PageAddress);

        await screen.OpenPageCommand.ExecuteAsync(null);

        Assert.Equal([new Uri("http://page.localhost/")], dialogs.OpenedPages);
        Assert.Null(screen.Outcome);

        tools.Opening = OperationResult<Uri>.Failure(Problem.Error(ProblemCodes.WebToolServerMissing));
        await screen.OpenPageCommand.ExecuteAsync(null);

        Assert.True(screen.Outcome!.IsRefused);
        Assert.Contains("nginx", Assert.Single(screen.Outcome.Details), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Nothing_offers_to_open_a_page_that_is_not_installed()
    {
        var (repositories, _, _) = Installed();
        var screen = Screen(repositories, tools: new FakeWebTools { Pages = { Id("php") } });

        await screen.LoadCommand.ExecuteAsync(null);

        Assert.False(screen.HasPage);
        Assert.False(screen.OpenPageCommand.CanExecute(null));
    }

    /// <summary>Package operations that remove successfully, over a given installed set.</summary>
    private static FakePackageOperations Removing(FakePackageOperations packages) => new()
    {
        Installed = packages.Installed,
        Removing = (request, _) => Task.FromResult(new RemovalReport
        {
            PackageId = request.InstallationRecord.PackageId,
            Version = request.InstallationRecord.Version,
            Result = OperationResult.Success(),
        }),
    };

    // ==========================================================================
    // Progress: a retrieval with no known length is not a bar stuck at zero
    // ==========================================================================

    [Fact]
    public void A_retrieval_with_no_known_length_is_shown_as_activity_rather_than_as_zero()
    {
        // RetrievalProgress reports a null total rather than guessing one, "so the
        // presentation layer can show activity without showing a progress bar that is lying
        // about how nearly it is done". A determinate bar would sit at zero for the whole
        // download, which is how a working transfer reads as a hang.
        var progress = new PackageOperationProgress(new RetrievalProgress { BytesReceived = 4096 });

        Assert.True(progress.IsIndeterminate);
        Assert.Equal(0d, progress.Percent);
        Assert.NotEmpty(progress.Text);
    }

    [Fact]
    public void A_retrieval_with_a_known_length_is_shown_as_a_proportion()
    {
        var progress = new PackageOperationProgress(
            new RetrievalProgress { BytesReceived = 25, TotalBytes = 100 });

        Assert.False(progress.IsIndeterminate);
        Assert.Equal(25d, progress.Percent);
        Assert.NotEmpty(progress.Text);
    }

    [Fact]
    public void A_length_of_zero_is_treated_as_no_length_rather_than_as_a_finished_download()
    {
        // A source that answers with a length nothing can be divided by is not a finished
        // transfer, and dividing anyway is how a bar comes to show a percentage of nothing.
        var progress = new PackageOperationProgress(
            new RetrievalProgress { BytesReceived = 0, TotalBytes = 0 });

        Assert.True(progress.IsIndeterminate);
        Assert.Equal(0d, progress.Percent);
    }

    [Fact]
    public void Checking_the_downloaded_file_is_its_own_phase_and_says_so()
    {
        // Separately slow on a large archive. A transfer that appears finished while the
        // application is still hashing looks like a hang.
        var verifying = new PackageOperationProgress(new RetrievalProgress
        {
            BytesReceived = 100,
            TotalBytes = 100,
            Verifying = true,
        });

        var downloading = new PackageOperationProgress(
            new RetrievalProgress { BytesReceived = 100, TotalBytes = 100 });

        Assert.True(verifying.IsIndeterminate);
        Assert.False(downloading.IsIndeterminate);
        Assert.NotEqual(downloading.Text, verifying.Text);
    }

    [Fact]
    public void A_source_that_understates_its_own_length_cannot_drive_the_bar_past_its_end()
    {
        var progress = new PackageOperationProgress(
            new RetrievalProgress { BytesReceived = 500, TotalBytes = 100 });

        Assert.Equal(100d, progress.Percent);
    }

    // ==========================================================================
    // The values a Package's own declaration substitutes — CR-29(b)
    //
    // The distinction every assertion below is about: a value the user has not decided is
    // one this application can see, before it asks them to approve anything. What used to
    // happen is that the operation was approved, started, and then refused during step
    // resolution — consent collected for work that could not be carried out.
    // ==========================================================================

    /// <summary>What a Package that substitutes a port and suggests one reports.</summary>
    private static DeclaredValues Suggesting(string name, string? suggestion, bool hostsData = false) => new()
    {
        Values = [new DeclaredValue { Name = name, DefaultValue = suggestion }],
        RequiresDataDirectory = hostsData,
    };

    [Fact]
    public async Task A_package_that_needs_a_value_offers_it_with_whatever_the_declaration_suggests()
    {
        // The field exists at all, and it arrives filled in. A suggestion the user sees and
        // can change before they approve anything is the difference between a default and a
        // value nobody chose (CR-13).
        var (repositories, packages, versions) = Installed();

        var screen = Screen(
            repositories,
            packages,
            new FakePackageOperationPlanner { Requires = Suggesting("port", "3307") },
            versions);

        await screen.LoadCommand.ExecuteAsync(null);

        var value = Assert.Single(screen.RequiredValues);

        Assert.Equal("port", value.Name);
        Assert.Equal("3307", value.Text);
        Assert.True(value.HasDefault);
        Assert.True(screen.HasRequiredValues);
        Assert.True(screen.AreValuesSupplied);
    }

    [Fact]
    public async Task The_runtime_address_is_offered_from_the_installed_dependency()
    {
        // CR-39. A web server does not ask the developer for a fact the catalog states: the
        // screen offers 127.0.0.1:{the runtime's port} for {runtimeAddress}, taken from the
        // installed dependency's declared service. The declaration itself now suggests none,
        // so the field arrives filled only because the projection offered the address.
        var (repositories, packages, versions) = Installed();

        var runtimeAddresses = new FakeDeclaredRuntimeAddressSource
        {
            Offer = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["runtimeAddress"] = "127.0.0.1:9000",
            },
        };

        var screen = Screen(
            repositories,
            packages,
            new FakePackageOperationPlanner { Requires = Suggesting("runtimeAddress", suggestion: null) },
            versions,
            runtimeAddresses: runtimeAddresses);

        await screen.LoadCommand.ExecuteAsync(null);

        var value = Assert.Single(screen.RequiredValues);

        Assert.Equal("runtimeAddress", value.Name);
        Assert.Equal("127.0.0.1:9000", value.Text);
        Assert.True(value.HasDefault);
        Assert.True(screen.AreValuesSupplied);

        // Offered against what is installed rather than an empty set — the installed row is
        // the dependency whose address is being proposed.
        Assert.NotNull(runtimeAddresses.LastInstalled);
        Assert.Contains(Id("php"), runtimeAddresses.LastInstalled!);
    }

    /// <summary>PHP installed on 9090 and nginx beside it, which asks for <paramref name="wants"/>.</summary>
    private static (PackagesViewModel Screen, FakePackageOperationPlanner Planner, FakePackageOperations Packages) PhpAndNginx(
        DeclaredValues wants, bool nginxInstalled = false)
    {
        var installed = new Dictionary<PackageId, IReadOnlyList<string>> { [Id("php")] = ["8.3.14"] };
        var records = new Dictionary<PackageId, IReadOnlyList<InstallationRecord>>
        {
            [Id("php")] = [FakeVersionManager.Record(Id("php"), "8.3.14")],
        };
        var store = InstalledOnPort("9090");

        if (nginxInstalled)
        {
            var record = FakeVersionManager.Record(Id("nginx"), "1.0");
            installed[Id("nginx")] = ["1.0"];
            records[Id("nginx")] = [record];
            store.With(
                new PackageConfiguration
                {
                    PackageId = record.PackageId,
                    Version = record.Version,
                    Values = new Dictionary<string, string> { ["runtimeAddress"] = "127.0.0.1:9090" },
                    DeclarationRevision = "1",
                },
                record.InstallRoot);
        }

        var packages = new FakePackageOperations
        {
            Installed = installed,
            Installing = (request, _) => Task.FromResult(new InstallReport
            {
                PackageId = request.PackageId,
                Version = request.Version,
                Result = OperationResult.Success(),
            }),
        };
        var planner = new FakePackageOperationPlanner { Requires = wants };

        var screen = Screen(
            new FakeRepositoryOperations
            {
                Found = [Found("php"), Found("nginx", "nginx")],
                Versions = new Dictionary<PackageId, IReadOnlyList<AvailableVersion>>
                {
                    [Id("php")] = [Declared("8.3.14")],
                    [Id("nginx")] = [Declared("1.0")],
                },
            },
            packages,
            planner,
            new FakeVersionManager { Installed = records },
            store,
            runtimeAddresses: new AddressOfPhp());

        return (screen, planner, packages);
    }

    /// <summary>Offers PHP's address to whoever says PHP is installed, as the real one does.</summary>
    private sealed class AddressOfPhp : IDeclaredRuntimeAddressSource
    {
        public IReadOnlyDictionary<string, string> Offered(PackageId packageId, IReadOnlyCollection<PackageId> installed) =>
            installed.Contains(Id("php"))
                ? new Dictionary<string, string> { ["runtimeAddress"] = "127.0.0.1:9090" }
                : new Dictionary<string, string>();
    }

    [Fact]
    public async Task A_search_that_hides_php_does_not_empty_the_address_a_web_server_needs()
    {
        var (screen, _, _) = PhpAndNginx(Suggesting("runtimeAddress", suggestion: null));
        await screen.LoadCommand.ExecuteAsync(null);

        screen.SearchTerm = "nginx";

        Assert.Equal(Id("nginx"), Assert.Single(screen.Packages).PackageId);
        Assert.Equal(Id("nginx"), screen.SelectedPackage!.PackageId);
        Assert.Equal("127.0.0.1:9090", Assert.Single(screen.RequiredValues).Text);
        Assert.True(screen.InstallCommand.CanExecute(null));
    }

    [Fact]
    public async Task Reading_the_list_again_keeps_the_address_of_the_web_server_that_is_open()
    {
        // The chosen row is put in the list before the others, so for a moment it is the only one.
        var (screen, _, _) = PhpAndNginx(Suggesting("runtimeAddress", suggestion: null));
        await screen.LoadCommand.ExecuteAsync(null);
        screen.SelectedPackage = screen.Packages.Single(row => row.PackageId == Id("nginx"));

        await screen.LoadCommand.ExecuteAsync(null);

        Assert.Equal(Id("nginx"), screen.SelectedPackage!.PackageId);
        Assert.Equal("127.0.0.1:9090", Assert.Single(screen.RequiredValues).Text);
        Assert.True(screen.InstallCommand.CanExecute(null));
    }

    [Fact]
    public async Task The_port_of_a_server_the_search_hides_is_not_given_to_another()
    {
        var (screen, planner, _) = PhpAndNginx(Suggesting("port", "9090"));
        await screen.LoadCommand.ExecuteAsync(null);
        screen.SearchTerm = "nginx";

        await screen.InstallCommand.ExecuteAsync(null);

        Assert.Equal("9091", Assert.Single(planner.Installs).SuppliedValues["port"]);
    }

    [Fact]
    public async Task What_still_uses_the_old_port_is_named_even_when_the_search_hides_it()
    {
        var (screen, _, _) = PhpAndNginx(Suggesting("port", "9090"), nginxInstalled: true);
        await screen.LoadCommand.ExecuteAsync(null);
        screen.SearchTerm = "php";
        Assert.Single(screen.Packages);

        Assert.Single(screen.RequiredValues).Text = "9191";
        await screen.SaveSettingsCommand.ExecuteAsync(null);

        Assert.Contains(screen.Outcome!.Details, line => line.Contains("nginx 1.0", StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_runtime_address_field_is_empty_when_the_dependency_offers_nothing()
    {
        // CR-39, the other half: with nothing offered — the runtime not installed, or
        // declaring no service — the field stays empty rather than filled with a fabricated
        // address, and the CR-29b gate holds every operation closed until the developer
        // supplies one. The declaration ships no runtimeAddress suggestion of its own, so
        // there is nothing to fall back to.
        var (repositories, packages, versions) = Installed();

        var screen = Screen(
            repositories,
            packages,
            new FakePackageOperationPlanner { Requires = Suggesting("runtimeAddress", suggestion: null) },
            versions,
            runtimeAddresses: new FakeDeclaredRuntimeAddressSource());

        await screen.LoadCommand.ExecuteAsync(null);

        var value = Assert.Single(screen.RequiredValues);

        Assert.Equal("runtimeAddress", value.Name);
        Assert.Equal(string.Empty, value.Text);
        Assert.False(value.HasDefault);
        Assert.False(value.IsSupplied);
        Assert.False(screen.AreValuesSupplied);
    }

    [Fact]
    public async Task The_offered_runtime_address_is_a_default_the_developer_can_replace()
    {
        // Offered, not imposed (CR-39): a developer may run the runtime somewhere this
        // application did not put it, so the pre-filled address is a starting point they can
        // overwrite — and the value they type is the one that stands.
        var (repositories, packages, versions) = Installed();

        var runtimeAddresses = new FakeDeclaredRuntimeAddressSource
        {
            Offer = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["runtimeAddress"] = "127.0.0.1:9000",
            },
        };

        var screen = Screen(
            repositories,
            packages,
            new FakePackageOperationPlanner { Requires = Suggesting("runtimeAddress", suggestion: null) },
            versions,
            runtimeAddresses: runtimeAddresses);

        await screen.LoadCommand.ExecuteAsync(null);

        var value = Assert.Single(screen.RequiredValues);
        Assert.Equal("127.0.0.1:9000", value.Text);

        value.Text = "127.0.0.1:9100";

        Assert.True(value.IsSupplied);
        Assert.Equal("127.0.0.1:9100", value.Text);
        Assert.True(screen.AreValuesSupplied);
    }

    [Fact]
    public async Task A_package_that_needs_nothing_offers_no_form_at_all()
    {
        // Empty is the answer for most of the shipped catalog, and an empty heading over no
        // controls would invite the user to look for something that is not there.
        var (repositories, packages, versions) = Installed();

        var screen = Screen(repositories, packages, new FakePackageOperationPlanner(), versions);

        await screen.LoadCommand.ExecuteAsync(null);

        Assert.Empty(screen.RequiredValues);
        Assert.False(screen.HasRequiredValues);
        Assert.True(screen.AreValuesSupplied);
    }

    [Fact]
    public async Task No_operation_is_offered_while_a_value_the_package_needs_is_missing()
    {
        // The gate, and the reason it is on the command rather than in the operation.
        // Approval is asked for inside the operation, so a screen that let one start with a
        // value missing would put the question in front of the user and then refuse — which
        // is consent collected for work this application already knew was impossible.
        var (repositories, packages, versions) = Installed();

        var screen = Screen(
            repositories,
            packages,
            new FakePackageOperationPlanner { Requires = Suggesting("port", suggestion: null) },
            versions);

        await screen.LoadCommand.ExecuteAsync(null);

        Assert.False(screen.AreValuesSupplied);
        Assert.False(screen.InstallCommand.CanExecute(null));
        Assert.False(screen.UpdateCommand.CanExecute(null));
        Assert.False(screen.RemoveCommand.CanExecute(null));
        Assert.False(screen.RepairCommand.CanExecute(null));

        // And the moment the user answers, without anything else happening. Re-deciding on
        // the keystroke rather than on the button press is what keeps the control from
        // looking broken to someone who has just filled the field in.
        screen.RequiredValues[0].Text = "3307";

        Assert.True(screen.AreValuesSupplied);
        Assert.True(screen.InstallCommand.CanExecute(null));
        Assert.True(screen.RemoveCommand.CanExecute(null));
        Assert.True(screen.RepairCommand.CanExecute(null));
    }

    [Fact]
    public async Task A_value_cleared_by_the_user_stops_the_operations_again()
    {
        // A field the user emptied is not a decision. Treating blank as supplied because a
        // suggestion once filled it would send an empty port into a configuration file, and
        // the tool would refuse to start with a message pointing nowhere near this screen.
        var (repositories, packages, versions) = Installed();

        var screen = Screen(
            repositories,
            packages,
            new FakePackageOperationPlanner { Requires = Suggesting("port", "3307") },
            versions);

        await screen.LoadCommand.ExecuteAsync(null);

        screen.RequiredValues[0].Text = "   ";

        Assert.False(screen.AreValuesSupplied);
        Assert.False(screen.InstallCommand.CanExecute(null));
    }

    [Fact]
    public async Task What_the_user_filled_in_is_what_the_plan_carries()
    {
        // The whole point of collecting them. A screen that showed the fields and then
        // planned without them would look finished and refuse for a reason the user could
        // see was already answered.
        var (repositories, packages, versions) = Installed();
        var planner = new FakePackageOperationPlanner { Requires = Suggesting("port", "3307") };

        var screen = Screen(repositories, packages, planner, versions);

        await screen.LoadCommand.ExecuteAsync(null);

        screen.RequiredValues[0].Text = " 9000 ";

        await screen.InstallCommand.ExecuteAsync(null);

        var planned = Assert.Single(planner.Installs);

        // Trimmed, because a trailing space in a port is a value no tool accepts and no
        // user can see.
        Assert.Equal("9000", planned.SuppliedValues["port"]);
    }

    [Fact]
    public async Task A_package_that_hosts_data_is_planned_with_somewhere_to_host_it()
    {
        // CR-29b's other half, joined up: the base comes from the application and the
        // per-Package root from the Version Manager, so no path is composed on this screen.
        // Keyed by Package and never by version, which is what leaves an update pointing at
        // the directory the previous version created (CR-14 rule 2).
        var (repositories, packages, versions) = Installed();
        var planner = new FakePackageOperationPlanner
        {
            Requires = Suggesting("port", "3307", hostsData: true),
        };

        var screen = Screen(repositories, packages, planner, versions);

        await screen.LoadCommand.ExecuteAsync(null);
        await screen.InstallCommand.ExecuteAsync(null);

        var planned = Assert.Single(planner.Installs);

        Assert.Equal(Path.Combine("package-data", "php"), planned.DataDirectory);
    }

    [Fact]
    public async Task A_package_that_hosts_no_data_is_planned_without_a_place_to_host_it()
    {
        // Recording a location for a Package that never writes outside its own root would
        // put a path on the installation record that nothing created — and a removal would
        // then announce that it kept a directory that does not exist.
        var (repositories, packages, versions) = Installed();
        var planner = new FakePackageOperationPlanner { Requires = Suggesting("port", "3307") };

        var screen = Screen(repositories, packages, planner, versions);

        await screen.LoadCommand.ExecuteAsync(null);
        await screen.InstallCommand.ExecuteAsync(null);

        Assert.Null(Assert.Single(planner.Installs).DataDirectory);
    }

    [Fact]
    public async Task What_a_package_needs_is_asked_before_anything_is_planned()
    {
        // The ordering CR-29(b) is about. The values have to be known before the user is
        // offered an operation, because they decide whether the operation can run at all —
        // asking afterwards would be asking about work already under way.
        var (repositories, packages, versions) = Installed();
        var planner = new FakePackageOperationPlanner { Requires = Suggesting("port", "3307") };

        var screen = Screen(repositories, packages, planner, versions);

        await screen.LoadCommand.ExecuteAsync(null);

        Assert.NotEmpty(planner.Asked);
        Assert.Empty(planner.Installs);

        // Every operation, not only the one the first button runs. A value only the repair
        // substitutes is collected before the install, so the repair cannot be the
        // operation that discovers it is missing.
        Assert.Equal(
            Enum.GetValues<PackageOperation>(),
            planner.Asked.Where(asked => asked.PackageId == Id("php")).Select(asked => asked.Operation));
    }

    [Fact]
    public async Task An_operation_the_package_does_not_declare_is_not_reported_as_a_condition()
    {
        // Most Packages declare no removal, and an unsupported operation is reported rather
        // than answered (`17` §3.4). Surfacing that report as a notice would put an
        // explanation on screen for the ordinary case, every time a Package is selected.
        var (repositories, packages, versions) = Installed();

        var screen = Screen(
            repositories,
            packages,
            new FakePackageOperationPlanner
            {
                RefusesRequiredValues = Problem.Error(ProblemCodes.PlanOperationNotDeclared, "php", "remove"),
            },
            versions);

        await screen.LoadCommand.ExecuteAsync(null);

        Assert.Empty(screen.RequiredValues);
        Assert.False(screen.HasNotices);
        Assert.Empty(screen.Notices);
    }

    // ==========================================================================
    // Per-installation configuration (T-306; CR-5)
    // ==========================================================================

    [Fact]
    public async Task Selecting_an_installed_version_loads_its_own_configuration()
    {
        var (repositories, packages, versions) = Installed();

        var configuration = new FakePackageConfigurationStore().With(
            new PackageConfiguration
            {
                PackageId = Id("php"),
                Version = "8.3.14",
                Values = new Dictionary<string, string>(StringComparer.Ordinal) { ["port"] = "9000" },
                DeclarationRevision = "1",
            },
            "packages/php/8.3.14");

        var screen = Screen(repositories, packages, versions: versions, configuration: configuration);

        await screen.LoadCommand.ExecuteAsync(null);

        // Selecting the Package selects its newest installed version too (OnSelectedPackageChanged),
        // which is what carries the configuration load along with it.
        screen.SelectedPackage = Assert.Single(screen.Packages);

        Assert.Contains(screen.Places, place => place.Value == "127.0.0.1:9000");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("8080")]
    public async Task An_installed_package_offers_the_settings_it_was_installed_with(string? suggestion)
    {
        // The suggestion would have a repair move the port without saying so, and a blank
        // would withhold the repair and the removal both.
        var (repositories, packages, versions) = Installed();
        var configuration = InstalledOnPort("9090");

        var screen = Screen(
            repositories,
            packages,
            new FakePackageOperationPlanner { Requires = Suggesting("port", suggestion) },
            versions,
            configuration: configuration);

        await screen.LoadCommand.ExecuteAsync(null);

        Assert.Equal("9090", Assert.Single(screen.RequiredValues).Text);
        Assert.True(screen.RemoveCommand.CanExecute(null));
        Assert.True(screen.RepairCommand.CanExecute(null));

        // Reading the list again rebuilds the fields, and what an operation saved since is
        // what they have to show.
        InstalledOnPort("9191", configuration);
        await screen.LoadCommand.ExecuteAsync(null);

        Assert.Equal("9191", Assert.Single(screen.RequiredValues).Text);
    }

    private static FakePackageConfigurationStore InstalledOnPort(
        string port, FakePackageConfigurationStore? store = null) =>
        (store ?? new FakePackageConfigurationStore()).With(
            new PackageConfiguration
            {
                PackageId = Id("php"),
                Version = "8.3.14",
                Values = new Dictionary<string, string>(StringComparer.Ordinal) { ["port"] = port },
                DeclarationRevision = "1",
            },
            "packages/php/8.3.14");

    [Fact]
    public async Task No_configuration_on_disk_reports_rather_than_shows_a_blank_editor()
    {
        // Absent is damage (`07`), not "nothing to show" — every install writes one.
        var (repositories, packages, versions) = Installed();

        var screen = Screen(repositories, packages, versions: versions, configuration: new FakePackageConfigurationStore());

        await screen.LoadCommand.ExecuteAsync(null);

        screen.SelectedPackage = Assert.Single(screen.Packages);

        Assert.NotEqual(string.Empty, screen.PackageConfigurationMessage);

        // Where it is installed is still known, and still useful.
        Assert.Equal("packages/php/8.3.14", Assert.Single(screen.Places).Value);
    }

    // ==========================================================================
    // Changing a setting (CR-59)
    // ==========================================================================

    /// <summary>An installed Package on a port, with a field for it, whose service can be started.</summary>
    private static (PackagesViewModel Screen, FakePackageOperationPlanner Planner, FakePackageOperations Packages,
        FakeServiceOperations Services, FakeDialogService Dialogs) OnPort(
        string port,
        bool running = false,
        FakePortProbe? ports = null,
        FakePackageConfigurationStore? store = null,
        Problem? startRefusal = null)
    {
        var (repositories, packages, versions) = Installed();
        var planner = new FakePackageOperationPlanner { Requires = Suggesting("port", "8080"), WritesSettings = ["packages/php/8.3.14/php.ini"] };
        var dialogs = new FakeDialogService();
        var services = new FakeServiceOperations { Startable = true, StartRefusal = startRefusal }.Declaring(
            versions.Installed[Id("php")][0], running ? ServiceRunState.Running : ServiceRunState.Stopped);

        return (
            Screen(repositories, packages, planner, versions, InstalledOnPort(port, store), ports: ports, dialogs: dialogs, services: services),
            planner, packages, services, dialogs);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_saved_setting_is_applied_without_the_program_and_restarts_what_was_running(bool running)
    {
        var (screen, planner, packages, services, _) = OnPort("9090", running);
        await screen.LoadCommand.ExecuteAsync(null);

        Assert.False(screen.HasChanges);
        Assert.False(screen.SaveSettingsCommand.CanExecute(null));

        Assert.Single(screen.RequiredValues).Text = "9191";

        Assert.True(screen.HasChanges);
        await screen.SaveSettingsCommand.ExecuteAsync(null);

        var plan = Assert.Single(planner.Repairs);
        Assert.True(plan.SettingsOnly);
        Assert.Equal("9191", plan.SuppliedValues["port"]);
        Assert.Single(packages.Repairs);
        Assert.Equal(running ? ["9191"] : [], services.Starts.Select(start => start.Subject.ConfigurationValues["port"]));
        Assert.True(screen.Outcome!.IsCompleted);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_repair_starts_what_was_running_again(bool running)
    {
        var (screen, _, packages, services, _) = OnPort("9090", running);
        await screen.LoadCommand.ExecuteAsync(null);

        await screen.RepairCommand.ExecuteAsync(null);

        Assert.Single(packages.Repairs);
        Assert.Equal(running ? ["9090"] : [], services.Starts.Select(start => start.Subject.ConfigurationValues["port"]));
        Assert.True(screen.Outcome!.IsCompleted);
    }

    [Fact]
    public async Task A_server_that_does_not_start_after_its_repair_is_not_reported_as_done()
    {
        var (screen, _, packages, services, _) = OnPort("9090", running: true, startRefusal: Problem.Error(ProblemCodes.ServicePortInUse));
        packages.OnRepair = () => _ = services.StopAsync(new ServiceSubject
        {
            Installation = FakeVersionManager.Record(Id("php"), "8.3.14"),
            ConfigurationValues = new Dictionary<string, string>(),
        });
        await screen.LoadCommand.ExecuteAsync(null);

        await screen.RepairCommand.ExecuteAsync(null);

        Assert.True(screen.Outcome!.IsIncomplete);
        Assert.Contains(Strings.Packages_Outcome_Repaired_NotRestarted, screen.Outcome.Details);
    }

    [Fact]
    public async Task A_server_that_does_not_start_with_the_new_setting_is_not_reported_as_done()
    {
        var (screen, _, packages, services, _) = OnPort("9090", running: true, startRefusal: Problem.Error(ProblemCodes.ServicePortInUse));
        packages.OnRepair = () => _ = services.StopAsync(new ServiceSubject
        {
            Installation = FakeVersionManager.Record(Id("php"), "8.3.14"),
            ConfigurationValues = new Dictionary<string, string>(),
        });
        await screen.LoadCommand.ExecuteAsync(null);

        Assert.Single(screen.RequiredValues).Text = "9191";
        await screen.SaveSettingsCommand.ExecuteAsync(null);

        Assert.True(screen.Outcome!.IsIncomplete);
        Assert.NotEmpty(screen.Outcome.Details);
    }

    [Fact]
    public async Task Stop_pressed_when_the_settings_were_already_saved_does_not_leave_the_server_down()
    {
        var (screen, _, packages, services, _) = OnPort("9090", running: true);
        await screen.LoadCommand.ExecuteAsync(null);
        packages.OnRepair = () => screen.CancelOperationCommand.Execute(null);

        Assert.Single(screen.RequiredValues).Text = "9191";
        await screen.SaveSettingsCommand.ExecuteAsync(null);

        Assert.Equal("9191", Assert.Single(services.Starts).Subject.ConfigurationValues["port"]);
        Assert.True(screen.Outcome!.IsCompleted);
    }

    [Fact]
    public async Task A_removal_that_was_finished_after_stop_was_pressed_is_not_still_listed_as_installed()
    {
        var (repositories, packages, versions) = Installed();
        var installed = new Dictionary<PackageId, IReadOnlyList<string>>(packages.Installed);
        PackagesViewModel? screen = null;
        var removing = new FakePackageOperations
        {
            Installed = installed,
            Removing = (request, _) =>
            {
                screen!.CancelOperationCommand.Execute(null);
                installed.Clear();
                return Task.FromResult(new RemovalReport
                {
                    PackageId = request.InstallationRecord.PackageId,
                    Version = request.InstallationRecord.Version,
                    Result = OperationResult.Success(),
                    Retained = [],
                    Dependants = [],
                });
            },
        };
        screen = Screen(repositories, removing, versions: versions);
        await screen.LoadCommand.ExecuteAsync(null);

        await screen.RemoveCommand.ExecuteAsync(null);

        Assert.True(screen.Outcome!.IsCompleted);
        Assert.False(Assert.Single(screen.Packages).HasInstalledVersions);
    }

    [Fact]
    public async Task Undo_goes_back_to_what_is_in_use_and_not_to_the_suggestion()
    {
        var (screen, _, _, _, _) = OnPort("9090");
        await screen.LoadCommand.ExecuteAsync(null);

        Assert.False(screen.UndoSettingsCommand.CanExecute(null));
        Assert.Single(screen.RequiredValues).Text = "1";
        screen.UndoSettingsCommand.Execute(null);

        Assert.Equal("9090", Assert.Single(screen.RequiredValues).Text);
        Assert.False(screen.HasChanges);
    }

    [Theory]
    [InlineData("port", "0", false)]
    [InlineData("port", "65536", false)]
    [InlineData("port", "80a", false)]
    [InlineData("port", "65535", true)]
    [InlineData("documentRoot", @"D:\gone", false)]
    [InlineData("documentRoot", @"D:\here", true)]
    [InlineData("runtimeAddress", "9000", false)]
    [InlineData("runtimeAddress", "127.0.0.1:", false)]
    [InlineData("runtimeAddress", "127.0.0.1:9000", true)]
    [InlineData("runtimeAddress", "[::1]:9000", true)]
    [InlineData("somethingNew", "anything", true)]
    public async Task A_value_that_cannot_work_is_said_beside_its_field_and_not_saved(string name, string text, bool usable)
    {
        var (repositories, packages, versions) = Installed();
        var screen = Screen(
            repositories, packages, new FakePackageOperationPlanner { Requires = Suggesting(name, null) }, versions,
            InstalledOnPort("9090"), dialogs: new FakeDialogService { MissingFolders = { @"D:\gone" } });
        await screen.LoadCommand.ExecuteAsync(null);

        var field = Assert.Single(screen.RequiredValues);
        field.Text = text;

        Assert.Equal(usable, !field.HasProblem);
        Assert.Equal(usable, screen.SaveSettingsCommand.CanExecute(null));

        // Never in the way of removing it: a folder deleted by hand would make that impossible.
        Assert.True(screen.RemoveCommand.CanExecute(null));
    }

    [Fact]
    public async Task A_port_somebody_has_is_warned_about_and_can_still_be_chosen()
    {
        var (screen, _, _, _, _) = OnPort("9090", ports: new FakePortProbe { InUse = [9191, 9090], Listener = "somebody" });
        await screen.LoadCommand.ExecuteAsync(null);
        var field = Assert.Single(screen.RequiredValues);

        // Its own port is in use by itself.
        Assert.False(field.HasWarning);

        field.Text = "9191";
        await screen.CheckingPort;

        Assert.Contains("somebody", field.Warning, StringComparison.Ordinal);
        Assert.True(screen.SaveSettingsCommand.CanExecute(null));

        field.Text = "9192";
        await screen.CheckingPort;

        Assert.False(field.HasWarning);
    }

    [Fact]
    public async Task An_installed_runtime_is_offered_and_choosing_it_fills_the_field()
    {
        var (repositories, packages, versions) = Installed();
        var screen = Screen(
            repositories, packages, new FakePackageOperationPlanner { Requires = Suggesting("runtimeAddress", null) }, versions,
            InstalledOnPort("9090"), runtimes: [new RuntimeAddress("PHP 8.5.9", "127.0.0.1:9005")]);
        await screen.LoadCommand.ExecuteAsync(null);
        await screen.ShowingChoices;

        var field = Assert.Single(screen.RequiredValues);
        screen.UseChoiceCommand.Execute(Assert.Single(field.Choices));

        Assert.Equal("127.0.0.1:9005", field.Text);
    }

    [Fact]
    public async Task Each_place_can_be_copied_and_opened_as_what_it_is()
    {
        var (screen, _, _, _, dialogs) = OnPort("9090");
        await screen.LoadCommand.ExecuteAsync(null);

        Assert.Equal(
            [PackagePlaceKind.Text, PackagePlaceKind.File, PackagePlaceKind.Folder],
            screen.Places.Select(place => place.Kind));

        foreach (var place in screen.Places)
        {
            await screen.OpenPlaceCommand.ExecuteAsync(place);
            screen.CopyCommand.Execute(place);
        }

        Assert.Equal(["packages/php/8.3.14/php.ini"], dialogs.OpenedFiles);
        Assert.Equal(["packages/php/8.3.14"], dialogs.OpenedFolders);
        Assert.Equal(screen.Places.Select(place => place.Value), dialogs.Copied);
        Assert.All(screen.Places, place => Assert.True(place.IsCopied));
    }

    private sealed class Runtimes(IReadOnlyList<RuntimeAddress> found) : IRuntimeAddresses
    {
        public Task<IReadOnlyList<RuntimeAddress>> ForAsync(PackageId package, CancellationToken cancellationToken = default) =>
            Task.FromResult(found);
    }

    // ==========================================================================
    // Parts that are turned on one by one (CR-62)
    // ==========================================================================

    private static PackageModule Module(string name, bool byUser = false) =>
        new() { Name = name, IsPresent = true, IsSetByUser = byUser };

    private static PackageModule Downloadable(string? newest, string? present = null) => new()
    {
        Name = "debugger", IsPresent = present is not null, Version = present, Addition = new DeclaredAddition("debugger", "Debugger", newest),
    };

    private static async Task<(PackagesViewModel Screen, FakePackageOperationPlanner Planner)> WithModules(
        string? saved, params PackageModule[] modules)
    {
        var (repositories, packages, versions) = Installed();
        var planner = new FakePackageOperationPlanner { Requires = Suggesting("extensions", "curl,gd") };
        var store = InstalledOnPort("9000");

        if (saved is not null)
        {
            store = store.With(
                new PackageConfiguration
                {
                    PackageId = Id("php"),
                    Version = "8.3.14",
                    Values = new Dictionary<string, string>(StringComparer.Ordinal) { ["port"] = "9000", ["extensions"] = saved },
                    DeclarationRevision = "1",
                },
                "packages/php/8.3.14");
        }

        var screen = Screen(
            repositories, packages, planner, versions, store, services: new FakeServiceOperations(), modules: new Modules(modules));

        await screen.LoadCommand.ExecuteAsync(null);
        await screen.ShowingDetails;

        return (screen, planner);
    }

    [Fact]
    public async Task The_switches_show_what_is_saved_and_a_change_is_saved_like_any_other_setting()
    {
        var (screen, planner) = await WithModules("curl,old", Module("curl"), Module("gd"));

        Assert.Equal([true, false], screen.Modules.Select(module => module.IsOn));
        Assert.False(screen.HasChanges);

        screen.Modules[1].IsOn = true;
        Assert.True(screen.HasChanges);

        await screen.SaveSettingsCommand.ExecuteAsync(null);

        // One this version does not have is kept for the version that does.
        Assert.Equal("curl,old,gd", Assert.Single(planner.Repairs).SuppliedValues["extensions"]);
        Assert.Empty(planner.Repairs[0].ModulesToFetch);
    }

    [Fact]
    public async Task Off_and_on_again_is_no_change()
    {
        var (screen, _) = await WithModules("curl,gd,zip", Module("curl"), Module("gd"), Module("zip"));

        screen.Modules[0].IsOn = false;
        screen.Modules[1].IsOn = false;
        Assert.True(screen.HasChanges);

        screen.Modules[1].IsOn = true;
        screen.Modules[0].IsOn = true;
        Assert.False(screen.HasChanges);
    }

    [Fact]
    public async Task Everything_off_can_be_saved_and_undone()
    {
        var (screen, _) = await WithModules("curl", Module("curl"));

        screen.Modules[0].IsOn = false;
        Assert.True(screen.SaveSettingsCommand.CanExecute(null));

        screen.UndoSettingsCommand.Execute(null);
        Assert.True(screen.Modules[0].IsOn);
        Assert.False(screen.HasChanges);
    }

    [Fact]
    public async Task An_installation_from_before_the_switches_has_nothing_to_save()
    {
        var (screen, _) = await WithModules(saved: null, Module("curl"), Module("gd"), Module("zip"));

        Assert.Equal([true, true, false], screen.Modules.Select(module => module.IsOn));
        Assert.False(screen.HasChanges);
    }

    [Fact]
    public async Task One_the_user_turned_on_in_the_file_is_shown_on_and_cannot_be_switched()
    {
        var (screen, _) = await WithModules("curl", Module("redis", byUser: true));

        var module = Assert.Single(screen.Modules);
        Assert.True(module.IsOn);
        Assert.False(module.CanSwitch);
        Assert.NotEmpty(module.Note);
        Assert.False(screen.HasChanges);
    }

    [Theory]
    [InlineData(null, null, false, false)]
    [InlineData("3.5.3", null, true, true)]
    [InlineData("3.5.3", "3.5.3", true, false)]
    [InlineData(null, "3.5.3", true, false)]
    public async Task One_that_is_downloaded_is_fetched_only_when_it_is_not_there(
        string? newest, string? present, bool switchable, bool fetched)
    {
        var (screen, planner) = await WithModules("curl", Downloadable(newest, present));
        var module = Assert.Single(screen.Additions);

        Assert.Empty(screen.Modules);
        Assert.Equal(switchable, module.CanSwitch);

        if (switchable)
        {
            module.IsOn = true;
            await screen.SaveSettingsCommand.ExecuteAsync(null);

            Assert.Equal(fetched ? ["debugger"] : [], Assert.Single(planner.Repairs).ModulesToFetch);
        }
    }

    [Fact]
    public async Task A_newer_one_is_offered_and_taken_without_another_change()
    {
        var (screen, planner) = await WithModules("curl,debugger", Downloadable("3.6.0", present: "3.5.3"));
        var module = Assert.Single(screen.Additions);

        Assert.True(module.CanFetch);
        Assert.Contains("3.5.3", module.Title, StringComparison.Ordinal);
        Assert.Contains("3.6.0", module.FetchText, StringComparison.Ordinal);
        Assert.False(screen.HasChanges);

        await screen.FetchModuleCommand.ExecuteAsync(module);

        Assert.Equal(["debugger"], Assert.Single(planner.Repairs).ModulesToFetch);
        Assert.True(planner.Repairs[0].SettingsOnly);
    }

    private sealed class Modules(IReadOnlyList<PackageModule> modules) : IPackageModules
    {
        public Task<PackageModules?> ReadAsync(InstallationRecord record, CancellationToken cancellationToken = default) =>
            Task.FromResult<PackageModules?>(modules.Count == 0 ? null : new PackageModules("extensions", modules));
    }

    private sealed class EveryFileIsTheUsers : IUserSettingsFiles
    {
        public IReadOnlyList<string> Among(IReadOnlyList<string> files) => files;
    }

    /// <summary>
    /// The application's locations, without a directory on disk.
    /// </summary>
    /// <remarks>
    /// <see cref="TestAppPaths"/> roots everything inside a temporary directory, which is
    /// right for the stores and unnecessary here: this screen never opens a path, and a test
    /// that created one would be arranging for a file system that nothing under test uses.
    /// Every member throws except the one the screen reads, so a screen that started reaching
    /// for another location fails here rather than quietly working.
    /// </remarks>
    private sealed class ScreenPaths : IAppPaths
    {
        private const string Unreached = "The Packages screen reads only the three package roots.";

        public string PackagesDirectory => "packages";

        // CR-29b: the base a Package's hosted data goes under. Read whenever the planner
        // reports that an operation writes outside its own root — the per-Package root is
        // derived from it by the Version Manager, never composed on the screen.
        public string PackageDataDirectory => "package-data";

        // Read now: every install plan carries both bases, and which one is used is the
        // declaration's decision rather than the screen's (CR-30).
        public string SharedProgramsDirectory => "programs";

        public string ConfigurationDirectory => throw new NotSupportedException(Unreached);

        public string DataDirectory => throw new NotSupportedException(Unreached);

        public string LogDirectory => throw new NotSupportedException(Unreached);

        public string DefaultDownloadDirectory => throw new NotSupportedException(Unreached);

        public string ApplicationSettingsFile => throw new NotSupportedException(Unreached);

        public string OperationalStoreFile => throw new NotSupportedException(Unreached);

        public string InstallationContentDirectory => throw new NotSupportedException(Unreached);

        public OperationResult EnsureDirectories() => throw new NotSupportedException(Unreached);
    }
}
