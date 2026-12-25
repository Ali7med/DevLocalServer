using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Results;
using Microsoft.Extensions.Logging;

namespace DevServer.Core.Modules.RepositoryManager.Workflow;

/// <summary>
/// Lists every declared version of one Package and says, for each, whether it can be had.
/// </summary>
/// <remarks>
/// <para>
/// <b>Nothing here touches the network.</b> Availability is decided from the shipped
/// catalog, the shipped integrity index and the local cache alone. Probing a vendor to
/// draw a list would turn opening a screen into traffic the user did not ask for, and
/// would make the list slowest exactly when the network is worst — the moment the user
/// most needs to know what is already on the machine.
/// </para>
/// <para>
/// The order the reasons are decided in is the order <see cref="IArtifactSource"/> itself
/// refuses in: location, then integrity, then the cache. A report that named a different
/// first cause than the retrieval it predicts would send the user to fix a setting that
/// was never what stopped them.
/// </para>
/// <para>
/// <b>Every repository is consulted through <see cref="RepositoryConsultation"/>.</b> That
/// is what makes one repository being unavailable a reported condition rather than the end
/// of the listing (`06` Repository Availability, §12.4): a cache that throws costs its own
/// answer and nothing else, every declared version is still listed from the catalog, and
/// the repository that failed is named in <see cref="VersionListing.Problems"/>.
/// </para>
/// </remarks>
internal sealed class VersionListingWorkflow
{
    private readonly IPackageIndexSource _index;
    private readonly IRepositoryDefinitionStore _repositories;
    private readonly IArtifactCache _cache;
    private readonly IIntegrityIndex _integrity;
    private readonly ILogger _log;

    /// <summary>Creates the workflow over the catalog, the definitions, the cache and the trust root.</summary>
    public VersionListingWorkflow(
        IPackageIndexSource index,
        IRepositoryDefinitionStore repositories,
        IArtifactCache cache,
        IIntegrityIndex integrity,
        ILogger log)
    {
        _index = index;
        _repositories = repositories;
        _cache = cache;
        _integrity = integrity;
        _log = log;
    }

    /// <summary>Opens one consultation over the configured repositories.</summary>
    /// <remarks>
    /// Internal and shared with the search, which needs the definitions and the catalog for
    /// exactly the same reasons and has to report the same repository failures. Two
    /// consultations for one operation would read the configuration twice, and could report
    /// a repository as available in the result and unavailable in the status beside it.
    /// </remarks>
    internal Task<RepositoryConsultation> ConsultAsync(CancellationToken cancellationToken) =>
        RepositoryConsultation.OpenAsync(_repositories, _index, _cache, _log, cancellationToken);

    /// <summary>Lists the versions of one Package, newest first.</summary>
    public async Task<VersionListing> RunAsync(
        PackageId packageId,
        CancellationToken cancellationToken)
    {
        var consultation = await ConsultAsync(cancellationToken).ConfigureAwait(false);
        var catalog = consultation.Catalog;

        if (!catalog.IsSuccess || catalog.Value is null)
        {
            // An empty list with the problem attached, never an empty list on its own. A
            // Package whose versions could not be read looks identical to a Package with
            // no versions, and only one of the two is worth retrying (§12.1).
            _log.LogWarning("The package index could not be read; no versions listed for {Package}", packageId.Value);

            return new VersionListing
            {
                PackageId = packageId,
                Versions = [],
                Problems = consultation.Problems,
            };
        }

        var summary = catalog.Value.FirstOrDefault(entry => entry.PackageId == packageId);

        if (summary is null)
        {
            return new VersionListing
            {
                PackageId = packageId,
                Versions = [],
                Problems =
                [
                    .. consultation.Problems,
                    Problem.Error(
                        ProblemCodes.PackageNotInCatalog,
                        component: packageId.Value,
                        detail: "The shipped catalog holds no entry under this identifier."),
                ],
            };
        }

        var versions = await DescribeAsync(summary, consultation, cancellationToken)
            .ConfigureAwait(false);

        return new VersionListing
        {
            PackageId = packageId,
            Versions = versions,
            UpdateLine = summary.UpdateLine,

            // Read after the versions, deliberately: a repository fails while the versions
            // are being described, and a list of problems copied beforehand would report a
            // clean consultation beside a result that failure had already shaped.
            Problems = consultation.Problems,
        };
    }

