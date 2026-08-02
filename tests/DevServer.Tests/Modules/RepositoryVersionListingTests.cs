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
/// Verifies version listing (T-403) through the module's published contract.
/// </summary>
/// <remarks>
/// <para>
/// Every test builds <see cref="RepositoryManagerModule"/> and holds it as
/// <see cref="IRepositoryOperations"/>. The workflows behind it are internal, which is
/// §6.14 rule 5a working as intended — a test that reaches past a boundary is a test that
/// stops protecting it.
/// </para>
/// <para>
/// Nothing here needs a network, a socket or a temporary server, because the behaviour
/// under test is that availability is decided without one.
/// </para>
/// </remarks>
public sealed class RepositoryVersionListingTests
{
    private static PackageId Id(string value)
    {
        Assert.True(PackageId.TryCreate(value, out var id));
        return id.Value;
    }

    /// <summary>The one place this suite names the fakes' configuration surface.</summary>
    /// <remarks>
    /// Kept to a single construction site per fake so that a change to any of them is a
    /// change to one method rather than to twenty tests.
    /// </remarks>
    private static IRepositoryOperations Build(
        IReadOnlyList<PackageSummary>? catalog = null,
        IReadOnlyList<RepositoryDefinition>? repositories = null,
        IIntegrityIndex? integrity = null,
        FakeArtifactCache? cache = null,
        bool catalogFails = false) =>
        new RepositoryManagerModule(
            catalogFails
                ? new FakePackageIndexSource { Fails = true }
                : new FakePackageIndexSource { Packages = catalog ?? [] },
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

    /// <summary>
    /// The cache repository, pointed under the system temporary directory.
    /// </summary>
    /// <remarks>
    /// No machine-specific path is written down anywhere: a test that hard-codes one passes
    /// on the machine it was written on and nowhere else.
    /// </remarks>
    private static RepositoryDefinition LocalCache(bool enabled = true) => new()
    {
        Id = "cache",
        Kind = RepositoryKind.LocalCache,
        Enabled = enabled,
        Directory = Path.Combine(Path.GetTempPath(), "DevServer.Tests", "cache"),
    };

    /// <summary>A cache reporting one version of the sample Package as already present.</summary>
    /// <remarks>
    /// Presence only. The cache contract cannot say an artifact is usable and neither can
    /// this: retrieval verifies a cache hit against the same shipped index as a download
    /// (§12.6), so a double that could mark something "valid" would be offering a
    /// guarantee no code in the solution makes.
    /// </remarks>
    private static FakeArtifactCache Holding(string version)
    {
        var cache = new FakeArtifactCache();
        cache.MarkPresent(Id("sample"), version);

        return cache;
    }

    private static PackageVersionSummary Version(
        string version,
        string? location = null,
        string? reference = null) => new()
        {
            Version = version,
            Location = location ?? $"https://example.test/sample-{version}.zip",
            IntegrityReference = reference ?? $"sample-{version}",
        };

    private static PackageSummary Summary(params PackageVersionSummary[] versions) => new()
    {
        PackageId = Id("sample"),
        Name = "Sample Server",
        Type = PackageType.DatabaseServer,
        Revision = "1",
        Versions = versions,
    };

    // ---- ordering ----

    [Fact]
    public async Task Versions_are_listed_newest_first()
    {
        // The case string ordering gets exactly backwards: "8.3.9" sorts after "8.3.14" as
        // text, so a list drawn from a string sort presents the older version as the latest
        // and offers the newer one second.
        var listing = await Build([Summary(Version("8.3.9"), Version("8.3.14"))])
            .VersionsAsync(Id("sample"));

        Assert.Equal(["8.3.14", "8.3.9"], listing.Versions.Select(version => version.Version));
    }

    [Fact]
    public async Task Every_declared_version_is_listed()
    {
        // Not only the obtainable ones. A version omitted because it cannot be had today
        // would leave the user unable to tell an absent version from an unavailable one.
        var listing = await Build(
            [Summary(Version("1.0.0"), Version("2.0.0"), Version("3.0.0"))],
            integrity: StubIntegrityIndex.WithNoDigestPublished())
            .VersionsAsync(Id("sample"));

        Assert.Equal(3, listing.Versions.Count);
    }

    // ---- availability ----

    [Fact]
    public async Task A_version_with_a_placeholder_integrity_entry_reports_that_and_not_a_generic_failure()
    {
        // The state of every shipped version today. Nothing the user can do and only an
        // application update fixes it — so reporting it as an unspecified failure would
        // send them retrying something that will never succeed.
        var listing = await Build(
            [Summary(Version("1.0.0"))],
            integrity: StubIntegrityIndex.WithNoDigestPublished())
            .VersionsAsync(Id("sample"));

        Assert.Equal(VersionAvailability.NoPublishedIntegrity, listing.Versions[0].Availability);
    }

    [Theory]
    [InlineData("sample-1.0.0.zip")]
    [InlineData("http://example.test/sample-1.0.0.zip")]
    public async Task A_location_this_application_will_not_retrieve_from_is_reported_as_unusable(string location)
    {
        // A bare file name and an unencrypted location are both refused by the transport
        // (§12.5 rule 1), and a list that called them obtainable would promise an install
        // that declines after the user has chosen it rather than before.
        var listing = await Build([Summary(Version("1.0.0", location))])
            .VersionsAsync(Id("sample"));

        Assert.Equal(VersionAvailability.UnusableLocation, listing.Versions[0].Availability);
    }

    [Fact]
    public async Task With_every_repository_disabled_a_version_reports_no_enabled_repository()
    {
        // A choice, not a condition. The user's next action is one setting away, and
        // reporting it as unavailable would send them looking at their network instead.
        var listing = await Build(
            [Summary(Version("1.0.0"))],
            repositories: [Official(enabled: false), LocalCache(enabled: false)])
            .VersionsAsync(Id("sample"));

        Assert.Equal(VersionAvailability.NoEnabledRepository, listing.Versions[0].Availability);
    }

    [Fact]
    public async Task A_cached_version_is_obtainable_with_the_official_repository_disabled()
    {
        // What offline means. A developer on a train switches the official repository off
        // and still installs anything already on the machine (§12.6).
        var listing = await Build(
            [Summary(Version("1.0.0"))],
            repositories: [Official(enabled: false), LocalCache()],
            cache: Holding("1.0.0"))
            .VersionsAsync(Id("sample"));

        Assert.Equal(VersionAvailability.Cached, listing.Versions[0].Availability);
        Assert.True(listing.Versions[0].InLocalCache);
    }

    [Fact]
    public async Task A_version_that_is_neither_cached_nor_blocked_is_obtainable()
    {
        var listing = await Build([Summary(Version("1.0.0"))]).VersionsAsync(Id("sample"));

        Assert.Equal(VersionAvailability.Obtainable, listing.Versions[0].Availability);
        Assert.False(listing.Versions[0].InLocalCache);
    }

    [Fact]
    public async Task Presence_in_the_cache_is_reported_separately_from_being_obtainable()
    {
        // The cache reports presence, never validity: a file sitting under the cache root
        // whose artifact has no published digest still fails verification on retrieval
        // (§12.6), so it is reported as present and not as available. Merging the two
        // fields would make the cache directory the cheapest way to make something look
        // installable.
        var listing = await Build(
            [Summary(Version("1.0.0"))],
            integrity: StubIntegrityIndex.WithNoDigestPublished(),
            cache: Holding("1.0.0"))
            .VersionsAsync(Id("sample"));

        Assert.True(listing.Versions[0].InLocalCache);
        Assert.Equal(VersionAvailability.NoPublishedIntegrity, listing.Versions[0].Availability);
    }

    [Fact]
    public async Task Each_version_is_judged_on_its_own_entry()
    {
        // One unfilled index entry denies its own artifact and not the rest of the Package
        // (CR-10). A listing that graded the whole Package by its worst version would hide
        // the one version the user could actually install.
        var listing = await Build(
            [Summary(Version("2.0.0"), Version("1.0.0"))],
            integrity: StubIntegrityIndex.Publishing("sample-1.0.0"))
            .VersionsAsync(Id("sample"));

        Assert.Equal(VersionAvailability.NoPublishedIntegrity, listing.Versions[0].Availability);
        Assert.Equal(VersionAvailability.Obtainable, listing.Versions[1].Availability);
    }

    // ---- what the catalog does not hold ----

    [Fact]
    public async Task A_package_the_catalog_does_not_hold_is_reported_rather_than_answered_empty()
    {
        // An empty version list and an unknown Package look the same and mean different
        // things: one is a declaration with nothing to install, the other is an identifier
        // this build has never heard of.
        var listing = await Build([Summary(Version("1.0.0"))]).VersionsAsync(Id("other"));

        Assert.Empty(listing.Versions);
        Assert.Contains(listing.Problems, problem => problem.Code == ProblemCodes.PackageNotInCatalog);
    }

    [Fact]
    public async Task A_catalog_that_cannot_be_read_reports_a_problem_rather_than_no_versions()
    {
        var listing = await Build(catalogFails: true).VersionsAsync(Id("sample"));

        Assert.Empty(listing.Versions);
        Assert.NotEmpty(listing.Problems);
    }
}

/// <summary>
/// A trust root that answers from a prepared set of published references.
/// </summary>
/// <remarks>
/// <para>
/// Not in <c>Support</c> and not named <c>Fake…</c>: it is a stub with one prepared answer
/// per reference rather than a stand-in for the shipped index, and the two Repository
/// Manager suites are its only callers.
/// </para>
/// <para>
/// A reference with no published digest is refused with the code the realization reports,
/// so a caller that branches on the code is exercised here rather than only on a machine
/// with the shipped index in front of it.
/// </para>
/// </remarks>
internal sealed class StubIntegrityIndex : IIntegrityIndex
{
    /// <summary>The references that carry a published digest, or null when every one does.</summary>
    private readonly HashSet<string>? _published;

