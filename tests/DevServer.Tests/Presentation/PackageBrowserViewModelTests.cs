using DevServer.App.Presentation;
using DevServer.App.Resources;
using DevServer.App.Services;
using DevServer.App.ViewModels;
using DevServer.Core.Domain;
using DevServer.Core.Modules.PackageManager;
using DevServer.Core.Modules.RepositoryManager;
using DevServer.Core.Results;
using DevServer.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DevServer.Tests.Presentation;

/// <summary>
/// The page that shows the whole catalog under the kind each Package declares.
/// </summary>
/// <remarks>
/// <para>
/// ViewModel-level and window-free, like every screen test here: `14` §7.2 rule 5 keeps
/// user-interface types out of a ViewModel precisely so what a screen decides can be
/// asserted without a dispatcher.
/// </para>
/// <para>
/// <b>Two things are load-bearing and neither is the layout.</b> The first is that the
/// category is the declared <see cref="PackageType"/> and nothing else — a page that
/// classified Packages itself would be per-tool knowledge in the layer furthest from the
/// declarations (Rule 3). The second is that this page and the Packages list obey one
/// visibility rule: they read and write the same preference, and every way they could come
/// to disagree is silent on screen.
/// </para>
/// </remarks>
public sealed class PackageBrowserViewModelTests
{
    private static PackageId Id(string value)
    {
        Assert.True(PackageId.TryCreate(value, out var id));
        return id.Value;
    }

    private static PackageSearchResult Found(string packageId, PackageType type, string? name = null) => new()
    {
        PackageId = Id(packageId),
        Name = name ?? packageId,
        Type = type,
        LatestVersion = "1.0.0",
        ObtainableVersionCount = 0,
    };

    private static PackageBrowserViewModel Page(
        FakeRepositoryOperations? repositories = null,
        FakePackageOperations? packages = null,
        FakePackageOperationPlanner? planner = null,
        FakeApplicationSettingsService? settings = null,
        FakeNavigationService? navigation = null,
        LiveWork? live = null,
        CopiesElsewhere? copies = null) =>
        new(
            repositories ?? new FakeRepositoryOperations(),
            packages ?? new FakePackageOperations(),
            copies ?? new CopiesElsewhere(planner ?? new FakePackageOperationPlanner(), packages ?? new FakePackageOperations(), NullLogger<CopiesElsewhere>.Instance),
            settings ?? new FakeApplicationSettingsService(),
            navigation ?? new FakeNavigationService(),
            live ?? LiveWorks.Quiet(),
            NullLogger<PackageBrowserViewModel>.Instance);

    /// <summary>Every entry on the page, flattened out of its category.</summary>
    private static IReadOnlyList<PackageCatalogEntry> Entries(PackageBrowserViewModel page) =>
        [.. page.Categories.SelectMany(category => category.Entries)];

    // ==========================================================================
    // The category is the declared kind, and nothing on this page decides it
    // ==========================================================================

    [Fact]
    public async Task Each_package_appears_under_the_kind_its_declaration_states()
    {
        var repositories = new FakeRepositoryOperations
        {
            Found =
            [
                Found("php", PackageType.Runtime),
                Found("mariadb", PackageType.DatabaseServer),
                Found("git", PackageType.DevelopmentTool),
            ],
        };

        var page = Page(repositories);

        await page.LoadCommand.ExecuteAsync(null);

        // Asserted against the enum the declaration carries rather than against the heading
        // text: a test that matched on wording would go on passing while the page grouped by
        // a localized string and rearranged itself when the language changed.
        Assert.Equal(
            [PackageType.Runtime, PackageType.DatabaseServer, PackageType.DevelopmentTool],
            page.Categories.Select(category => category.Type));

        Assert.All(page.Categories, category =>
            Assert.All(category.Entries, entry => Assert.Equal(category.Type, entry.Type)));
    }

    [Fact]
    public async Task Categories_follow_the_declared_order_of_the_kinds_rather_than_the_catalog_order()
    {
        // The catalog lists a command line tool first; the page still puts the runtime at the
        // top, because the heading order is the order `03` enumerates the kinds in. Ordering
        // by the catalog would move a whole category the day a declaration was reordered.
        var repositories = new FakeRepositoryOperations
        {
            Found =
            [
                Found("git", PackageType.CommandLineTool),
                Found("php", PackageType.Runtime),
            ],
        };

        var page = Page(repositories);

        await page.LoadCommand.ExecuteAsync(null);

        Assert.Equal(
            [PackageType.Runtime, PackageType.CommandLineTool],
            page.Categories.Select(category => category.Type));
    }

    [Fact]
    public async Task A_kind_nothing_is_declared_for_gets_no_heading()
    {
        // An empty category is a heading that says a kind exists and offers nothing under it,
        // which reads as a list that failed to load rather than as a catalog that declares no
        // web server.
        var repositories = new FakeRepositoryOperations { Found = [Found("php", PackageType.Runtime)] };

        var page = Page(repositories);

        await page.LoadCommand.ExecuteAsync(null);

        Assert.Single(page.Categories);
        Assert.All(page.Categories, category => Assert.NotEmpty(category.Entries));
    }

