using System.IO;
using System.Text.Json;
using DevServer.Core.Abstractions;
using DevServer.Core.Results;
using Microsoft.Extensions.Logging;

namespace DevServer.Infrastructure.Repository;

/// <summary>
/// The trust root: expected hashes read from the index shipped with the application.
/// </summary>
/// <remarks>
/// <para>
/// Read-only by construction, and read from the installation directory rather than from
/// user data. That is the whole point of the second origin (§12.6): an index a standard
/// user could write, or that arrived with the artifact, would prove only that a file
/// matches what that same file said it should be (C45).
/// </para>
/// <para>
/// It does not go through <c>IJsonFileStore</c>. That store answers a corrupt file by
/// moving it aside and continuing from defaults, which is right for a user's settings and
/// wrong here twice over: the installation directory is not writable for a standard user,
/// and "continue from defaults" for a trust root means continuing with no hashes at all.
/// </para>
/// </remarks>
internal sealed class ShippedIntegrityIndex : IIntegrityIndex
{
    /// <summary>The folder under the shipped content directory that holds the index.</summary>
    private const string IntegrityFolder = "Integrity";

    /// <summary>The index file name.</summary>
    private const string IndexFileName = "index.json";

    /// <summary>
    /// The schema this build knows how to read.
    /// </summary>
    /// <remarks>
    /// Checked rather than assumed: a future index whose entries mean something different
    /// must be refused by an old build, not read with the old meaning. Silently reading a
    /// newer format is how a field that stopped meaning "hash" gets compared as one.
    /// </remarks>
    private const string SupportedSchema = "devserver.integrity/1";

    /// <summary>
    /// The only <c>status</c> value that yields a usable entry.
    /// </summary>
    /// <remarks>
    /// An allow-list, so an entry is usable only by saying so. A deny-list of known
    /// placeholder markers would treat every value nobody thought of — a typo, a new
    /// marker added later — as a published hash.
    /// </remarks>
    private const string PublishedStatus = "published";

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private readonly IAppPaths _paths;
    private readonly ILogger<ShippedIntegrityIndex> _log;

    /// <summary>
    /// The parsed index, kept after the first successful read.
    /// </summary>
    /// <remarks>
    /// Unsynchronized on purpose. Two concurrent first lookups may both read the file and
    /// both assign; the content is identical and the assignment is a single reference
    /// write, so the race changes nothing a caller can observe. A lock held across the
    /// read would be the only alternative, and a trust root that serializes every
    /// installation buys nothing.
    /// </remarks>
    private IReadOnlyDictionary<string, IndexEntry>? _entries;

    /// <summary>Creates the index reader over the shipped content directory.</summary>
    /// <summary>What providers published since, asked only for what the shipped file does not hold.</summary>
    private readonly IProviderReleases? _releases;

    public ShippedIntegrityIndex(
        IAppPaths paths,
        ILogger<ShippedIntegrityIndex> log,
        IProviderReleases? releases = null)
    {
        _releases = releases;
        _paths = paths;
        _log = log;
    }

    /// <summary>The absolute path of the shipped index on this machine.</summary>
    private string IndexPath =>
        Path.Combine(_paths.InstallationContentDirectory, IntegrityFolder, IndexFileName);

    /// <summary>Answers what one reference must hash to, or reports why it cannot.</summary>
    /// <remarks>
    /// Every path out of this method that is not a hash is a failure. There is deliberately
    /// no "unknown" outcome a caller could read as permission to proceed.
    /// </remarks>
    public async Task<OperationResult<ArtifactIntegrity>> LookupAsync(
        string reference,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(reference))
        {
            return OperationResult<ArtifactIntegrity>.Failure(Problem.Error(
                ProblemCodes.RepositoryIntegrityEntryMissing,
                component: IntegrityFolder,
                detail: "The request carried no integrity reference."));
        }

        var load = await LoadAsync(cancellationToken).ConfigureAwait(false);

        if (!load.IsSuccess || load.Value is null)
        {
            return load.IsCancelled
                ? OperationResult<ArtifactIntegrity>.Cancelled()
                : OperationResult<ArtifactIntegrity>.Failure([.. load.Problems]);
        }

        // Ordinal. A reference that differs from the index by case is a different
        // reference: matching it loosely would silently verify one version against
        // another version's hash, which is the one mistake this whole path exists to make
        // impossible.
        if (!load.Value.TryGetValue(reference, out var entry))
        {
            if (_releases?.Integrity(reference) is { } published)
            {
                return Interpret(reference, new IndexEntry
                {
                    Reference = reference,

                    // The two have different lengths, and nothing else is accepted from a provider.
                    Algorithm = published.Hash?.Length == 128 ? "sha512" : "sha256",
                    Status = PublishedStatus,
                    Hash = published.Hash,
                    Signature = published.Signature is null
                        ? null
                        : new IndexSignature
                        {
                            Key = published.Key,
                            Fingerprint = published.Fingerprint,
                            Value = published.Signature,
                        },
                });
            }

            _log.LogError("Integrity index has no entry for {Reference}", reference);

            return OperationResult<ArtifactIntegrity>.Failure(Problem.Error(
                ProblemCodes.RepositoryIntegrityEntryMissing,
                component: reference,
                detail: "The declaration names a reference the shipped index does not hold."));
        }

