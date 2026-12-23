using System.Text.RegularExpressions;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using Microsoft.Extensions.Logging;

namespace DevServer.Packages.Declarations;

/// <summary>
/// Reads each provider's own list of versions and adds what is new to the catalog.
/// </summary>
/// <remarks>
/// <para>
/// CR-54. <b>What this trusts, stated plainly.</b> A shipped version is verified against a
/// digest recorded when the application was built. A version found here is verified against what
/// its provider publishes at the moment of the check, read over HTTPS from an address the
/// declaration fixes. That catches a damaged file, a broken mirror and a tampered download. It
/// does not catch a provider whose own site has been taken over, which only a signature made
/// elsewhere can. Where a declaration names a signature and a key shipped with this application,
/// that signature is required.
/// </para>
/// <para>
/// A version with nothing to verify it is not offered, and the next older one of its line is
/// tried: providers announce a version before its Windows file is ready.
/// </para>
/// </remarks>
public sealed class ProviderReleases : IProviderReleases
{
    /// <summary>How far back one line is followed when its newest version is not ready.</summary>
    private const int AttemptsPerLine = 3;

    private readonly PackageCatalogProvider _catalog;
    private readonly IProviderDocumentSource _documents;
    private readonly IProviderReleaseStore _store;
    private readonly IInstalledPackageStore _installed;
    private readonly IClock _clock;
    private readonly ILogger<ProviderReleases> _log;

    private readonly Lock _gate = new();
    private Task<ProviderCheck>? _running;

    private IReadOnlyDictionary<string, ProviderRelease> _known =
        new Dictionary<string, ProviderRelease>(StringComparer.Ordinal);

    public ProviderReleases(
        PackageCatalogProvider catalog,
        IProviderDocumentSource documents,
        IProviderReleaseStore store,
        IInstalledPackageStore installed,
        IClock clock,
        ILogger<ProviderReleases> log)
    {
        _catalog = catalog;
        _documents = documents;
        _store = store;
        _installed = installed;
        _clock = clock;
        _log = log;
    }

    public DateTimeOffset? LastChecked { get; private set; }

    public async Task LoadAsync(CancellationToken cancellationToken = default)
    {
        var stored = await _store.ReadAsync(cancellationToken).ConfigureAwait(false);

        LastChecked = stored.CheckedAt;
        Publish(stored.Releases);
    }

