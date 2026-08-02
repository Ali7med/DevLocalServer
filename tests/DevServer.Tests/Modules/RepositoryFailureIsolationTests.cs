using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.RepositoryManager;
using DevServer.Core.Modules.RepositoryManager.Workflow;
using DevServer.Core.Results;
using DevServer.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DevServer.Tests.Modules;

/// <summary>
/// Verifies failure isolation (T-404, slice 4.4): a repository that cannot answer is
/// reported by name, and the repositories that can still do.
/// </summary>
/// <remarks>
/// <para>
/// The unavailable repository here is <b>genuinely</b> unavailable — its backing throws,
/// or gives up after waiting. A double that politely answered "nothing here" would leave a
/// caller with no failure to survive, and the property under test would be satisfied by
/// code that handles no failure at all.
/// </para>
/// <para>
/// Everything is asserted through <see cref="IRepositoryOperations"/>. The consultation
/// that does the isolating is internal, and a test that reached past the boundary would
/// stop protecting it (§6.14 rule 5a).
/// </para>
/// <para>
/// <b>What `06` settles, and what this suite reads into it.</b> `06`'s Repository
/// Availability clause says an unavailable repository is notified to the user, and that
/// one repository's failure must not corrupt previously installed Packages. It does not say
/// in terms that the others must still answer. That reading is taken because §12.4 calls
/// unavailability "a reported condition, not a failure of the application", which has no
/// content if the condition ends the operation — and because §13.1 rule 4 already settles
/// the identical question for diagnostics.
/// </para>
/// <para>
/// <b>Isolation runs in one direction, and the suite says so rather than hiding it.</b> The
/// Official Repository <em>is</em> the shipped catalog (CR-6) and it is the only source of
/// what exists, so when it cannot be read there is nothing for any other repository to have
/// results about. What is required of that case — and asserted below — is that it is
/// reported, named, and does not throw.
/// </para>
/// </remarks>
public sealed class RepositoryFailureIsolationTests
{
    private static PackageId Id(string value)
    {
        Assert.True(PackageId.TryCreate(value, out var id));
        return id.Value;
    }

    /// <summary>The one place this suite names the fakes' configuration surface.</summary>
    private static IRepositoryOperations Build(
        FakeArtifactCache cache,
        IReadOnlyList<PackageSummary>? catalog = null,
        IReadOnlyList<RepositoryDefinition>? repositories = null,
        Exception? catalogUnavailable = null) =>
        new RepositoryManagerModule(
            new FakePackageIndexSource
            {
                Packages = catalog ?? Catalog(),
                Unavailable = catalogUnavailable,
            },
            new FakeRepositoryDefinitionStore { Definitions = repositories ?? ThreeRepositories() },
            cache,
            StubIntegrityIndex.WithEveryDigestPublished(),
            new FakeArtifactSource(),
            NullLogger<RepositoryManagerModule>.Instance);

    /// <summary>
    /// Three configured repositories: the official one, and two local caches.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Three, because one repository failing is only interesting when there are others to
    /// keep answering. The definitions file permits any number with distinct identifiers,
    /// and the store validates them per kind rather than by count.
    /// </para>
    /// <para>
    /// <b>Both cache repositories rest on the same backing, and that is the build, not the
    /// test.</b> CR-6 answers that the Local Cache Repository is the application's own
    /// download directory — one directory behind one cache contract — so a definition of
    /// that kind cannot be individually up or down today. When the cache cannot answer,
    /// both of them are named, which is the honest report: telling the user one of their
    /// two cache repositories is healthy would be an invention.
    /// </para>
    /// </remarks>
    private static IReadOnlyList<RepositoryDefinition> ThreeRepositories() =>
    [
        new RepositoryDefinition
        {
            Id = "local-cache",
            Kind = RepositoryKind.LocalCache,
            Enabled = true,
            Directory = Path.Combine(Path.GetTempPath(), "DevServer.Tests", "cache"),
        },
        new RepositoryDefinition
        {
            Id = "archive-cache",
            Kind = RepositoryKind.LocalCache,
            Enabled = true,
            Directory = Path.Combine(Path.GetTempPath(), "DevServer.Tests", "archive"),
        },
        new RepositoryDefinition
        {
            Id = "official",
            Kind = RepositoryKind.Official,
            Enabled = true,
        },
    ];

    private static IReadOnlyList<PackageSummary> Catalog() =>
    [
        FakePackageIndexSource.Summary("sample-db", PackageType.DatabaseServer, "2.0.0", "1.0.0"),
        FakePackageIndexSource.Summary("sample-web", PackageType.WebServer, "1.4.0"),
    ];

    /// <summary>A cache that has gone away rather than one that is empty.</summary>
    private static FakeArtifactCache Down(Exception? failure = null) =>
        new() { Unavailable = failure ?? new IOException("The network path was not found.") };

    private static IReadOnlyList<Problem> UnavailableProblems(IReadOnlyList<Problem> problems) =>
        [.. problems.Where(problem => problem.Code == ProblemCodes.RepositoryUnavailable)];