        return Interpret(reference, entry);
    }

    /// <summary>Turns one raw entry into an answer, or into the reason there is none.</summary>
    /// <remarks>
    /// Per entry rather than over the whole document, so one unfilled entry denies its own
    /// artifact and not every other Package in the catalog (CR-10).
    /// </remarks>
    private OperationResult<ArtifactIntegrity> Interpret(string reference, IndexEntry entry)
    {
        if (!string.Equals(entry.Status, PublishedStatus, StringComparison.Ordinal))
        {
            _log.LogError(
                "Integrity entry {Reference} is marked {Status}, not {Published}",
                reference, entry.Status ?? "(none)", PublishedStatus);

            return OperationResult<ArtifactIntegrity>.Failure(Problem.Error(
                ProblemCodes.RepositoryIntegrityEntryPlaceholder,
                component: reference,
                detail: $"Entry status is '{entry.Status ?? "(none)"}'; no vendor hash has been recorded."));
        }

        var algorithm = entry.Algorithm;

        if (string.IsNullOrWhiteSpace(algorithm))
        {
            return Invalid(reference, "The entry names no hash algorithm.");
        }

        var hash = entry.Hash;

        // A hash that is not hexadecimal cannot be the output of any digest this build
        // computes, so it can only ever produce a mismatch. Refused here so the report
        // says "the index entry is wrong" instead of "the vendor's file is wrong".
        // A provider that publishes no SHA-256 gives its signature alone. A shipped entry always
        // records both.
        var signedOnly = hash is null && entry.Signature is not null && _releases?.Integrity(reference) is not null;

        if (!signedOnly && (string.IsNullOrWhiteSpace(hash) || !IsHexadecimal(hash)))
        {
            return Invalid(reference, "The recorded hash is not hexadecimal.");
        }

        if (entry.SizeInBytes is < 0)
        {
            return Invalid(reference, "The recorded size is negative.");
        }

        ArtifactSignature? signature = null;

        if (entry.Signature is { } recorded && !TryReadSignature(recorded, out signature, out var reason))
        {
            return Invalid(reference, reason);
        }

        return OperationResult<ArtifactIntegrity>.Success(new ArtifactIntegrity
        {
            Reference = reference,
            Algorithm = algorithm,

            // Lowercased once here so the comparison downstream is over one representation.
            // A case-insensitive comparison would work too, and would also make the two
            // sides look interchangeable when only one of them is under our control.
            Hash = hash?.ToLowerInvariant(),
            SizeInBytes = entry.SizeInBytes,
            Signature = signature,
        });
    }

    /// <summary>Reads the key an entry names from beside the index.</summary>
    /// <remarks>
    /// An entry that asks for a signature check it cannot have is unusable. Falling back to
    /// the hash alone would drop the check without anyone being told.
    /// </remarks>
    private bool TryReadSignature(IndexSignature recorded, out ArtifactSignature? signature, out string reason)
    {
        signature = null;

        if (string.IsNullOrWhiteSpace(recorded.Value) ||
            string.IsNullOrWhiteSpace(recorded.Fingerprint) ||
            string.IsNullOrWhiteSpace(recorded.Key) ||
            Path.GetFileName(recorded.Key) != recorded.Key)
        {
            reason = "The recorded signature is incomplete.";
            return false;
        }

        try
        {
            signature = new ArtifactSignature
            {
                Value = recorded.Value,
                Fingerprint = recorded.Fingerprint,
                PublicKey = File.ReadAllText(
                    Path.Combine(_paths.InstallationContentDirectory, IntegrityFolder, recorded.Key)),
            };

            reason = string.Empty;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            reason = $"The key '{recorded.Key}' could not be read: {ex.Message}";
            return false;
        }
    }

    /// <summary>Reports an entry that exists but cannot be used.</summary>
    private OperationResult<ArtifactIntegrity> Invalid(string reference, string detail)
    {
        _log.LogError("Integrity entry {Reference} is unusable: {Detail}", reference, detail);

        return OperationResult<ArtifactIntegrity>.Failure(Problem.Error(
            ProblemCodes.RepositoryIntegrityEntryInvalid,
            component: reference,
            detail: detail));
    }

    /// <summary>Reads and parses the shipped index, keeping it after the first success.</summary>
    private async Task<OperationResult<IReadOnlyDictionary<string, IndexEntry>>> LoadAsync(
        CancellationToken cancellationToken)
    {
        var cached = _entries;
        if (cached is not null)
        {
            return OperationResult<IReadOnlyDictionary<string, IndexEntry>>.Success(cached);
        }

        var path = IndexPath;

        if (!File.Exists(path))
        {
            _log.LogError("The shipped integrity index is missing at {Path}", path);

            return OperationResult<IReadOnlyDictionary<string, IndexEntry>>.Failure(Problem.Error(
                ProblemCodes.RepositoryIntegrityIndexMissing,
                component: path,
                detail: "No integrity index was found in the installation content directory."));
        }

        string text;

        try
        {
            text = await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return OperationResult<IReadOnlyDictionary<string, IndexEntry>>.Cancelled();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.LogError(ex, "The shipped integrity index could not be read");

            return OperationResult<IReadOnlyDictionary<string, IndexEntry>>.Failure(Problem.Error(
                ProblemCodes.RepositoryIntegrityIndexUnreadable,
                component: path,
                detail: ex.Message));
        }

        IndexDocument? document;

        try
        {
            document = JsonSerializer.Deserialize<IndexDocument>(text, Options);
        }
        catch (JsonException ex)
        {
            _log.LogError(ex, "The shipped integrity index is not valid JSON");
            return Corrupt(path, ex.Message);
        }

        if (document is null)
        {
            return Corrupt(path, "The index deserialized to nothing.");
        }

        if (!string.Equals(document.Schema, SupportedSchema, StringComparison.Ordinal))
        {
            return Corrupt(path, $"Schema is '{document.Schema ?? "(none)"}'; this build reads '{SupportedSchema}'.");
        }

        var declared = document.Entries;

        if (declared is null || declared.Count == 0)
        {
            return Corrupt(path, "The index holds no entries.");
        }

        var entries = new Dictionary<string, IndexEntry>(StringComparer.Ordinal);

        foreach (var entry in declared)
        {
            var reference = entry.Reference;

            if (string.IsNullOrWhiteSpace(reference))
            {
                return Corrupt(path, "An entry names no reference.");
            }

            // A duplicate reference gives "what must this hash to" two answers, and which
            // one wins would depend on the order the file happens to be written in. The
            // whole index is refused, because there is no safe way to pick.
            if (!entries.TryAdd(reference, entry))
            {
                return Corrupt(path, $"Reference '{reference}' appears more than once.");
            }
        }

        _log.LogInformation("Integrity index loaded with {Count} entries", entries.Count);

        _entries = entries;

        return OperationResult<IReadOnlyDictionary<string, IndexEntry>>.Success(entries);
    }

    /// <summary>Reports an index that cannot be trusted as a whole.</summary>
    private OperationResult<IReadOnlyDictionary<string, IndexEntry>> Corrupt(string path, string detail)
    {
        _log.LogError("The shipped integrity index at {Path} is unusable: {Detail}", path, detail);

        return OperationResult<IReadOnlyDictionary<string, IndexEntry>>.Failure(Problem.Error(
            ProblemCodes.RepositoryIntegrityIndexCorrupt,
            component: path,
            detail: detail));
    }

    /// <summary>Whether every character is a hexadecimal digit.</summary>
    private static bool IsHexadecimal(string candidate)
    {
        foreach (var character in candidate)
        {
            if (!Uri.IsHexDigit(character))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>The shipped index file as it is written.</summary>
    /// <remarks>
    /// Nested but not private: the serializer constructs it by reflection, and a shape only
    /// this file can name keeps the parse where the validation is.
    /// </remarks>
    internal sealed record IndexDocument
    {
        /// <summary>The format the file claims to be in.</summary>
        public string? Schema { get; init; }

        /// <summary>What the file records about the state of its own entries.</summary>
        /// <remarks>
        /// Read for the log only. Nothing is decided from it: a document-level marker
        /// saying "these are real now" must never be able to promote an entry that is
        /// still a placeholder.
        /// </remarks>
        public string? Status { get; init; }

        /// <summary>The recorded entries.</summary>
        public IReadOnlyList<IndexEntry>? Entries { get; init; }
    }

    /// <summary>One recorded entry, exactly as written.</summary>
    /// <remarks>
    /// Deliberately all-nullable. This is the parse of an external file; validation is a
    /// separate step in <see cref="Interpret"/>, so a missing field is a reportable
    /// condition rather than a deserialization exception nobody can act on.
    /// </remarks>
    internal sealed record IndexEntry
    {
        /// <summary>The reference a declaration addresses this entry by.</summary>
        public string? Reference { get; init; }

        /// <summary>The digest algorithm the hash was produced with.</summary>
        public string? Algorithm { get; init; }

        /// <summary>Whether this entry carries a published vendor hash or a placeholder.</summary>
        public string? Status { get; init; }

        /// <summary>The expected digest, hexadecimal.</summary>
        public string? Hash { get; init; }

        /// <summary>The expected size in bytes, when it is recorded.</summary>
        public long? SizeInBytes { get; init; }

        /// <summary>The vendor's signature, when the vendor signs instead of publishing a digest.</summary>
        public IndexSignature? Signature { get; init; }
    }

    /// <summary>A recorded signature. The key is a file beside the index.</summary>
    internal sealed record IndexSignature
    {
        public string? Key { get; init; }

        public string? Fingerprint { get; init; }

        public string? Value { get; init; }
    }
}