    private StubIntegrityIndex(HashSet<string>? published) => _published = published;

    /// <summary>An index in which every reference carries a published vendor digest.</summary>
    public static StubIntegrityIndex WithEveryDigestPublished() => new(null);

    /// <summary>An index whose every entry is an unfilled placeholder — today's shipped state.</summary>
    public static StubIntegrityIndex WithNoDigestPublished() => new([]);

    /// <summary>An index in which only the named references carry a published digest.</summary>
    public static StubIntegrityIndex Publishing(params string[] references) =>
        new([.. references]);

    /// <summary>Answers for one reference, or reports why there is no answer.</summary>
    public Task<OperationResult<ArtifactIntegrity>> LookupAsync(
        string reference,
        CancellationToken cancellationToken = default)
    {
        if (_published is not null && !_published.Contains(reference))
        {
            return Task.FromResult(OperationResult<ArtifactIntegrity>.Failure(Problem.Error(
                ProblemCodes.RepositoryIntegrityEntryPlaceholder,
                component: reference,
                detail: "No vendor hash has been recorded for this entry.")));
        }

        return Task.FromResult(OperationResult<ArtifactIntegrity>.Success(new ArtifactIntegrity
        {
            Reference = reference,
            Algorithm = "sha256",

            // A real digest shape rather than a token. A stub that answered with something
            // no digest could look like would let a caller that inspects the hash pass here
            // and fail against the shipped index.
            Hash = new string('a', 64),
        }));
    }
}