    // ---- one repository down, the others still answer ----

    [Fact]
    public async Task A_search_across_three_repositories_still_returns_results_when_one_is_down()
    {
        // The whole point of the slice's failure clause. Before this, a cache backed by a
        // share that had gone away took the search with it: the user got an exception where
        // a package list should have been, and every Package the remaining repositories
        // could still offer disappeared with it.
        var outcome = await Build(Down()).SearchAsync(new SearchRequest());

        Assert.Equal(2, outcome.Found.Count);
        Assert.NotEmpty(UnavailableProblems(outcome.Problems));
    }

    [Fact]
    public async Task Version_listing_across_three_repositories_still_lists_every_version_when_one_is_down()
    {
        var listing = await Build(Down()).VersionsAsync(Id("sample-db"));

        Assert.Equal(["2.0.0", "1.0.0"], listing.Versions.Select(version => version.Version));

        // Still obtainable, because the repository that can supply them answered. A cache
        // that cannot be consulted costs the user nothing here beyond a download it might
        // have spared them.
        Assert.All(listing.Versions, version =>
            Assert.Equal(VersionAvailability.Obtainable, version.Availability));
    }

    [Fact]
    public async Task The_repository_that_could_not_answer_is_named()
    {
        // "A repository is unavailable" satisfies the letter of `06` and leaves the user
        // with nothing to act on. The identifier is the one thing they configured, so it is
        // the one thing the report has to carry.
        var listing = await Build(Down()).VersionsAsync(Id("sample-db"));

        Assert.Equal(
            ["archive-cache", "local-cache"],
            UnavailableProblems(listing.Problems)
                .Select(problem => problem.Component)
                .OrderBy(component => component, StringComparer.Ordinal));
    }

    [Fact]
    public async Task The_repositories_that_answered_are_not_reported_as_unavailable()
    {
        // Isolation is only worth having if it is selective. A report that marked everything
        // unreachable the moment anything failed would be indistinguishable from no
        // isolation at all, and it would send the user to look at a repository that worked.
        var outcome = await Build(Down()).SearchAsync(new SearchRequest());

        var official = outcome.Repositories.Single(status => status.Kind == RepositoryKind.Official);

        Assert.True(official.Reachable);
        Assert.Null(official.Problem);

        Assert.All(
            outcome.Repositories.Where(status => status.Kind == RepositoryKind.LocalCache),
            status =>
            {
                Assert.False(status.Reachable);
                Assert.Equal(ProblemCodes.RepositoryUnavailable, status.Problem?.Code);
                Assert.Equal(status.Id, status.Problem?.Component);
            });
    }

    [Fact]
    public async Task A_repository_that_is_down_is_still_reported_as_switched_on()
    {
        // Disabled is a choice and unreachable is a condition, and they stay separate even
        // when the condition is the one that failed. Reporting a broken cache as switched
        // off would send the user to turn on something that is already on.
        var outcome = await Build(Down()).SearchAsync(new SearchRequest());

        Assert.All(
            outcome.Repositories.Where(status => status.Kind == RepositoryKind.LocalCache),
            status => Assert.True(status.Enabled));
    }

    [Theory]
    [InlineData("io")]
    [InlineData("timeout")]
    [InlineData("access")]
    public async Task A_repository_that_fails_in_any_way_is_reported_the_same_way(string shape)
    {
        // A share that is gone, a share that never answers, and a share that refuses are
        // three different exceptions and one situation for the user: that repository cannot
        // be consulted right now. Handling only the shape a developer happened to think of
        // is how isolation survives the test suite and not the machine.
        Exception failure = shape switch
        {
            "io" => new IOException("The network path was not found."),
            "timeout" => new TimeoutException("The operation timed out."),
            _ => new UnauthorizedAccessException("Access to the path is denied."),
        };

        var listing = await Build(Down(failure)).VersionsAsync(Id("sample-db"));

        Assert.Equal(2, listing.Versions.Count);
        Assert.Equal(2, UnavailableProblems(listing.Problems).Count);
    }

    [Fact]
    public async Task An_unavailable_repository_is_asked_once_rather_than_once_per_version()
    {
        // A cache that failed on the first version will fail on the fortieth. Asking again
        // multiplies one condition into forty identical reports and pays the same timeout
        // for each — which is how a single unreachable share turns a package screen into a
        // minute of waiting.
        var cache = Down(new TimeoutException("The operation timed out."));

        await Build(
            cache,
            catalog: [FakePackageIndexSource.Summary("sample-db", PackageType.DatabaseServer, "3.0.0", "2.0.0", "1.0.0")])
            .VersionsAsync(Id("sample-db"));

        Assert.Single(cache.Queries);
    }

    // ---- the failure is reported, not swallowed and not thrown ----

