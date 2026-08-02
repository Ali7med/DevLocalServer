using DevServer.Core.Domain;

namespace DevServer.Core.Abstractions;

/// <summary>
/// Answers where a retrieved artifact would live, and whether it is already there.
/// </summary>
/// <remarks>
/// <para>
/// Split out of the retrieval path so that <em>one</em> type decides the cache layout.
/// Availability reporting has to answer "is this version already here" without downloading
/// anything, and the obvious way to do that — a second piece of code composing the same
/// path — is how two path layouts come to exist. They agree in testing and disagree on the
/// machine of whoever set a different download directory.
/// </para>
/// <para>
/// <b>This contract cannot say an artifact is usable, only that a file is present.</b>
/// That distinction is deliberate: verification belongs to <see cref="IArtifactSource"/>
/// and happens on every retrieval, cache hit included (Section 12.6). A cache that could
/// pronounce something verified would be a second trust root, and the cheapest way to get
/// arbitrary content installed would be to put a file in a folder.
/// </para>
/// </remarks>
public interface IArtifactCache
{
    /// <summary>
    /// True when an artifact for this version is already present locally.
    /// </summary>
    /// <remarks>
    /// Presence, not validity. A caller may report "available offline" from this; a caller
    /// may not skip verification because of it.
    /// </remarks>
    Task<bool> ContainsAsync(
        PackageId packageId,
        string version,
        string location,
        CancellationToken cancellationToken = default);

    /// <summary>Where an artifact for this version would be stored.</summary>
    /// <remarks>
    /// Returns null when the identity or location cannot be reduced to a path that stays
    /// inside the cache root. Refused rather than sanitized: a location that escapes its
    /// root is a condition to report, and quietly rewriting it would hide the fact that
    /// something produced it.
    /// </remarks>
    string? ResolvePath(PackageId packageId, string version, string location);
}
