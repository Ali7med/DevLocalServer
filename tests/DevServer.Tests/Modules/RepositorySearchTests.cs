using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.RepositoryManager;
using DevServer.Core.Modules.RepositoryManager.Workflow;
using DevServer.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DevServer.Tests.Modules;

/// <summary>
/// Verifies search (T-402) through the module's published contract.
/// </summary>
/// <remarks>
/// The module is built and held as <see cref="IRepositoryOperations"/>: the workflows
/// behind it are internal, and testing through the surface other code must use is what
/// keeps that boundary worth having (§6.14 rule 5a).
/// </remarks>
public sealed class RepositorySearchTests
{
    private static PackageId Id(string value)
    {
        Assert.True(PackageId.TryCreate(value, out var id));
        return id.Value;
    }

    /// <summary>The one place this suite names the fakes' configuration surface.</summary>
    private static IRepositoryOperations Build(
        IReadOnlyList<PackageSummary>? catalog = null,
        IReadOnlyList<RepositoryDefinition>? repositories = null,
        IIntegrityIndex? integrity = null,
        FakeArtifactCache? cache = null,
        bool catalogFails = false) =>
        new RepositoryManagerModule(
            catalogFails
                ? new FakePackageIndexSource { Fails = true }
                : new FakePackageIndexSource { Packages = catalog ?? Catalog() },
            new FakeRepositoryDefinitionStore { Definitions = repositories ?? [Official(), LocalCache()] },
            cache ?? new FakeArtifactCache(),
            integrity ?? StubIntegrityIndex.WithEveryDigestPublished(),
            new FakeArtifactSource(),
            NullLogger<RepositoryManagerModule>.Instance);

    private static RepositoryDefinition Official(bool enabled = true) => new()
    {
        Id = "official",
        Kind = RepositoryKind.Official,
        Enabled = enabled,
    };

    /// <summary>The cache repository, pointed under the system temporary directory.</summary>
    /// <remarks>
    /// No machine-specific path appears in a test file: one that hard-codes a path passes on
    /// the machine it was written on and nowhere else.
    /// </remarks>
    private static RepositoryDefinition LocalCache(bool enabled = true) => new()
    {
        Id = "cache",
        Kind = RepositoryKind.LocalCache,
        Enabled = enabled,
        Directory = Path.Combine(Path.GetTempPath(), "DevServer.Tests", "cache"),
    };

    private static PackageSummary Summary(
        string id,
        string name,
        PackageType type,
        params string[] versions) => new()
        {
            PackageId = Id(id),
            Name = name,
            Type = type,
            Revision = "1",
            Versions =
            [
                .. versions.Select(version => new PackageVersionSummary
                {
                    Version = version,
                    Location = $"https://example.test/{id}-{version}.zip",
                    IntegrityReference = $"{id}-{version}",
                }),
            ],
        };

    /// <summary>
    /// Three entries whose identities and display names deliberately do not overlap.
    /// </summary>
    /// <remarks>
    /// A catalog whose names all contained the same word would let a search that matched on
    /// identity alone, or on name alone, pass both of the tests written to tell them apart.
    /// </remarks>
    private static IReadOnlyList<PackageSummary> Catalog() =>
    [
        Summary("sample-db", "Relational Server", PackageType.DatabaseServer, "8.3.9", "8.3.14"),
        Summary("sample-web", "Front Door", PackageType.WebServer, "2.4.0"),
        Summary("sample-runtime", "Scripting Engine", PackageType.Runtime, "1.0.0"),
    ];

    private static SearchRequest Term(string term) => new() { Term = term };

    /// <summary>A cache reporting one version of one Package as already present.</summary>
    /// <remarks>
    /// Presence only. The cache contract cannot say an artifact is usable and neither can
    /// this: retrieval verifies a cache hit against the same shipped index as a download
    /// (§12.6), so a double that could mark something "valid" would be offering a
    /// guarantee no code in the solution makes.
    /// </remarks>
    private static FakeArtifactCache Holding(string id, string version)
    {
        var cache = new FakeArtifactCache();
        cache.MarkPresent(Id(id), version);

        return cache;
    }

    // ---- matching ----

    [Fact]
    public async Task An_empty_term_returns_everything()
    {
        // The first thing a user does with a package list is look at it, so an empty search
        // box has to mean "show me" rather than "show me nothing".
        var outcome = await Build().SearchAsync(new SearchRequest());

        Assert.Equal(3, outcome.Found.Count);
    }

    [Fact]
    public async Task A_term_matches_on_identity()
    {
        var outcome = await Build().SearchAsync(Term("sample-web"));

        Assert.Equal([Id("sample-web")], outcome.Found.Select(result => result.PackageId));
    }

    [Fact]
    public async Task A_term_matches_on_the_display_name()
    {
        // The name is what the user can see, and matching identity alone would hide a
        // Package from someone searching for the only string the screen ever showed them.
        var outcome = await Build().SearchAsync(Term("Front Door"));

        Assert.Equal([Id("sample-web")], outcome.Found.Select(result => result.PackageId));
    }

    [Theory]
    [InlineData("RELATIONAL")]
    [InlineData("relational")]
    [InlineData("lation")]
    public async Task A_term_matches_case_insensitively_and_as_a_substring(string term)
    {
        // Exact, case-sensitive matching makes a search box that only works once you
        // already know the answer.
        var outcome = await Build().SearchAsync(Term(term));

        Assert.Equal([Id("sample-db")], outcome.Found.Select(result => result.PackageId));
    }

