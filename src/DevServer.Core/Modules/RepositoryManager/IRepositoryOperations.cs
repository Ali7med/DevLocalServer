using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Results;

namespace DevServer.Core.Modules.RepositoryManager;

/// <summary>
/// The Repository Manager's published contract.
/// </summary>
/// <remarks>
/// <para>
/// One contract for the module, expressing exactly the four responsibilities `06` gives
/// the Repository System: <b>search</b>, <b>list versions</b>, <b>report availability</b>
/// and <b>retrieve</b>. Section 12.2 requires them to be one contract, and Section 12.1
/// explains why the boundary is drawn by <em>capability</em> rather than by discipline:
/// `06` forbids the Repository System from installing, configuring, starting services or
/// modifying Projects, and the enforcement is that there is no method here that could.
/// </para>
/// <para>
/// A module that depends on no other module (§6.6), and one the Package Manager depends on
/// — the single edge `02` draws into it. Retrieval reaches installation through this
/// contract rather than through the transport abstraction directly, so that edge is
/// something the conformance suite can see rather than something the diagram asserts.
/// </para>
/// <para>
/// Nothing here touches the network in order to answer a question. Search, version listing
/// and availability are computed from the shipped catalog, the shipped integrity index and
/// the local cache — so they work offline, return instantly, and cannot make browsing a
/// package list into a series of requests to a vendor.
/// </para>
/// </remarks>
public interface IRepositoryOperations
{
    /// <summary>Searches the configured repositories for Packages.</summary>
    /// <remarks>
    /// An empty term matches everything, because the first thing a user does with a package
    /// list is look at it.
    /// </remarks>
    Task<SearchOutcome> SearchAsync(
        SearchRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>Lists the versions of one Package, with where each can be had.</summary>
    Task<VersionListing> VersionsAsync(
        PackageId packageId,
        CancellationToken cancellationToken = default);

    /// <summary>Reports the state of each configured repository.</summary>
    /// <remarks>
    /// `06` requires an unavailable repository to be reported to the user, and `13` slice
    /// 4.2 requires it to be <em>a state the user can act on rather than an error</em>.
    /// That is why this is a query with an answer, not an exception on some other call: a
    /// disabled repository and an unreachable one are different situations, and only one of
    /// them is a problem.
    /// </remarks>
    Task<IReadOnlyList<RepositoryStatus>> RepositoriesAsync(
        CancellationToken cancellationToken = default);

    /// <summary>Retrieves one artifact and verifies it before returning it.</summary>
    /// <remarks>
    /// Delegates to the transport, and adds nothing that could weaken it: there is no
    /// method in this design that returns an unverified artifact (CR-22), and routing
    /// retrieval through the module does not introduce one.
    /// </remarks>
    Task<OperationResult<RetrievedArtifact>> RetrieveAsync(
        ArtifactRequest request,
        IProgress<RetrievalProgress>? progress = null,
        CancellationToken cancellationToken = default);
}

/// <summary>What to search for.</summary>
public sealed record SearchRequest
{
    /// <summary>
    /// The text to match, against identity and display name. Empty matches everything.
    /// </summary>
    /// <remarks>
    /// Matched case-insensitively and as a substring. A developer looking for "sql" should
    /// find a database server named "MariaDB Server" if its identity says so — and the
    /// alternative, exact matching, makes a search box that only works once you already
    /// know the answer.
    /// </remarks>
    public string Term { get; init; } = string.Empty;

    /// <summary>Restrict to one kind of Package. Null matches every kind.</summary>
    public PackageType? Type { get; init; }

