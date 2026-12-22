using DevServer.Core.Domain;
using DevServer.Core.Results;

namespace DevServer.Core.Abstractions;

/// <summary>
/// Obtains an artifact and hands it back only after it has been verified.
/// </summary>
/// <remarks>
/// <para>
/// <b>There is no method here that returns an unverified artifact, and that is the whole
/// design.</b> Verification happens inside retrieval rather than beside it, so no caller
/// can forget it and no future caller can be written that forgets it. A contract shaped
/// as "download" plus "verify" is a contract where the second call is one refactor away
/// from being dropped — and the failure is silent until the day it matters.
/// </para>
/// <para>
/// Two independent origins meet here (Section 12.6). The bytes come from the vendor's own
/// distribution point, named per version in the shipped declaration; the expected hash
/// comes from the integrity index shipped with this application. A source that supplied
/// both would prove only that a file matches what that same file said it should be
/// (C45).
/// </para>
/// <para>
/// This is the Phase 2 half of the Repository System (CR-22). What Phase 4 adds — search,
/// cross-repository version listing, availability reporting — has no consumer yet, and
/// the catalog in Phase 2 is shipped, closed and known. The realization built now is the
/// one that ships; Phase 4 extends the surface rather than replacing it.
/// </para>
/// </remarks>
public interface IArtifactSource
{
    /// <summary>
    /// Retrieves one artifact, verifies it, and reports where it landed.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The local cache is consulted first, and <b>a cache hit is verified against the same
    /// index as a fresh download</b>. Skipping verification on a cache hit would make the
    /// cache directory the cheapest way to get arbitrary content extracted on the machine.
    /// </para>
    /// <para>
    /// A failed retrieval is a reported condition, never a reason to lower the bar:
    /// falling back to an unencrypted transport, accepting an unexpected certificate, or
    /// returning the file anyway are all prohibited (Section 12.5 rule 1).
    /// </para>
    /// </remarks>
    Task<OperationResult<RetrievedArtifact>> RetrieveAsync(
        ArtifactRequest request,
        IProgress<RetrievalProgress>? progress = null,
        CancellationToken cancellationToken = default);
}

/// <summary>What to retrieve, and what it must turn out to be.</summary>
public sealed record ArtifactRequest
{
    /// <summary>The Package the artifact belongs to.</summary>
    public required PackageId PackageId { get; init; }

    /// <summary>The version being installed.</summary>
    public required string Version { get; init; }

    /// <summary>
    /// Where the artifact lives, as the declaration names it.
    /// </summary>
    /// <remarks>
    /// The vendor's own distribution point (CR-6). It must be an absolute HTTPS location:
    /// an <c>http</c> location is refused rather than upgraded, because silently repairing
    /// a declaration hides the fact that a declaration said something it should not have.
    /// </remarks>
    public required string Location { get; init; }

    /// <summary>
    /// Other addresses serving the same file, tried in order when <see cref="Location"/> fails.
    /// </summary>
    /// <remarks>
    /// Held to the same HTTPS rule and verified against the same
    /// <see cref="IntegrityReference"/>: which address answered changes nothing about trust.
    /// </remarks>
    public IReadOnlyList<string> AlternativeLocations { get; init; } = [];

    /// <summary>
    /// The entry in the shipped integrity index holding the expected hash.
    /// </summary>
    /// <remarks>
    /// A reference, never the hash. The difference is the entire trust chain: a hash
    /// carried alongside the download location verifies nothing (C45).
    /// </remarks>
    public required string IntegrityReference { get; init; }
}

/// <summary>An artifact that is present locally and has been verified.</summary>
/// <remarks>
/// This type is only ever constructed after verification passed. Its existence is the
/// proof — a caller holding one does not have to ask whether the check was done, and
/// cannot be handed one that skipped it.
/// </remarks>
public sealed record RetrievedArtifact
{
    /// <summary>Where the verified artifact is on this machine.</summary>
    public required string LocalPath { get; init; }

    /// <summary>The hash it was verified against, as lowercase hexadecimal.</summary>
    public required string Hash { get; init; }

    /// <summary>Whether it came from the local cache rather than the network.</summary>
    /// <remarks>
    /// Reported because it explains an installation that finished suspiciously fast, and
    /// because a cache that is never hit is a cache that is not working. It carries no
    /// weaker guarantee: both paths verify.
    /// </remarks>
    public required bool FromCache { get; init; }
}

/// <summary>How far a retrieval has got.</summary>
/// <remarks>
/// <see cref="TotalBytes"/> is null when the source did not say how large the artifact is.
/// Reported as null rather than guessed, so the presentation layer can show activity
/// without showing a progress bar that is lying about how nearly it is done.
/// </remarks>
public sealed record RetrievalProgress
{
    public required long BytesReceived { get; init; }

    public long? TotalBytes { get; init; }

    /// <summary>True once the bytes are in place and the hash is being computed.</summary>
    /// <remarks>
    /// A separate phase because it is separately slow on a large archive, and a transfer
    /// that appears finished while the application is still working looks like a hang.
    /// </remarks>
    public bool Verifying { get; init; }
}

/// <summary>
/// The trust root: expected hashes, shipped and versioned with the application.
/// </summary>
/// <remarks>
/// Shipped content, so it is replaced only by an application update and lives where a
/// standard user cannot write (`13` §7.3). That is what makes it independent of the
/// declaration that names the download location — and independence is the only property
/// that makes verification mean anything (Section 12.5 rule 2).
/// </remarks>
public interface IIntegrityIndex
{
    /// <summary>
    /// The expected hash for one reference, or a reported problem when there is none.
    /// </summary>
    /// <remarks>
    /// A missing entry is a failure, never a pass. "No hash recorded, so anything matches"
    /// is the defect that turns a verified installer into an unverified one, and it
    /// appears the moment someone adds a version to a declaration and forgets the index.
    /// </remarks>
    Task<OperationResult<ArtifactIntegrity>> LookupAsync(
        string reference,
        CancellationToken cancellationToken = default);
}

/// <summary>What an artifact must hash to.</summary>
public sealed record ArtifactIntegrity
{
    /// <summary>The reference this entry answers to.</summary>
    public required string Reference { get; init; }

    /// <summary>
    /// The hash algorithm, named rather than assumed.
    /// </summary>
    /// <remarks>
    /// Named so that a future entry can move to a stronger algorithm without every older
    /// entry becoming ambiguous, and so that an entry naming an algorithm this build does
    /// not implement is refused rather than compared with the wrong one.
    /// </remarks>
    public required string Algorithm { get; init; }

    /// <summary>The expected hash, lowercase hexadecimal.</summary>
    /// <remarks>
    /// Null only beside a <see cref="Signature"/>: a provider that publishes no SHA-256 signs its
    /// files instead (CR-54). An entry with neither verifies nothing and is refused.
    /// </remarks>
    public required string? Hash { get; init; }

    /// <summary>The expected size in bytes, when the index records one.</summary>
    /// <remarks>
    /// Cheap to check before spending time hashing a multi-hundred-megabyte file, and it
    /// turns the common accident — a truncated download, an error page saved as an archive
    /// — into an immediate, specific report instead of a hash mismatch that says nothing
    /// about why.
    /// </remarks>
    public long? SizeInBytes { get; init; }

    /// <summary>The vendor's signature, checked as well as the hash when the index records one.</summary>
    public ArtifactSignature? Signature { get; init; }
}