    [Fact]
    public async Task Each_entry_carries_its_kind_its_description_and_its_install_state_in_words()
    {
        var repositories = new FakeRepositoryOperations { Found = [Found("php", PackageType.Runtime, "PHP")] };
        var packages = new FakePackageOperations
        {
            Installed = new Dictionary<PackageId, IReadOnlyList<string>> { [Id("php")] = ["8.3.14"] },
        };

        var page = Page(repositories, packages);

        await page.LoadCommand.ExecuteAsync(null);

        var entry = Assert.Single(Entries(page));

        Assert.Equal("PHP", entry.Name);

        // The same wording the list screen shows, from the same boundary. Two screens wording
        // one kind separately is how "Runtime" and "Language runtime" come to sit on two
        // pages describing the same Package.
        Assert.Equal(PackageText.Type(PackageType.Runtime), entry.CategoryText);
        Assert.Equal(PackageText.InstallState(PackageInstallState.Installed), entry.InstallStateText);
    }

    // ==========================================================================
    // One visibility rule, shared with the Packages list
    // ==========================================================================

    [Fact]
    public async Task Nothing_is_hidden_from_the_page_that_edits_what_is_hidden()
    {
        // The list screen filters; this page must not. A Package the user hid would otherwise
        // be unreachable from the only control that could bring it back.
        var repositories = new FakeRepositoryOperations
        {
            Found = [Found("php", PackageType.Runtime), Found("git", PackageType.CommandLineTool)],
        };

        var settings = new FakeApplicationSettingsService();
        await settings.UpdateAsync(current => current with { VisiblePackages = ["php"] });

        var page = Page(repositories, settings: settings);

        await page.LoadCommand.ExecuteAsync(null);

        Assert.Equal(2, Entries(page).Count);

        var hidden = Entries(page).Single(entry => entry.PackageId == Id("git"));

        Assert.False(hidden.IsChosen);
    }

    [Fact]
    public async Task An_empty_preference_starts_every_box_ticked()
    {
        // Empty means everything. Boxes starting clear would say "nothing is shown" while the
        // list beside them shows all of them.
        var repositories = new FakeRepositoryOperations
        {
            Found = [Found("php", PackageType.Runtime), Found("git", PackageType.CommandLineTool)],
        };

        var page = Page(repositories);

        await page.LoadCommand.ExecuteAsync(null);

        Assert.All(Entries(page), entry => Assert.True(entry.IsChosen));
    }

    [Fact]
    public async Task An_installed_package_is_ticked_and_cannot_be_unticked()
    {
        // The list shows it whether or not it was chosen, so an enabled box would offer to
        // hide something that will go on appearing — and a display preference would become a
        // way to strand software with no route to update or remove it.
        var repositories = new FakeRepositoryOperations
        {
            Found = [Found("php", PackageType.Runtime), Found("git", PackageType.CommandLineTool)],
        };

        var packages = new FakePackageOperations
        {
            Installed = new Dictionary<PackageId, IReadOnlyList<string>> { [Id("php")] = ["8.3.14"] },
        };

        var settings = new FakeApplicationSettingsService();
        await settings.UpdateAsync(current => current with { VisiblePackages = ["git"] });

        var page = Page(repositories, packages, settings: settings);

        await page.LoadCommand.ExecuteAsync(null);

        var installed = Entries(page).Single(entry => entry.PackageId == Id("php"));

        Assert.True(installed.IsLocked);
    }

    [Fact]
    public async Task Saving_with_everything_ticked_stores_no_preference_at_all()
    {
        // Storing the full list looks identical today and behaves differently tomorrow: it
        // would hide the next Package added to the catalog behind a choice made before that
        // Package existed.
        var repositories = new FakeRepositoryOperations
        {
            Found = [Found("php", PackageType.Runtime), Found("git", PackageType.CommandLineTool)],
        };

        var settings = new FakeApplicationSettingsService();
        var page = Page(repositories, settings: settings);

        await page.LoadCommand.ExecuteAsync(null);
        await page.ApplyChoicesCommand.ExecuteAsync(null);

        Assert.Empty(settings.Current.VisiblePackages);
    }

    [Fact]
    public async Task Saving_a_subset_stores_exactly_what_was_ticked()
    {
        var repositories = new FakeRepositoryOperations
        {
            Found = [Found("php", PackageType.Runtime), Found("git", PackageType.CommandLineTool)],
        };

        var settings = new FakeApplicationSettingsService();
        var page = Page(repositories, settings: settings);

        await page.LoadCommand.ExecuteAsync(null);

        Entries(page).Single(entry => entry.PackageId == Id("git")).IsChosen = false;

        await page.ApplyChoicesCommand.ExecuteAsync(null);

        Assert.Equal(["php"], settings.Current.VisiblePackages);
        Assert.False(page.ChoicesFailed);
        Assert.Equal(Strings.Browse_Saved, page.ChoicesMessage);
    }