    [Fact]
    public async Task A_term_that_matches_nothing_returns_nothing()
    {
        var outcome = await Build().SearchAsync(Term("absent"));

        Assert.Empty(outcome.Found);
    }

    [Fact]
    public async Task The_type_filter_narrows_the_result()
    {
        var outcome = await Build().SearchAsync(new SearchRequest { Type = PackageType.WebServer });

        Assert.Equal([Id("sample-web")], outcome.Found.Select(result => result.PackageId));
    }

    [Fact]
    public async Task The_type_filter_and_the_term_are_both_applied()
    {
        // Either one alone would match here. A filter that replaced the term, or a term
        // that ignored the filter, would pass a test that used only one of them.
        var matching = await Build().SearchAsync(new SearchRequest
        {
            Term = "sample",
            Type = PackageType.Runtime,
        });

        Assert.Equal([Id("sample-runtime")], matching.Found.Select(result => result.PackageId));

        var conflicting = await Build().SearchAsync(new SearchRequest
        {
            Term = "Front Door",
            Type = PackageType.Runtime,
        });

        Assert.Empty(conflicting.Found);
    }

    // ---- what a result carries ----

    [Fact]
    public async Task A_result_carries_the_newest_declared_version()
    {
        // Declared, not obtainable: the catalog offers 8.3.14 whether or not it can be had
        // today. And "8.3.9" sorts after "8.3.14" as text, so a list ordered as strings
        // would name the older version as the latest one.
        var outcome = await Build().SearchAsync(Term("sample-db"));

        Assert.Equal("8.3.14", outcome.Found[0].LatestVersion);
    }

    [Fact]
    public async Task A_result_counts_the_versions_that_can_actually_be_obtained()
    {
        var outcome = await Build().SearchAsync(Term("sample-db"));

        Assert.Equal(2, outcome.Found[0].ObtainableVersionCount);
    }

    [Fact]
    public async Task A_package_whose_digests_are_all_placeholders_is_listed_with_a_count_of_zero()
    {
        // Today's shipped state for every Package. Listed, because the catalog does offer
        // it — and counted at zero, because a list that looked installable and refused at
        // the last step is the worse of the two answers.
        var outcome = await Build(integrity: StubIntegrityIndex.WithNoDigestPublished())
            .SearchAsync(Term("sample-db"));

        Assert.Equal("8.3.14", outcome.Found[0].LatestVersion);
        Assert.Equal(0, outcome.Found[0].ObtainableVersionCount);
    }

    [Fact]
    public async Task A_cached_version_counts_as_obtainable_with_the_official_repository_disabled()
    {
        // The count is "what can be had right now", and offline is a state in which
        // something can still be had (§12.6).
        var outcome = await Build(
            repositories: [Official(enabled: false), LocalCache()],
            cache: Holding("sample-db", "8.3.14"))
            .SearchAsync(Term("sample-db"));

        Assert.Equal(1, outcome.Found[0].ObtainableVersionCount);
    }

    // ---- repository status ----

    [Fact]
    public async Task A_disabled_repository_is_reported_as_disabled_and_not_as_unreachable()
    {
        // Disabled is a choice and unreachable is a condition. A report that merged them
        // would tell the user their network had failed when they had switched the
        // repository off themselves — so the two fields are asserted separately.
        var outcome = await Build(repositories: [Official(enabled: false), LocalCache()])
            .SearchAsync(new SearchRequest());

        var official = outcome.Repositories.Single(status => status.Kind == RepositoryKind.Official);

        Assert.False(official.Enabled);
        Assert.True(official.Reachable);
        Assert.Null(official.Problem);
    }

    [Fact]
    public async Task Every_configured_repository_is_reported_whether_or_not_it_is_consulted()
    {
        var outcome = await Build(repositories: [Official(enabled: false), LocalCache(enabled: false)])
            .SearchAsync(new SearchRequest());

        Assert.Equal(["official", "cache"], outcome.Repositories.Select(status => status.Id));
    }

    [Fact]
    public async Task The_same_status_is_reported_by_the_search_and_by_the_status_query()
    {
        // One computation behind both. Two would disagree the day one of them learned about
        // a repository kind the other had not, and the screen would show a repository as
        // available in one panel and switched off in another.
        var module = Build(repositories: [Official(enabled: false), LocalCache()]);

        var fromSearch = await module.SearchAsync(new SearchRequest());
        var fromQuery = await module.RepositoriesAsync();

        Assert.Equal(fromSearch.Repositories, fromQuery);
    }

    [Fact]
    public async Task A_catalog_that_cannot_be_read_is_reported_and_still_carries_repository_status()
    {
        // "Nothing found" and "nothing found because the catalog could not be read" look
        // identical to a user and mean opposite things. An empty success here would be this
        // application making a statement about the catalog that it was unable to make.
        var outcome = await Build(catalogFails: true).SearchAsync(new SearchRequest());

        Assert.Empty(outcome.Found);
        Assert.NotEmpty(outcome.Problems);
        Assert.Equal(2, outcome.Repositories.Count);

        var official = outcome.Repositories.Single(status => status.Kind == RepositoryKind.Official);

        Assert.True(official.Enabled);
        Assert.False(official.Reachable);
    }
}
