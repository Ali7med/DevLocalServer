using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.RepositoryManager;
using DevServer.Core.Results;

namespace DevServer.Tests.Support;

/// <summary>
/// The Repository Manager as the Package Manager sees it.
/// </summary>
/// <remarks>
/// <para>
/// The Package Manager reaches retrieval through this contract rather than through
/// <see cref="IArtifactSource"/> (Section 12.2), so its tests need a double at that
/// boundary. Retrieval delegates to a real <see cref="FakeArtifactSource"/> so the
/// behaviour under test stays in one place — a second implementation of "retrieve" living
/// in a test double is how a double comes to promise something the real thing does not.
/// </para>
/// <para>
/// Search and version listing answer emptily <b>unless a test supplies them</b>. Nothing in
/// the Package Manager consumes either, so inventing catalog content for its tests would let
/// them pass on data no repository could produce — which is why the default is still empty.
/// The Packages screen is the second consumer and it consumes both, so they are now
/// arrangeable; a screen whose list depends on the shipped catalog would change its meaning
/// every time a declaration was edited, which Rule 12 forbids.
/// </para>
/// </remarks>
internal sealed class FakeRepositoryOperations : IRepositoryOperations
{
    private FakeArtifactSource? _artifacts;

    /// <summary>Makes every retrieval fail.</summary>
    public bool Fails { get; init; }

    /// <summary>Makes every retrieval report that it came from the local cache.</summary>
    public bool ServesFromCache { get; init; }

    /// <summary>Whether the user stops every retrieval, without the caller's token.</summary>
    public bool IsStopped { get; init; }

    /// <summary>
    /// The retrieval double, created on first use so the init-only switches above are set
    /// before it exists.
    /// </summary>
    /// <remarks>
    /// Built lazily rather than in a constructor because <see cref="FakeArtifactSource"/>
    /// takes its switches as init-only too, and copying them across afterwards would leave
    /// two places holding the same setting — which is how a double comes to behave
    /// differently from what the test asked for.
    /// </remarks>
    private FakeArtifactSource Artifacts =>
        _artifacts ??= new FakeArtifactSource { Fails = Fails, ServesFromCache = ServesFromCache, IsStopped = IsStopped };

    /// <summary>Requests that reached retrieval, in order.</summary>
    public IReadOnlyList<ArtifactRequest> Requests => Artifacts.Requests;

    public Task<OperationResult<RetrievedArtifact>> RetrieveAsync(
        ArtifactRequest request,
        IProgress<RetrievalProgress>? progress = null,
        CancellationToken cancellationToken = default) =>
        Artifacts.RetrieveAsync(request, progress, cancellationToken);

    /// <summary>What a search finds. Empty unless a test arranges otherwise.</summary>
    public IReadOnlyList<PackageSearchResult> Found { get; init; } = [];

    /// <summary>Conditions the search reports alongside whatever it found.</summary>
    /// <remarks>
    /// Separate from <see cref="Found"/> because `06` requires an unavailable repository to
    /// be reported and `14` §12.1 keeps "found nothing" apart from "could not look": both
    /// leave the list empty, and a double that could not express the second would make the
    /// distinction untestable in the one place a user meets it.
    /// </remarks>
    public IReadOnlyList<Problem> SearchProblems { get; init; } = [];

    /// <summary>The declared versions per Package. A Package absent here has none.</summary>
    public IReadOnlyDictionary<PackageId, IReadOnlyList<AvailableVersion>> Versions { get; init; } =
        new Dictionary<PackageId, IReadOnlyList<AvailableVersion>>();

    /// <summary>Conditions the version listing reports.</summary>
    public IReadOnlyList<Problem> VersionProblems { get; init; } = [];

    /// <summary>Every Package whose versions were asked for, in order.</summary>
    public List<PackageId> VersionQueries { get; } = [];

    /// <summary>
    /// Filters <see cref="Found"/> the way <c>SearchWorkflow.Matches</c> does at the Core
    /// layer (T-402): ordinal, case-insensitive, identifier-or-name, empty term matches
    /// everything. A double that ignored <see cref="SearchRequest.Term"/> would let a
    /// presentation-layer test asserting a typed term narrows the list pass on a screen
    /// that never actually narrowed anything.
    /// </summary>
    public Task<SearchOutcome> SearchAsync(
        SearchRequest request,
        CancellationToken cancellationToken = default)
    {
        var term = request.Term.Trim();

        var matched = Found.Where(found =>
            (request.Type is not { } type || found.Type == type) &&
            (term.Length == 0 ||
             found.PackageId.Value.Contains(term, StringComparison.OrdinalIgnoreCase) ||
             found.Name.Contains(term, StringComparison.OrdinalIgnoreCase)))
            .ToList();

        return Task.FromResult(new SearchOutcome
        {
            Found = matched,
            Repositories = [],
            Problems = SearchProblems,
        });
    }

    public Task<VersionListing> VersionsAsync(
        PackageId packageId,
        CancellationToken cancellationToken = default)
    {
        VersionQueries.Add(packageId);

        return Task.FromResult(new VersionListing
        {
            PackageId = packageId,
            Versions = Versions.TryGetValue(packageId, out var declared) ? declared : [],
            Problems = VersionProblems,
        });
    }

    public Task<IReadOnlyList<RepositoryStatus>> RepositoriesAsync(
        CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<RepositoryStatus>>([]);
}