    /// <summary>
    /// Whether a Package is what was asked for: a part of its name or its identity, whatever the case.
    /// </summary>
    /// <remarks>
    /// Here, so that a list which is narrowed while the user types and a search of the catalog cannot
    /// come to different answers. Ordinal, because a comparison that follows the culture would find
    /// other Packages on a computer set to another language (CR-7).
    /// </remarks>
    public bool Accepts(PackageId packageId, string name)
    {
        // Trimmed, so a term pasted with a space at its end still matches.
        var term = Term.Trim();

        return term.Length == 0 ||
            packageId.Value.Contains(term, StringComparison.OrdinalIgnoreCase) ||
            name.Contains(term, StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>What a search found, and the state of what it searched.</summary>
public sealed record SearchOutcome
{
    public required IReadOnlyList<PackageSearchResult> Found { get; init; }

    /// <summary>
    /// The repositories consulted and their state.
    /// </summary>
    /// <remarks>
    /// Carried on the result rather than left to a separate call, because "nothing found"
    /// and "nothing found because the only enabled repository is unreachable" look
    /// identical to a user and mean opposite things.
    /// </remarks>
    public required IReadOnlyList<RepositoryStatus> Repositories { get; init; }

    public IReadOnlyList<Problem> Problems { get; init; } = [];
}

/// <summary>One Package a search matched.</summary>
public sealed record PackageSearchResult
{
    public required PackageId PackageId { get; init; }

    public required string Name { get; init; }

    public required PackageType Type { get; init; }

    public string? DescriptionCode { get; init; }

    /// <summary>The newest declared version, whether or not it can be obtained.</summary>
    public required string LatestVersion { get; init; }

    /// <summary>
    /// How many of its versions can actually be obtained right now.
    /// </summary>
    /// <remarks>
    /// Shown because it is the difference between a catalog entry and something the user
    /// can install. Today it is zero for every shipped Package — the integrity index
    /// carries placeholders rather than published digests — and reporting that plainly is
    /// better than a list that looks installable and refuses at the last step.
    /// </remarks>
    public required int ObtainableVersionCount { get; init; }
}

/// <summary>Every version of one Package, and where each can be had.</summary>
public sealed record VersionListing
{
    public required PackageId PackageId { get; init; }

    /// <summary>Declared versions, newest first.</summary>
    public required IReadOnlyList<AvailableVersion> Versions { get; init; }

    /// <inheritdoc cref="Abstractions.PackageSummary.UpdateLine" />
    public int? UpdateLine { get; init; }

    public IReadOnlyList<Problem> Problems { get; init; } = [];
}

/// <summary>One declared version and its availability.</summary>
public sealed record AvailableVersion
{
    /// <inheritdoc cref="Abstractions.PackageVersionSummary.Ended" />
    public bool Ended { get; init; }

    /// <summary>How large its download is, or null when its provider does not say.</summary>
    public long? SizeInBytes { get; init; }

    public required string Version { get; init; }

    /// <summary>True when the artifact is already on this machine.</summary>
    /// <remarks>
    /// Presence, not validity: it will still be verified on retrieval, cache hit included
    /// (Section 12.6).
    /// </remarks>
    public required bool InLocalCache { get; init; }

    /// <summary>
    /// Whether this version can be obtained, and when not, why.
    /// </summary>
    /// <remarks>
    /// A reason rather than a bare false, because the user's next action differs
    /// completely: a missing published digest is something only an application update can
    /// fix, while a disabled repository is one setting away.
    /// </remarks>
    public required VersionAvailability Availability { get; init; }
}

/// <summary>Why a version can or cannot be obtained.</summary>
public enum VersionAvailability
{
    /// <summary>It can be retrieved and verified.</summary>
    Obtainable = 0,

    /// <summary>Already on this machine, so obtainable without the network.</summary>
    Cached = 1,

    /// <summary>
    /// The shipped integrity index has no published digest for it, so it fails closed.
    /// </summary>
    /// <remarks>
    /// Nothing the user can do, and the report should say so rather than suggest retrying.
    /// It is the honest state for a version whose artifact nobody has published a hash for
    /// (Section 12.6).
    /// </remarks>
    NoPublishedIntegrity = 2,

    /// <summary>The declaration names a location this application will not retrieve from.</summary>
    UnusableLocation = 3,

    /// <summary>Every repository that could supply it is switched off.</summary>
    NoEnabledRepository = 4,

    /// <summary>
    /// The repositories that could supply it are switched on and could not be reached.
    /// </summary>
    /// <remarks>
    /// Separate from <see cref="NoEnabledRepository"/> because the two sentences are
    /// opposite advice. "Switched off" is a choice one setting away from being reversed;
    /// this is a repository the user configured correctly that could not answer today, and
    /// telling them it was switched off would send them to change a setting that is already
    /// right. `06` requires the unavailability to be notified, and which repository failed
    /// is named in <see cref="VersionListing.Problems"/> rather than folded into this value
    /// — a version can be denied by more than one repository at once.
    /// </remarks>
    RepositoryUnavailable = 5,
}

/// <summary>The state of one configured repository.</summary>
public sealed record RepositoryStatus
{
    public required string Id { get; init; }

    public required RepositoryKind Kind { get; init; }

    /// <summary>Whether the user has it switched on.</summary>
    /// <remarks>
    /// Kept separate from <see cref="Reachable"/> throughout. Disabled is a choice and
    /// unreachable is a condition; a report that merged them would tell a user their
    /// network had failed when they had switched it off themselves.
    /// </remarks>
    public required bool Enabled { get; init; }

    /// <summary>
    /// Whether it can be used right now.
    /// </summary>
    /// <remarks>
    /// Answered without touching the network. For the local cache it means the directory is
    /// reachable; for the official repository it means the shipped catalog could be read.
    /// Probing a vendor to draw a list would turn opening a screen into traffic the user
    /// did not ask for, and would make the list slow exactly when the network is bad.
    /// </remarks>
    public required bool Reachable { get; init; }

    /// <summary>The condition behind an unreachable repository, when there is one.</summary>
    public Problem? Problem { get; init; }
}