    public Task<ProviderCheck> CheckAsync(CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            if (_running is not { IsCompleted: false })
            {
                _running = Task.Run(() => RunAsync(cancellationToken), cancellationToken);
            }

            return _running;
        }
    }

    public ProviderIntegrity? Integrity(string reference)
    {
        foreach (var whole in _known.Values)
        {
            if (whole.Parts.FirstOrDefault(part => whole.ReferenceOf(part) == reference) is { } part)
            {
                return new ProviderIntegrity(part.Hash, null, null, null);
            }
        }

        if (!_known.TryGetValue(reference, out var release) ||
            _catalog.Shipped.Find(release.PackageId).Value?.Updates is not { } feed)
        {
            return null;
        }

        return new ProviderIntegrity(release.Hash, release.Signature, feed.SignatureKey, feed.SignatureFingerprint);
    }

    private async Task<ProviderCheck> RunAsync(CancellationToken cancellationToken)
    {
        var before = _known;
        var feeds = _catalog.Shipped.Declarations.Where(declaration => declaration.Updates is not null).ToArray();

        var results = await Task
            .WhenAll(feeds.Select(declaration => ReadAsync(declaration, declaration.Updates!, before, cancellationToken)))
            .ConfigureAwait(false);

        var found = results.SelectMany(result => result.Found).ToArray();
        var kept = await StillNeededAsync(before.Values, found, cancellationToken).ConfigureAwait(false);

        LastChecked = _clock.UtcNow;
        Publish([.. found, .. kept]);

        await _store
            .WriteAsync(new StoredReleases(LastChecked, [.. _known.Values]), cancellationToken)
            .ConfigureAwait(false);

        var added = _known.Values.Where(release => !before.ContainsKey(release.Reference)).ToArray();

        _log.LogInformation(
            "Asked {Count} provider(s) for newer versions: {Added} found, {Unread} could not be read",
            feeds.Length, added.Length, results.Count(result => !result.Complete));

        return new ProviderCheck
        {
            Added = added,
            Unread = [.. feeds.Where((_, index) => !results[index].Complete).Select(declaration => declaration.Name)],
        };
    }

    /// <summary>
    /// What an earlier check found and this one did not, where it is still wanted.
    /// </summary>
    /// <remarks>
    /// An installed version stays, because a repair downloads it again. So does the newest one
    /// of a line whose list could not be read this time: being offline must not take away a
    /// version that was on offer yesterday.
    /// </remarks>
    private async Task<IReadOnlyList<ProviderRelease>> StillNeededAsync(
        IEnumerable<ProviderRelease> before,
        IReadOnlyCollection<ProviderRelease> found,
        CancellationToken cancellationToken)
    {
        var installed = (await _installed.GetAllAsync(cancellationToken).ConfigureAwait(false))
            .Select(record => $"{record.PackageId.Value}/{record.Version}")
            .ToHashSet(StringComparer.Ordinal);

        var current = found.Select(release => release.Reference).ToHashSet(StringComparer.Ordinal);
        var lines = found.Select(LineKey).ToHashSet(StringComparer.Ordinal);

        return [.. before.Where(release =>
            !current.Contains(release.Reference) &&
            (installed.Contains(release.Reference) || !lines.Contains(LineKey(release))))];
    }

    private string LineKey(ProviderRelease release) =>
        _catalog.Shipped.Find(release.PackageId).Value?.Updates is { } feed
            ? $"{release.PackageId.Value}/{UpdateFeedReader.LineOf(feed, release.Version)}"
            : release.Reference;

    private sealed record FeedResult(IReadOnlyList<ProviderRelease> Found, bool Complete);

    private async Task<FeedResult> ReadAsync(
        PackageDeclaration declaration,
        UpdateFeed feed,
        IReadOnlyDictionary<string, ProviderRelease> before,
        CancellationToken cancellationToken)
    {
        var releases = new List<ProviderRelease>();
        var complete = true;

        foreach (var list in feed.Lists)
        {
            try
            {
                var document = await _documents.ReadAsync(list, cancellationToken).ConfigureAwait(false);

                if (document.Value is not { } text)
                {
                    complete = false;
                    continue;
                }

                var candidates = UpdateFeedReader.Candidates(feed, text);

                if (candidates.Count == 0)
                {
                    // An answer with no version in it is a list whose format changed.
                    _log.LogWarning("{List} names no version this build can read", list);
                    complete = false;
                }

                foreach (var line in Newer(declaration, feed, candidates))
                {
                    foreach (var candidate in line.Take(AttemptsPerLine))
                    {
                        var release = before.GetValueOrDefault($"{declaration.Id.Value}/{candidate.Version}")
                            ?? await VerifiableAsync(declaration.Id, feed, candidate, cancellationToken).ConfigureAwait(false);

                        if (release is not null)
                        {
                            releases.Add(release);
                            break;
                        }
                    }
                }
            }
            catch (RegexMatchTimeoutException ex)
            {
                _log.LogWarning(ex, "{List} could not be read in time", list);
                complete = false;
            }
        }

        return new FeedResult([.. releases.DistinctBy(release => release.Reference)], complete);
    }

    /// <summary>
    /// The versions worth offering: newer than what shipped for their line, in a line at least
    /// as new as the oldest one shipped.
    /// </summary>
    private static IEnumerable<IGrouping<string, FeedCandidate>> Newer(
        PackageDeclaration declaration,
        UpdateFeed feed,
        IReadOnlyList<FeedCandidate> candidates)
    {
        // The newest shipped version of each line.
        var shipped = declaration.Versions
            .GroupBy(version => UpdateFeedReader.LineOf(feed, version.Version), StringComparer.Ordinal)
            .ToDictionary(line => line.Key, line => line.Max(version => Order(version.Version)), StringComparer.Ordinal);

        var oldest = shipped.Keys.Min(Order);

        return candidates
            .GroupBy(candidate => UpdateFeedReader.LineOf(feed, candidate.Version), StringComparer.Ordinal)
            .Where(line => Order(line.Key) >= oldest)
            .SelectMany(line => line.Where(candidate =>
                !shipped.TryGetValue(line.Key, out var newest) || candidate.Order > newest))
            .GroupBy(candidate => UpdateFeedReader.LineOf(feed, candidate.Version), StringComparer.Ordinal);
    }

    private static PackageVersion Order(string version) =>
        PackageVersion.TryParse(version, out var order) ? order.Value : default;

    /// <summary>The release, once its provider's digest or signature has been read; otherwise null.</summary>
    private async Task<ProviderRelease?> VerifiableAsync(
        PackageId packageId,
        UpdateFeed feed,
        FeedCandidate candidate,
        CancellationToken cancellationToken)
    {
        var hash = candidate.Hash;
        string? signature = null;

        if (feed.ChecksumLocation is { } checksum)
        {
            var document = await _documents
                .ReadAsync(UpdateFeedReader.Expand(checksum, candidate.Parts), cancellationToken)
                .ConfigureAwait(false);

            hash = document.Value is { } text ? UpdateFeedReader.Checksum(feed, candidate, text) : null;
        }

        if (feed.SignatureLocation is { } location)
        {
            var document = await _documents
                .ReadAsync(UpdateFeedReader.Expand(location, candidate.Parts), cancellationToken)
                .ConfigureAwait(false);

            signature = document.Value;
        }

        if (hash is null && signature is null)
        {
            _log.LogInformation(
                "{Package} {Version} is listed but has nothing published to verify it yet",
                packageId.Value, candidate.Version);

            return null;
        }

        var parts = new List<ProviderPart>();

        foreach (var part in feed.Parts)
        {
            var document = await _documents
                .ReadAsync(UpdateFeedReader.Expand(part.Reference, candidate.Parts), cancellationToken)
                .ConfigureAwait(false);

            // One that cannot be verified makes the whole version unusable.
            if (document.Value is not { } text || UpdateFeedReader.Checksum(feed, candidate, text) is not { } digest)
            {
                return null;
            }

            parts.Add(new ProviderPart(part.Name, UpdateFeedReader.Expand(part.Source, candidate.Parts), digest));
        }

        return new ProviderRelease
        {
            PackageId = packageId,
            Version = candidate.Version,
            Source = UpdateFeedReader.Expand(feed.Source, candidate.Parts),
            Alternatives = [.. feed.Alternatives.Select(address => UpdateFeedReader.Expand(address, candidate.Parts))],
            Hash = hash,
            Signature = signature,
            Parts = parts,
        };
    }

    /// <summary>Makes the usable releases part of the catalog every screen and operation reads.</summary>
    private void Publish(IEnumerable<ProviderRelease> releases)
    {
        var usable = releases.Where(IsUsable).DistinctBy(release => release.Reference).ToArray();

        // The digests first: a version is never in the catalog before it can be verified.
        _known = usable.ToDictionary(release => release.Reference, StringComparer.Ordinal);
        _catalog.Extend(usable);
    }

    /// <summary>
    /// Whether a stored release still belongs: the declaration may have changed since, and the
    /// file is one anyone could have edited.
    /// </summary>
    private bool IsUsable(ProviderRelease release)
    {
        if (_catalog.Shipped.Find(release.PackageId).Value is not { Updates: { } feed } declaration ||
            declaration.Versions.Any(version => string.Equals(version.Version, release.Version, StringComparison.Ordinal)))
        {
            return false;
        }

        var verifiable = feed.SignatureLocation is null
            ? release.Hash is not null
            : release.Signature is not null;

        return verifiable
            && SameServer(release.Source, feed.Source)
            && release.Alternatives.Count == feed.Alternatives.Count
            && release.Alternatives.Zip(feed.Alternatives).All(pair => SameServer(pair.First, pair.Second))
            && release.Parts.Count == feed.Parts.Count
            && release.Parts.Zip(feed.Parts).All(pair => pair.First.Name == pair.Second.Name && SameServer(pair.First.Source, pair.Second.Source));
    }

    private static bool SameServer(string address, string template) =>
        Uri.TryCreate(address, UriKind.Absolute, out var actual) &&
        Uri.TryCreate(UpdateFeedReader.Expand(template, new Dictionary<string, string>()), UriKind.Absolute, out var declared) &&
        actual.Scheme == Uri.UriSchemeHttps &&
        string.Equals(actual.Authority, declared.Authority, StringComparison.OrdinalIgnoreCase);
}
