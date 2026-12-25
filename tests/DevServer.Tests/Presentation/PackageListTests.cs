using DevServer.App.Resources;
using DevServer.App.Services;
using DevServer.App.ViewModels;
using DevServer.Core.Domain;
using DevServer.Core.Modules.PackageManager;
using DevServer.Core.Modules.RepositoryManager;
using DevServer.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DevServer.Tests.Presentation;

/// <summary>Which Packages are listed and which is chosen (CR-75). What the page does with that is asked of the page.</summary>
public sealed class PackageListTests
{
    private static readonly PackageListItem Php = Row("php", "PHP", installed: "8.5.9", update: "8.5.14");
    private static readonly PackageListItem Git = Row("git", "Git", installed: "2.55.0");
    private static readonly PackageListItem Node = Row("node", "Node.js");

    private readonly FakeApplicationSettingsService _settings = new();
    private readonly PackageList _list;

    public PackageListTests() => _list = new PackageList(
        _settings,
        new CopiesElsewhere(new FakePackageOperationPlanner(), new FakePackageOperations(), NullLogger<CopiesElsewhere>.Instance));

    private static PackageId Id(string value) => PackageId.TryCreate(value, out var id) ? id.Value : default;

    private static PackageListItem Row(string id, string name, string? installed = null, string? update = null) => new(
        new PackageSearchResult { PackageId = Id(id), Name = name, Type = PackageType.Runtime, LatestVersion = "1.0", ObtainableVersionCount = 0 },
        new PackageStatus { PackageId = Id(id), State = installed is null ? PackageState.Available : PackageState.Installed, InstalledVersions = installed is null ? [] : [installed] },
        new UpdateAvailability
        {
            PackageId = Id(id), InstalledVersion = installed, SelectedVersion = update,
            Reason = update is null ? UpdateAvailabilityReason.AlreadyNewest : UpdateAvailabilityReason.UpdateAvailable, Newer = [],
        },
        new VersionListing { PackageId = Id(id), Versions = [] });

    private IEnumerable<string> Listed => _list.Packages.Select(row => row.PackageId.Value);

    [Fact]
    public void Something_is_chosen_so_the_detail_is_never_blank_and_nothing_when_there_is_nothing()
    {
        _list.Replace([], previous: null);
        Assert.Null(_list.Selected);
        Assert.False(_list.HasCatalog);
        Assert.False(_list.NothingMatches);

        _list.Replace([Php, Git], previous: null);
        Assert.Same(Php, _list.Selected);
        Assert.True(_list.HasCatalog);
    }

    [Fact]
    public void A_refresh_keeps_the_user_where_they_were_and_chooses_nothing_else_in_between()
    {
        // The rows are rebuilt by a read, so the previous selection can only be found again
        // by identity. Without that, refreshing throws the user back to the top of the list
        // — which is the one thing that makes a refresh button unusable.
        _list.Replace([Php, Git], previous: null);
        _list.Selected = Git;
        var again = Row("git", "Git");
        var chosen = new List<PackageListItem?>();
        _list.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(PackageList.Selected))
            {
                chosen.Add(_list.Selected);
            }
        };

        _list.Replace([Php, again], previous: Id("git"));

        Assert.Equal([again], chosen);
        Assert.Equal(["php", "git"], Listed);
    }

    [Fact]
    public void A_typed_search_term_narrows_the_list_to_matching_packages_also_before_it_is_read()
    {
        _list.SearchTerm = "git";
        _list.Replace([Php, Git, Node], previous: null);
        Assert.Equal(["git"], Listed);

        _list.SearchTerm = string.Empty;
        _list.Replace([Php, Git, Node], previous: null);
        Assert.Equal(3, _list.Packages.Count);
    }

    [Fact]
    public void The_list_follows_what_is_typed_and_the_chosen_row_stays()
    {
        _list.Replace([Php, Git, Node], previous: null);
        _list.Selected = Node;

        _list.SearchTerm = " NODE ";
        Assert.Same(Node, Assert.Single(_list.Packages));
        Assert.Same(Node, _list.Selected);

        _list.SearchTerm = "nothing like it";
        Assert.Empty(_list.Packages);
        Assert.True(_list.NothingMatches);

        // What is hidden is still installed, and still there.
        Assert.Equal(["php", "git"], _list.Installed.Select(row => row.PackageId.Value));

        _list.SearchTerm = string.Empty;
        Assert.Equal(["php", "git", "node"], Listed);
        Assert.False(_list.NothingMatches);
    }

    [Fact]
    public void The_list_can_show_what_is_installed_or_what_has_an_update()
    {
        _list.Replace([Php, Git, Node], previous: null);

        Assert.True(_list.ShowsAll);
        Assert.Equal(3, _list.Packages.Count);
        Assert.Equal(Strings.Format(nameof(Strings.Packages_Filter_UpdatesCount), 1), _list.UpdatesFilterText);

        _list.ShowsInstalled = true;
        Assert.Equal(["php", "git"], Listed);

        _list.ShowsUpdates = true;
        Assert.Equal("8.5.9 \u2192 8.5.14", Assert.Single(_list.Packages).RowVersion);
    }
}
