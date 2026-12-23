using DevServer.Core.Domain;
using DevServer.Core.Modules.RepositoryManager;
using DevServer.Core.Modules.VersionManager;
using Microsoft.Extensions.Logging;

namespace DevServer.Core.Modules.PackageManager.Workflow;

/// <summary>
/// Detects whether a newer version of an installed Package exists, and selects the one an
/// update would take.
/// </summary>
/// <remarks>
/// <para>
/// The first two verbs of `13` slice 4.5. They could not be built in Phase 2 because they
/// need the cross-repository version listing of slice 4.3, and the plan records that a
/// slice whose first two verbs have no implementation is not a slice that is finished.
/// This is that implementation, and it stands on the real listing rather than on a stand-in
/// — a detector proved only against a double is a detector whose agreement with the
/// Repository System is a coincidence.
/// </para>
/// <para>
/// <b>Two modules, and both edges are ones `02` draws.</b> What is installed comes from the
/// Version Manager and what is declared comes from the Repository Manager, each through its
/// published contract. Reading the installed store directly, or reaching the catalog
/// directly, would work and would be edges the specification does not have.
/// </para>
/// <para>
/// <b>Detecting an update costs nothing and works offline.</b> The version listing decides
/// availability from the shipped catalog, the shipped integrity index and the local cache
/// without touching the network (Section 12.2), so a screen may ask this whenever it opens.
/// </para>
/// <para>
/// <b>Selection never outruns the trust chain.</b> A version with no published digest is a
/// version this application will refuse to install (CR-22, Section 12.6), so offering it as
/// the update would be offering a promise the retrieval path declines to keep. It is
/// reported among the candidates with its reason and it is not chosen. Section 12.5 is not
/// a step that selection may skip on the grounds that verification happens later: an update
/// that verifies nothing is worse than no update, because the user stops looking.
/// </para>
/// </remarks>
internal sealed class UpdateDetectionWorkflow
{
    private readonly IRepositoryOperations _repository;
    private readonly IVersionManager _versions;
    private readonly ILogger _log;

    /// <summary>Creates the workflow over the two modules it is permitted to ask.</summary>
    /// <param name="repository">Lists the declared versions and says which can be had.</param>
    /// <param name="versions">Says which versions are installed on this machine.</param>
    /// <param name="log">Where the developer-facing account of a decision goes.</param>
    public UpdateDetectionWorkflow(
        IRepositoryOperations repository,
        IVersionManager versions,
        ILogger log)
    {
        _repository = repository;
        _versions = versions;
        _log = log;
    }

    /// <summary>Answers whether an update exists for one Package, and which version it is.</summary>
    /// <param name="packageId">The Package being asked about.</param>
    /// <param name="cancellationToken">Cancels the two reads behind the answer.</param>
    /// <returns>The candidates, the selection, and the reason behind it.</returns>
    public async Task<UpdateAvailability> RunAsync(
        PackageId packageId,
        CancellationToken cancellationToken)
    {
        var installed = await _versions.InstalledAsync(packageId, cancellationToken).ConfigureAwait(false);

        if (installed.Count == 0)
        {
            // An answer, not a failure. The listing is not fetched at all: without an
            // installed version there is nothing to compare against, and reporting every
            // declared version as "newer" would turn a question about updating into an
            // invitation to install.
            return new UpdateAvailability
            {
                PackageId = packageId,
                Reason = UpdateAvailabilityReason.NotInstalled,
                Newer = [],
            };
        }

        // Newest first is the Version Manager's own contract, so the head is the version an
        // update moves from. Re-deriving it here would be a second ordering rule, and the
        // one that gets version ordering wrong offers a downgrade and calls it an update.
        var current = installed[0].Version;

        var listing = await _repository.VersionsAsync(packageId, cancellationToken).ConfigureAwait(false);

        if (listing.Versions.Count == 0)
        {
            // The catalog could not be read, or holds no entry under this identifier. Never
            // reported as "already newest": one says the user is up to date and the other
            // says nothing could be established, and only the second is honest here.
            _log.LogWarning(
                "No declared versions could be listed for {Package}; no update was detected",
                packageId.Value);

            return new UpdateAvailability
            {
                PackageId = packageId,
                InstalledVersion = current,
                Reason = UpdateAvailabilityReason.VersionsUnavailable,
                Newer = [],
                Problems = listing.Problems,
            };
        }

        // Where an update may not leave its release line, each line that is installed is asked about: a
        // developer who has 8.6 beside 8.5 still wants to hear of the next 8.5. The newest line first.
        var starts = listing.UpdateLine is { } numbers
            ? installed.Select(record => record.Version).DistinctBy(version => PackageVersion.LineOf(version, numbers)).ToArray()
            : [current];
        var answers = starts.Select(start => Judge(packageId, start, listing)).ToArray();

        return (Array.Find(answers, answer => answer.IsUpdateAvailable) ?? answers[0]) with
        {
            NextLineVersion = NextLine(current, listing),
        };
    }

