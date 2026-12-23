using System.Text.RegularExpressions;
using DevServer.Core.Domain;

namespace DevServer.Packages.Declarations;

/// <summary>
/// Where a Package's provider lists its versions, and how to read that list.
/// </summary>
/// <remarks>
/// Declared rather than coded (Rule 3): each provider publishes in a format of its own, and the
/// difference between them is an address and a pattern. Every address a file is downloaded from
/// is composed from a template here, so the text a provider serves can supply a version number
/// and never the server the file comes from.
/// </remarks>
public sealed record UpdateFeed
{
    /// <summary>The documents that list versions.</summary>
    public required IReadOnlyList<string> Lists { get; init; }

    /// <summary>
    /// Matches one version in a list. Names <c>version</c>, and may name <c>sha256</c> and any
    /// other part the templates need.
    /// </summary>
    public required string Pattern { get; init; }

    /// <summary>
    /// How the version is written, from the parts the pattern names, or null when it names
    /// <c>version</c> itself. For a module, whose own version comes after the line it is made for.
    /// </summary>
    public string? VersionTemplate { get; init; }

    /// <summary>
    /// How many leading numbers make one release line. The newest version of each line is offered.
    /// </summary>
    public required int Line { get; init; }

    /// <summary>
    /// Whether an update stays in the release line it started from. For a Package whose data the
    /// next line cannot read, or that Projects are written for: it is installed beside the old one.
    /// </summary>
    public bool StaysInLine { get; init; }

    public required string Source { get; init; }

    public IReadOnlyList<string> Alternatives { get; init; } = [];

    /// <summary>
    /// Where the further archives of a version are (CR-80). The reference of each is the address of its
    /// digest, read as <see cref="ChecksumPattern"/> says.
    /// </summary>
    public IReadOnlyList<DeclaredPart> Parts { get; init; } = [];

    /// <summary>The document that holds the digest, when the list itself does not.</summary>
    public string? ChecksumLocation { get; init; }

    /// <summary>Matches the digest in that document, naming it <c>sha256</c>.</summary>
    public string? ChecksumPattern { get; init; }

    /// <summary>The detached signature, for a provider that publishes no SHA-256.</summary>
    public string? SignatureLocation { get; init; }

    /// <summary>The key shipped with this application that must have made it.</summary>
    public string? SignatureKey { get; init; }

    public string? SignatureFingerprint { get; init; }
}

/// <summary>One version a list names, before anything is known about how to verify it.</summary>
internal sealed record FeedCandidate(
    PackageVersion Order,
    string Version,
    string? Hash,
    IReadOnlyDictionary<string, string> Parts);

/// <summary>Reads a provider's documents. No IO: it is handed the text.</summary>
internal static partial class UpdateFeedReader
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(5);

    private const string VersionPart = "version";

    /// <summary>What a pattern calls the digest. A provider publishes one or the other.</summary>
    internal static readonly string[] HashParts = ["sha256", "sha512"];

    /// <summary>Every version a document names, each once, newest first.</summary>
    public static IReadOnlyList<FeedCandidate> Candidates(UpdateFeed feed, string text)
    {
        var found = new Dictionary<string, FeedCandidate>(StringComparer.Ordinal);

        foreach (Match match in Regex.Matches(text, feed.Pattern, RegexOptions.CultureInvariant | RegexOptions.Singleline, Limit))
        {
            var parts = match.Groups.Values
                .Where(group => group.Success && !char.IsAsciiDigit(group.Name[0]))
                .ToDictionary(group => group.Name, group => group.Value, StringComparer.Ordinal);

            if (feed.VersionTemplate is { } template)
            {
                parts[VersionPart] = Expand(template, parts);
            }

            // Each part goes into an address and the version into a folder name, so nothing that
            // could leave either is accepted.
            if (!parts.TryGetValue(VersionPart, out var version) ||
                !VersionText().IsMatch(version) ||
                parts.Any(part => !PartText().IsMatch(part.Value) || part.Value.Contains("..", StringComparison.Ordinal)) ||
                !PackageVersion.TryParse(version, out var order))
            {
                continue;
            }

            found.TryAdd(version, new FeedCandidate(
                order.Value, version, Digest(HashParts.Select(part => parts.GetValueOrDefault(part)).FirstOrDefault(value => value is not null)), parts));
        }

        return [.. found.Values.OrderByDescending(candidate => candidate.Order)];
    }

    /// <summary>Puts what was read into a declared address.</summary>
    public static string Expand(string template, IReadOnlyDictionary<string, string> parts) =>
        PlaceholderText().Replace(template, match =>
            parts.GetValueOrDefault(match.Groups[1].Value) ?? match.Value);

    /// <summary>The digest a checksum document gives for one version, or null.</summary>
    public static string? Checksum(UpdateFeed feed, FeedCandidate candidate, string text)
    {
        if (feed.ChecksumPattern is not { } template)
        {
            return null;
        }

        var pattern = template;

        foreach (var (name, value) in candidate.Parts)
        {
            pattern = pattern.Replace("{" + name + "}", Regex.Escape(value), StringComparison.Ordinal);
        }

        var match = Regex.Match(text, pattern, RegexOptions.CultureInvariant, Limit);

        return match.Success
            ? Digest(HashParts.Select(part => match.Groups[part]).FirstOrDefault(group => group.Success)?.Value)
            : null;
    }

    /// <summary>The release line a version belongs to: its leading numbers, such as "8.5".</summary>
    public static string LineOf(UpdateFeed feed, string version) =>
        PackageVersion.LineOf(version, feed.Line);

    /// <summary>The parts a template names.</summary>
    public static IReadOnlyList<string> PartsOf(string template) =>
        [.. PlaceholderText().Matches(template).Select(match => match.Groups[1].Value)];

    private static string? Digest(string? candidate) =>
        candidate is not null && DigestText().IsMatch(candidate) ? candidate.ToLowerInvariant() : null;

    [GeneratedRegex(@"^\d+(\.\d+){1,4}$", RegexOptions.CultureInvariant)]
    private static partial Regex VersionText();

    [GeneratedRegex(@"^[A-Za-z0-9._-]+$", RegexOptions.CultureInvariant)]
    private static partial Regex PartText();

    [GeneratedRegex(@"^(?:[0-9A-Fa-f]{64}|[0-9A-Fa-f]{128})$", RegexOptions.CultureInvariant)]
    private static partial Regex DigestText();

    [GeneratedRegex(@"\{(\w+)\}", RegexOptions.CultureInvariant)]
    private static partial Regex PlaceholderText();
}