    /// <summary>
    /// Describes every declared version of one Package, newest first.
    /// </summary>
    /// <remarks>
    /// Internal and shared with the search, which needs the same answer to count how many
    /// versions of a match can actually be obtained. A second computation of availability
    /// would be a second set of rules, and the day one of them learned about a new
    /// repository kind the search and the version list would disagree about the same
    /// Package on the same screen.
    /// </remarks>
    internal async Task<IReadOnlyList<AvailableVersion>> DescribeAsync(
        PackageSummary summary,
        RepositoryConsultation consultation,
        CancellationToken cancellationToken)
    {
        // Read once, outside the loop: whether a repository is switched on is a property of
        // the configuration, not of the version, and re-deriving it per version would let a
        // long list answer differently at the top and at the bottom. Whether a repository
        // could be reached is deliberately not captured here — it is discovered as the list
        // is drawn, and the consultation carries it.
        var cacheEnabled = consultation.IsCacheEnabled;
        var officialEnabled = consultation.IsOfficialEnabled;

        var described = new List<AvailableVersion>(summary.Versions.Count);

        foreach (var version in Ordered(summary.Versions))
        {
            cancellationToken.ThrowIfCancellationRequested();

            // Presence, never validity: §12.6 verifies a cache hit against the same shipped
            // index as a fresh download, so what this answers is "is the file here", and the
            // report says exactly that and no more. A cache that cannot answer at all is
            // named once and thereafter treated as holding nothing, rather than taking the
            // whole listing down with it (`06` Repository Availability).
            var inLocalCache = await consultation
                .IsCachedAsync(summary.PackageId, version.Version, version.Location, cancellationToken)
                .ConfigureAwait(false);

            var (availability, size) = await AvailabilityAsync(
                version,
                inLocalCache,
                cacheEnabled,
                officialEnabled,
                consultation.CacheUnavailable,
                cancellationToken).ConfigureAwait(false);

            described.Add(new AvailableVersion
            {
                Version = version.Version,
                InLocalCache = inLocalCache,
                Availability = availability,
                Ended = version.Ended,
                SizeInBytes = size,
            });
        }

        return described;
    }