    /// <summary>
    /// The newest version of a release line that is newer than every installed one, or null. No update
    /// leads there: it is installed beside what is there (CR-75).
    /// </summary>
    private static string? NextLine(string newestInstalled, VersionListing listing) =>
        listing.UpdateLine is not null && PackageVersion.TryParse(newestInstalled, out var installed)
            ? listing.Versions.FirstOrDefault(version =>
                IsNewerThan(version, installed.Value) && !IsReachable(version, newestInstalled, listing.UpdateLine) && IsObtainable(version))?.Version
            : null;

    /// <summary>Whether one installed version can be updated, and to what.</summary>
    private UpdateAvailability Judge(PackageId packageId, string current, VersionListing listing)
    {
        if (!PackageVersion.TryParse(current, out var installedOrder))
        {
            // Nothing can be shown to be newer than a version this build cannot order, and
            // an unordered comparison is how a downgrade gets offered as an update. It
            // should be unreachable — an installed version came from a declaration the
            // validator accepted — so it is reported as an answer that could not be
            // established rather than dressed up as one that could.
            _log.LogWarning(
                "The installed version {Version} of {Package} cannot be ordered; no update was detected",
                current,
                packageId.Value);

            return new UpdateAvailability
            {
                PackageId = packageId,
                InstalledVersion = current,
                Reason = UpdateAvailabilityReason.VersionsUnavailable,
                Newer = [],
                Problems = listing.Problems,
            };
        }

        // The listing is already newest first, and the order is preserved: it is what makes
        // "the first obtainable candidate" mean "the newest obtainable candidate".
        var newer = listing.Versions
            .Where(version => IsNewerThan(version, installedOrder.Value) && IsReachable(version, current, listing.UpdateLine))
            .ToArray();

        if (newer.Length == 0)
        {
            return new UpdateAvailability
            {
                PackageId = packageId,
                InstalledVersion = current,
                Reason = UpdateAvailabilityReason.AlreadyNewest,
                Newer = [],
                Problems = listing.Problems,
            };
        }

        var selected = Array.Find(newer, IsObtainable);

        if (selected is null)
        {
            // Newer versions exist and none of them can be verified — today's state for
            // every shipped Package, because the integrity index carries placeholders. Said
            // plainly, because the alternative is a user who is told they are up to date
            // while a release they can see on the vendor's site sits unavailable behind a
            // reason nothing mentioned.
            _log.LogInformation(
                "{Count} newer version(s) of {Package} are declared and none can be obtained",
                newer.Length,
                packageId.Value);

            return new UpdateAvailability
            {
                PackageId = packageId,
                InstalledVersion = current,
                Reason = UpdateAvailabilityReason.NewerVersionNotObtainable,
                Newer = newer,
                Problems = listing.Problems,
            };
        }

        _log.LogInformation(
            "An update for {Package} is available: {From} to {To}",
            packageId.Value,
            current,
            selected.Version);

        return new UpdateAvailability
        {
            PackageId = packageId,
            InstalledVersion = current,
            SelectedVersion = selected.Version,
            Reason = UpdateAvailabilityReason.UpdateAvailable,
            Newer = newer,
            Problems = listing.Problems,
        };
    }

    /// <summary>Whether a declared version is strictly newer than the installed one.</summary>
    /// <remarks>
    /// Strictly, so a re-declaration of what is already installed is not offered as an
    /// update — the installation path refuses a version that is already present, and
    /// offering it would produce a refusal the user was invited into. A version this build
    /// cannot order is not newer either: it cannot be <em>shown</em> to be, and the
    /// permissive answer to a question nobody can answer is the one that offers a downgrade.
    /// </remarks>
    /// <summary>
    /// Whether an update may go there. A database whose next release line cannot read this one's
    /// files would be updated into something that does not start (CR-56).
    /// </summary>
    private static bool IsReachable(AvailableVersion candidate, string current, int? line) =>
        line is not { } numbers ||
        PackageVersion.LineOf(candidate.Version, numbers) == PackageVersion.LineOf(current, numbers);

    private static bool IsNewerThan(AvailableVersion candidate, PackageVersion installed) =>
        PackageVersion.TryParse(candidate.Version, out var order) && order.Value > installed;

    /// <summary>Whether an update could actually take this version today.</summary>
    /// <remarks>
    /// The same two states the search counts as obtainable, and for the same reason: cached
    /// and obtainable differ only in where the bytes come from, and both verify against the
    /// shipped index on retrieval (Section 12.6). Every other state is a refusal the
    /// retrieval path would make later — no published digest, a location this application
    /// will not fetch from, every supplying repository switched off, or a repository that
    /// could not be reached — and selecting one would move that refusal from before the
    /// user's choice to after it.
    /// </remarks>
    private static bool IsObtainable(AvailableVersion candidate) =>
        candidate.Availability is VersionAvailability.Obtainable or VersionAvailability.Cached;
}