    [Fact]
    public async Task An_installed_package_is_stored_as_shown_even_when_its_box_was_cleared()
    {
        // The stored preference has to agree with what the list will actually do. Leaving an
        // installed Package out of it would store a choice the list is going to override, and
        // the disagreement would surface as a box that clears itself on the next read.
        var repositories = new FakeRepositoryOperations
        {
            Found =
            [
                Found("php", PackageType.Runtime),
                Found("git", PackageType.CommandLineTool),
                Found("mariadb", PackageType.DatabaseServer),
            ],
        };

        var packages = new FakePackageOperations
        {
            Installed = new Dictionary<PackageId, IReadOnlyList<string>> { [Id("php")] = ["8.3.14"] },
        };

        var settings = new FakeApplicationSettingsService();
        var page = Page(repositories, packages, settings: settings);

        await page.LoadCommand.ExecuteAsync(null);

        foreach (var entry in Entries(page))
        {
            entry.IsChosen = false;
        }

        await page.ApplyChoicesCommand.ExecuteAsync(null);

        Assert.Equal(["php"], settings.Current.VisiblePackages);
    }

    [Fact]
    public async Task A_preference_that_could_not_be_saved_is_reported_as_not_saved()
    {
        // The failure this catches is a page that says "saved" over a write that was refused,
        // sending the user back to a list that ignores the choice they just made.
        var repositories = new FakeRepositoryOperations { Found = [Found("php", PackageType.Runtime)] };

        var settings = new FakeApplicationSettingsService
        {
            WriteFailure = Problem.Error(ProblemCodes.ConfigurationWriteFailed, component: "test"),
        };

        var page = Page(repositories, settings: settings);

        await page.LoadCommand.ExecuteAsync(null);
        await page.ApplyChoicesCommand.ExecuteAsync(null);

        Assert.True(page.ChoicesFailed);
        Assert.Equal(Strings.Browse_SaveFailed, page.ChoicesMessage);
        Assert.NotEmpty(page.ChoicesReasons);
    }

    // ==========================================================================
    // Loading, empty and unreadable are three answers, not one
    // ==========================================================================

    [Fact]
    public void Nothing_claims_to_have_loaded_before_a_read_has_run()
    {
        var page = Page();

        Assert.False(page.HasLoaded);
        Assert.False(page.IsEmpty);
        Assert.Empty(page.Categories);
    }

    [Fact]
    public async Task A_catalog_that_is_genuinely_empty_says_so()
    {
        var page = Page();

        await page.LoadCommand.ExecuteAsync(null);

        Assert.True(page.HasLoaded);
        Assert.True(page.IsEmpty);
    }

    [Fact]
    public async Task A_catalog_that_could_not_be_consulted_is_not_reported_as_empty()
    {
        // "Nothing is declared" and "the only enabled repository could not answer" leave the
        // same blank page and mean opposite things (`14` §12.1).
        var repositories = new FakeRepositoryOperations
        {
            SearchProblems = [Problem.Warning(ProblemCodes.RepositoryUnavailable, component: "test")],
        };

        var page = Page(repositories);

        await page.LoadCommand.ExecuteAsync(null);

        Assert.False(page.IsEmpty);
        Assert.True(page.HasNotices);
        Assert.NotEmpty(page.Notices);
    }

    // ==========================================================================
    // Navigation
    // ==========================================================================

    [Fact]
    public void The_way_back_is_the_packages_screen()
    {
        var navigation = new FakeNavigationService();

        Page(navigation: navigation).GoBackCommand.Execute(null);

        Assert.Equal([typeof(PackagesViewModel)], navigation.Destinations);
    }

    [Fact]
    public async Task A_package_the_user_installed_themselves_is_shown_as_on_the_computer()
    {
        var page = Page(
            new FakeRepositoryOperations { Found = [Found("node", PackageType.Runtime)] },
            new FakePackageOperations
            {
                Discovering = (request, _) => Task.FromResult(new DiscoveryOutcome
                {
                    PackageId = request.PackageId,
                    Found =
                    [
                        new DiscoveredInstallation
                        {
                            Root = @"C:\Program Files\nodejs",
                            ExecutablePath = @"C:\Program Files\nodejs\node.exe",
                            Source = "path",
                            Version = "26.12.1",
                        },
                    ],
                }),
            });

        await page.LoadCommand.ExecuteAsync(null);
        await page.LookingElsewhere;

        var entry = Assert.Single(Entries(page));

        Assert.Equal(PackageInstallState.Elsewhere, entry.InstallState);
        Assert.False(entry.IsLocked);
    }
}