    /// <summary>
    /// Decides whether one version can be obtained, and when not, which condition stopped it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The order is the retrieval path's own order (<see cref="IArtifactSource"/>): a
    /// location it will not fetch from is refused before the trust root is consulted, and
    /// the trust root is consulted before the cache is looked at. Reporting the cache first
    /// would tell a user that a version whose artifact has no published digest is available
    /// offline, and the installation would then refuse for a reason the list never
    /// mentioned.
    /// </para>
    /// <para>
    /// Every failure of the lookup lands on <see cref="VersionAvailability.NoPublishedIntegrity"/>
    /// — a placeholder entry, an entry the declaration got ahead of, an index that cannot be
    /// read — because they leave the user in one position: there is no published digest to
    /// verify against, retrieval fails closed (CR-22), and only an application update
    /// changes that. Grading them apart here would offer a distinction the user cannot act
    /// on, while hiding the one fact they can.
    /// </para>
    /// <para>
    /// <b>Switched off and unreachable are the last two questions, and they are asked in
    /// that order.</b> With the official repository off and the cache on, a version that is
    /// not in the cache is denied by a setting; if the cache also could not be consulted it
    /// is denied by a condition instead, and the two get different answers because they send
    /// the user to different places (`06` Repository Availability).
    /// </para>
    /// </remarks>
    private async Task<(VersionAvailability Availability, long? Size)> AvailabilityAsync(
        PackageVersionSummary version,
        bool inLocalCache,
        bool cacheEnabled,
        bool officialEnabled,
        bool cacheUnavailable,
        CancellationToken cancellationToken)
    {
        if (!IsRetrievableLocation(version.Location))
        {
            return (VersionAvailability.UnusableLocation, null);
        }

        var integrity = await _integrity.LookupAsync(version.IntegrityReference, cancellationToken)
            .ConfigureAwait(false);

        if (!integrity.IsSuccess || integrity.Value is null)
        {
            // Cancellation is not an absent digest. Without this, a listing abandoned
            // halfway would be reported as a catalog of versions nobody ever published a
            // hash for — a permanent-looking condition produced by the user closing a screen.
            if (integrity.IsCancelled)
            {
                throw new OperationCanceledException(cancellationToken);
            }

            return (VersionAvailability.NoPublishedIntegrity, null);
        }

        // The cache is a location the user can switch off, so a present artifact behind a
        // disabled cache repository is not obtainable from it. This is what offline means
        // in the other direction: with the official repository disabled and the cache on, a
        // developer on a train still sees what they can install.
        if (inLocalCache && cacheEnabled)
        {
            return (VersionAvailability.Cached, integrity.Value.SizeInBytes);
        }

        if (officialEnabled)
        {
            // The official repository answered — the catalog this version was read from is
            // its answer — so a cache that could not be consulted costs the user nothing
            // here beyond a download they might have been spared.
            return (VersionAvailability.Obtainable, integrity.Value.SizeInBytes);
        }

        if (cacheEnabled && cacheUnavailable)
        {
            // The only repository left is switched on and could not be reached. Calling that
            // "switched off" would send the user to change a setting that is already what
            // they want it to be.
            return (VersionAvailability.RepositoryUnavailable, integrity.Value.SizeInBytes);
        }

        // A choice, not a condition. Reported as its own reason because the fix is one
        // setting away, and a user told "unavailable" would go looking at their network.
        return (VersionAvailability.NoEnabledRepository, integrity.Value.SizeInBytes);
    }

    /// <summary>Whether this application will retrieve from the location as the declaration names it.</summary>
    /// <remarks>
    /// The same rule the transport applies (§12.5 rule 1, CR-6): absolute, and HTTPS. A bare
    /// file name is not a location this application can fetch, and an <c>http</c> location is
    /// refused rather than upgraded — reporting it as obtainable here would produce a list
    /// that promises an install the transport will decline, and the user would meet the
    /// refusal after choosing rather than before.
    /// </remarks>
    private static bool IsRetrievableLocation(string location) =>
        Uri.TryCreate(location, UriKind.Absolute, out var uri) &&
        uri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);

    /// <summary>Orders declared versions newest first.</summary>
    /// <remarks>
    /// Ordered here rather than trusted from the projection, because the ordering that
    /// matters is the one this list is drawn in and string ordering gets it exactly
    /// backwards: "8.3.9" sorts after "8.3.14" as text, so the newest version would be
    /// offered second and the older one would be presented as the latest.
    /// <para>
    /// A version this build cannot parse keeps its declared position at the end rather than
    /// being dropped. Dropping it would make a declaration's mistake look like a version
    /// that was never declared, and nothing would report it.
    /// </para>
    /// </remarks>
    private static IReadOnlyList<PackageVersionSummary> Ordered(IReadOnlyList<PackageVersionSummary> versions)
    {
        var parsed = new List<(PackageVersion Order, PackageVersionSummary Version)>(versions.Count);
        var unparsed = new List<PackageVersionSummary>();

        foreach (var version in versions)
        {
            if (PackageVersion.TryParse(version.Version, out var order))
            {
                parsed.Add((order.Value, version));
            }
            else
            {
                unparsed.Add(version);
            }
        }

        return
        [
            .. parsed.OrderByDescending(entry => entry.Order).Select(entry => entry.Version),
            .. unparsed,
        ];
    }
}