    [Fact]
    public async Task An_unavailable_repository_is_reported_rather_than_swallowed()
    {
        // The failure mode this whole slice exists against is the quiet one: a cache that
        // cannot be read looks exactly like a cache with nothing in it, the search succeeds,
        // and every install is a fresh download that nobody can explain.
        var listing = await Build(Down()).VersionsAsync(Id("sample-db"));

        Assert.NotEmpty(listing.Problems);
        Assert.All(
            UnavailableProblems(listing.Problems),
            problem => Assert.Equal(ProblemSeverity.Error, problem.Severity));
    }

    [Fact]
    public async Task Cancellation_is_not_reported_as_an_unavailable_repository()
    {
        // A user closing a screen is not a broken repository, and a report that said so
        // would look permanent and would name a repository that was working perfectly well.
        var cache = Down(new OperationCanceledException());

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => Build(cache).VersionsAsync(Id("sample-db")));
    }

    // ---- when the failing repository is the one that says what exists ----

    [Fact]
    public async Task An_unavailable_official_repository_is_reported_and_named_rather_than_thrown()
    {
        // The Official Repository is the shipped catalog (CR-6), and it is the sole source
        // of what exists — so nothing is listed when it cannot be read, whichever other
        // repositories are up. What `06` still requires, and what is asserted here, is that
        // the condition is reported, named, and does not become an exception the user meets
        // instead of a screen.
        var outcome = await Build(new FakeArtifactCache(), catalogUnavailable: new IOException("unreadable"))
            .SearchAsync(new SearchRequest());

        Assert.Empty(outcome.Found);

        var reported = UnavailableProblems(outcome.Problems);

        Assert.Equal(["official"], reported.Select(problem => problem.Component));
    }

    [Fact]
    public async Task An_unavailable_official_repository_does_not_mark_the_caches_unreachable()
    {
        // Attribution, not blanket failure. The cache repositories were never asked and
        // never failed; saying they had would send the user to look at a directory that was
        // fine.
        var outcome = await Build(new FakeArtifactCache(), catalogUnavailable: new IOException("unreadable"))
            .SearchAsync(new SearchRequest());

        Assert.All(
            outcome.Repositories.Where(status => status.Kind == RepositoryKind.LocalCache),
            status => Assert.True(status.Reachable));
    }

    // ---- what a version says when the only repository left is the broken one ----

    [Fact]
    public async Task With_the_official_repository_off_and_the_cache_down_a_version_reports_the_condition()
    {
        // Switched off and unreachable are opposite advice. With the official repository
        // deliberately off, the cache is the only thing that could supply this version, and
        // it is on and broken — reporting "every repository is switched off" would send the
        // user to change a setting that is already what they want.
        var listing = await Build(
            Down(),
            repositories:
            [
                new RepositoryDefinition
                {
                    Id = "local-cache",
                    Kind = RepositoryKind.LocalCache,
                    Enabled = true,
                    Directory = Path.Combine(Path.GetTempPath(), "DevServer.Tests", "cache"),
                },
                new RepositoryDefinition
                {
                    Id = "official",
                    Kind = RepositoryKind.Official,
                    Enabled = false,
                },
            ])
            .VersionsAsync(Id("sample-db"));

        Assert.All(listing.Versions, version =>
            Assert.Equal(VersionAvailability.RepositoryUnavailable, version.Availability));
    }

    [Fact]
    public async Task With_every_repository_switched_off_a_version_still_reports_the_choice_and_not_a_condition()
    {
        // The other side of the same distinction, kept honest: nothing failed here, the user
        // turned everything off, and the report has to say so.
        var listing = await Build(
            new FakeArtifactCache(),
            repositories:
            [
                new RepositoryDefinition
                {
                    Id = "local-cache",
                    Kind = RepositoryKind.LocalCache,
                    Enabled = false,
                    Directory = Path.Combine(Path.GetTempPath(), "DevServer.Tests", "cache"),
                },
                new RepositoryDefinition
                {
                    Id = "official",
                    Kind = RepositoryKind.Official,
                    Enabled = false,
                },
            ])
            .VersionsAsync(Id("sample-db"));

        Assert.All(listing.Versions, version =>
            Assert.Equal(VersionAvailability.NoEnabledRepository, version.Availability));

        Assert.Empty(UnavailableProblems(listing.Problems));
    }

    // ---- the guarantee `06` states in terms ----

    [Fact]
    public async Task A_repository_failure_reaches_nothing_that_could_touch_an_installed_package()
    {
        // `06`: the failure of one repository shall not corrupt previously installed
        // Packages. The architectural enforcement is that this contract has no method that
        // could — it can locate, list, report and retrieve, and nothing else (§12.1) — so
        // what is checked is the shape of the surface a repository failure can reach.
        var surface = typeof(IRepositoryOperations).GetMethods().Select(method => method.Name);

        Assert.Equal(
            ["RepositoriesAsync", "RetrieveAsync", "SearchAsync", "VersionsAsync"],
            surface.OrderBy(name => name, StringComparer.Ordinal));
    }
}
