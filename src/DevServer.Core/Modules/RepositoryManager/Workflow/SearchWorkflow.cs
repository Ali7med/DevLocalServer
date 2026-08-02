using DevServer.Core.Abstractions;
using DevServer.Core.Results;
using Microsoft.Extensions.Logging;

namespace DevServer.Core.Modules.RepositoryManager.Workflow;

/// <summary>
/// Searches the shipped catalog, and reports the state of what it searched.
/// </summary>
/// <remarks>
/// <para>
/// <b>It searches summaries, never declarations.</b> The Core does not read declarations
/// (Rule 3), and this is where that rule is under the most pressure: searching "the
/// catalog" reads exactly like searching a list of declarations. The Package Definition
/// layer projects them into <see cref="PackageSummary"/> first, so the one thing that
/// could not be done here is the thing that would let the first Package needing a special
/// case get one.
/// </para>
/// <para>
/// Repository status is computed here as well, and by one method for both callers. The
/// search carries it because "nothing found" and "nothing found because the only enabled
/// repository is switched off" look identical to a user and mean opposite things; the
/// contract's own <c>RepositoriesAsync</c> answers the same question on its own. A second
/// computation would be a second answer, and the two would disagree the day one of them
/// learned about a repository kind the other had not.
/// </para>
/// <para>
/// <b>One unavailable repository does not end the search.</b> Every repository is consulted
/// through <see cref="RepositoryConsultation"/>, which reports the one that could not answer
/// by name and lets the rest answer (`06` Repository Availability, §12.4). A search that
/// threw because a cache was on a disconnected share would tell the user nothing about which
/// repository failed, and would hide every Package the remaining repositories still offer.
/// </para>
/// </remarks>
internal sealed class SearchWorkflow
{
    private readonly VersionListingWorkflow _versions;
    private readonly ILogger _log;

    /// <summary>Creates the workflow over the version listing it shares a consultation with.</summary>
    /// <remarks>
    /// The catalog, the definitions and the cache are reached through the version listing
    /// rather than taken again here. Holding its own copies would let the search open a
    /// second consultation, and two consultations of one operation can disagree about which
    /// repositories answered.
    /// </remarks>
    public SearchWorkflow(VersionListingWorkflow versions, ILogger log)
    {
        _versions = versions;
        _log = log;
    }

    /// <summary>Finds the Packages a request matches, and reports what was consulted.</summary>
    public async Task<SearchOutcome> RunAsync(
        SearchRequest request,
        CancellationToken cancellationToken)
    {
        var consultation = await _versions.ConsultAsync(cancellationToken).ConfigureAwait(false);
        var catalog = consultation.Catalog;

        if (!catalog.IsSuccess || catalog.Value is null)
        {
            // Reported, and still carrying the repository status. An empty success here
            // would tell the user their search found nothing, which is a statement about
            // the catalog this application was unable to make (§12.1).
            _log.LogWarning("The package index could not be read; the search reports no matches");

            return new SearchOutcome
            {
                Found = [],
                Repositories = consultation.Describe(),
                Problems = consultation.Problems,
            };
        }

        var found = new List<PackageSearchResult>();

        foreach (var summary in catalog.Value)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!Matches(summary, request))
            {
                continue;
            }

            var versions = await _versions
                .DescribeAsync(summary, consultation, cancellationToken)
                .ConfigureAwait(false);

            if (versions.Count == 0)
            {
                // A Package that declares no version is in the catalog and cannot be
                // installed from it. Skipped rather than listed with an invented version
                // string: there is no version to name, and naming one would be this
                // application inventing catalog content.
                _log.LogWarning("Package {Package} declares no versions and is omitted from search results", summary.PackageId.Value);
                continue;
            }

            found.Add(new PackageSearchResult
            {
                PackageId = summary.PackageId,
                Name = summary.Name,
                Type = summary.Type,
                DescriptionCode = summary.DescriptionCode,

                // The newest declared version, whether or not it can be had. The list is
                // already newest-first, and stating what the catalog offers is the honest
                // answer even when the count beside it is zero.
                LatestVersion = versions[0].Version,
                ObtainableVersionCount = versions.Count(version =>
                    version.Availability is VersionAvailability.Obtainable or VersionAvailability.Cached),
            });
        }

        return new SearchOutcome
        {
            Found = found,

            // Both read after the matching, deliberately: a repository fails while the
            // matches are being described, and a status or a problem list captured
            // beforehand would report a clean consultation beside a result that failure had
            // already shaped.
            Repositories = consultation.Describe(),
            Problems = consultation.Problems,
        };
    }

    /// <summary>Reports the state of each configured repository.</summary>
    /// <remarks>
    /// Answered without touching the network, which is what makes it safe to call whenever
    /// a screen opens: for the official repository "reachable" means the shipped catalog
    /// could be read, and for the local cache it means the definition names somewhere to
    /// look. Nothing is probed here to discover a failure that has not happened — what is
    /// reported is what consulting actually ran into (§12.2).
    /// </remarks>
    public async Task<IReadOnlyList<RepositoryStatus>> RepositoriesAsync(CancellationToken cancellationToken)
    {
        var consultation = await _versions.ConsultAsync(cancellationToken).ConfigureAwait(false);

        return consultation.Describe();
    }

    /// <summary>
    /// Whether one catalog entry matches the request.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Substring and case-insensitive, against identity and display name both. Exact
    /// matching would make a search box that only works once you already know the answer,
    /// and matching identity alone would hide a Package from a user searching for the name
    /// they can actually see.
    /// </para>
    /// <para>
    /// Ordinal, not culture-sensitive: a culture-sensitive comparison makes the same term
    /// find different Packages on two machines whose operating systems are set to different
    /// languages, and this application ships in more than one (CR-7).
    /// </para>
    /// </remarks>
    private static bool Matches(PackageSummary summary, SearchRequest request)
    {
        if (request.Type is { } type && summary.Type != type)
        {
            return false;
        }

        // Trimmed, so a term pasted with a trailing space still matches. An empty term
        // matches everything, because the first thing a user does with a package list is
        // look at it.
        var term = request.Term.Trim();

        return term.Length == 0 ||
               summary.PackageId.Value.Contains(term, StringComparison.OrdinalIgnoreCase) ||
               summary.Name.Contains(term, StringComparison.OrdinalIgnoreCase);
    }
}
