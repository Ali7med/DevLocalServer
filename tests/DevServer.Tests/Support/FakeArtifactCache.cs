using DevServer.Core.Abstractions;
using DevServer.Core.Domain;

namespace DevServer.Tests.Support;

/// <summary>
/// An in-memory artifact cache that answers presence from a set, and can be told to refuse
/// every path.
/// </summary>
/// <remarks>
/// <para>
/// Exists so that a module test can exercise "already available offline" without writing
/// hundreds of megabytes to a temporary directory. What is under test at that level is
/// what the module does with the answer, not how a file system reports a file.
/// </para>
/// <para>
/// <b>It cannot report an artifact as verified, because the contract cannot.</b> That is
/// not an omission to be filled in later: verification belongs to
/// <see cref="IArtifactSource"/> and runs on every retrieval, cache hit included (§12.6).
/// A double that offered a "this one is valid" switch would let a caller be written that
/// trusts it, and that caller would pass here and install unverified content on a real
/// machine (C45).
/// </para>
/// <para>
/// The layout this double composes is its own and is deliberately not the product's. The
/// realization is the single authority on where artifacts live; a double that tried to
/// reproduce that layout would be the second copy of it the design exists to prevent, and
/// it would drift the first time the real one changed.
/// </para>
/// </remarks>
internal sealed class FakeArtifactCache : IArtifactCache
{
    private readonly List<CacheQuery> _queries = [];

    /// <summary>Where this double says artifacts would live.</summary>
    /// <remarks>
    /// Under the system temporary directory by default. No machine-specific path is
    /// written down anywhere: a test that hard-codes one passes on the machine it was
    /// written on and nowhere else.
    /// </remarks>
    public string Root { get; init; } =
        Path.Combine(Path.GetTempPath(), "DevServer.Tests", "cache");

    /// <summary>Identities reported as present, as <c>id/version</c>.</summary>
    /// <remarks>
    /// A set rather than a single switch, so a test can describe the case that actually
    /// occurs: one version of a Package cached and another not. "Everything is cached" and
    /// "nothing is" are both states in which a caller that ignores the answer still passes.
    /// </remarks>
    public HashSet<string> Present { get; } = new(StringComparer.Ordinal);

    /// <summary>When true, no path resolves and nothing is ever reported as present.</summary>
    /// <remarks>
    /// The refusal switch: it stands for an identity or location that cannot be reduced to
    /// a path inside the cache root. Refused, never sanitized — a caller that quietly
    /// carried on with a repaired path is the defect this switch exposes.
    /// </remarks>
    public bool RefusesEveryPath { get; init; }

    /// <summary>When set, every question put to this cache throws it instead of answering.</summary>
    /// <remarks>
    /// <para>
    /// A genuinely unavailable repository, which is a different thing from an empty one: a
    /// cache on a share that has gone away, a directory whose permissions changed, a drive
    /// that has been unmounted. A double that answered "nothing here" instead would let a
    /// caller pass that has no failure handling at all, because there would be no failure —
    /// and the isolation `06`'s availability clause asks for would be untested.
    /// </para>
    /// <para>
    /// The exception is supplied by the test rather than fixed here, so both shapes the real
    /// world produces can be exercised: one that fails immediately and one that gives up
    /// after waiting. Nothing this double is used with may treat those two differently, and
    /// a fixed exception type would hide it if something did.
    /// </para>
    /// <para>
    /// The question is still recorded before it throws. A caller that asks a broken cache
    /// once and a caller that asks it once per version behave identically from the outside
    /// and differ only in <see cref="Queries"/>.
    /// </para>
    /// </remarks>
    public Exception? Unavailable { get; init; }

    /// <summary>Every question asked of the cache, in order.</summary>
    public IReadOnlyList<CacheQuery> Queries => _queries;

    /// <summary>Reports presence for an identity, and records that it was asked.</summary>
    public Task<bool> ContainsAsync(
        PackageId packageId,
        string version,
        string location,
        CancellationToken cancellationToken = default)
    {
        _queries.Add(new CacheQuery(packageId, version, location));

        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromResult(false);
        }

        if (Unavailable is not null)
        {
            throw Unavailable;
        }

        return Task.FromResult(
            !RefusesEveryPath && Present.Contains(KeyFor(packageId, version)));
    }

    /// <summary>Composes this double's own path, or refuses.</summary>
    public string? ResolvePath(PackageId packageId, string version, string location)
    {
        _queries.Add(new CacheQuery(packageId, version, location));

        // The same failure on both members, because the real thing would not be broken for
        // one question and working for the other. A double that answered here while
        // throwing there would let a caller route around the outage and still pass.
        if (Unavailable is not null)
        {
            throw Unavailable;
        }

        if (RefusesEveryPath)
        {
            return null;
        }

        var name = Uri.TryCreate(location, UriKind.Absolute, out var uri)
            ? Path.GetFileName(uri.LocalPath)
            : Path.GetFileName(location);

        return string.IsNullOrWhiteSpace(name)
            ? null
            : Path.Combine(Root, packageId.Value, version, name);
    }

    /// <summary>What is kept.</summary>
    public List<KeptDownload> Kept { get; } = [];

    public Task<long> ClearAsync(CancellationToken cancellationToken = default) => RemoveAsync([.. Kept], cancellationToken);

    public Task<IReadOnlyList<KeptDownload>> ListAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<KeptDownload>>([.. Kept]);

    public Task<long> RemoveAsync(IReadOnlyCollection<KeptDownload> kept, CancellationToken cancellationToken = default)
    {
        Kept.RemoveAll(kept.Contains);
        return Task.FromResult(kept.Sum(entry => entry.SizeInBytes));
    }

    /// <summary>Marks one version as already present.</summary>
    public void MarkPresent(PackageId packageId, string version) =>
        Present.Add(KeyFor(packageId, version));

    /// <summary>The key <see cref="Present"/> is held under.</summary>
    private static string KeyFor(PackageId packageId, string version) =>
        $"{packageId.Value}/{version}";
}

/// <summary>One question put to <see cref="FakeArtifactCache"/>.</summary>
/// <remarks>
/// Recorded so a test can assert <em>which</em> version was asked about. A caller that
/// checks availability for the wrong version reports the wrong thing while looking, from
/// the outside, like a caller that works.
/// </remarks>
/// <param name="PackageId">The Package asked about.</param>
/// <param name="Version">The version asked about.</param>
/// <param name="Location">The location as the declaration names it.</param>
internal sealed record CacheQuery(PackageId PackageId, string Version, string Location);
