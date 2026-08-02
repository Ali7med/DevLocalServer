using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Results;
using Microsoft.Extensions.Logging;

namespace DevServer.Infrastructure.Packages;

/// <summary>
/// Keeps one installed version's configuration values as a single JSON file inside that
/// version's own root.
/// </summary>
/// <remarks>
/// <para>
/// <b>JSON, and inside the root (CR-5).</b> `10` allows exactly one authoritative location
/// per datum and forbids human-editable configuration in SQLite, so the values cannot live
/// beside the installation record. Putting the file <em>inside</em> the versioned root
/// rather than beside it is what makes three properties hold without anyone arranging
/// them: two installed versions carry different ports without interfering (`03`); a failed
/// repair or removal restores the file, because the restore-point realization captures it
/// under that root (see <see cref="FileName"/> and `14` CR-5 corrected, 2026-08-02 — its
/// name is stated by no declaration, so the realization, not a plan, is what names it); and
/// removing the version removes its settings, which is what CR-14 rule 1 says happens to
/// everything inside the root. Beside the root, each of those has to be arranged by hand,
/// correctly, every time — and the day one of them is forgotten, a removed version leaves
/// settings that the next install of the same version silently inherits.
/// </para>
/// <para>
/// <b>The values only.</b> The rendered technology file is produced from these by
/// <c>renderTemplate</c> and is authoritative nowhere. Reading it back as the authority
/// would require this application to parse a format Rule 3 forbids it to know, and would
/// leave repair unable to repair the file most likely to be broken.
/// </para>
/// <para>
/// <b>Every write is atomic.</b> Content goes to a temporary file next to the target and
/// the move is the only step a reader can observe (§10.6). Without that, a crash part-way
/// through a write leaves an installation that no longer starts and cannot say why — and
/// unlike a failed download there is nothing to retry against, because the previous values
/// were the only copy.
/// </para>
/// </remarks>
internal sealed class JsonPackageConfigurationStore : IPackageConfigurationStore
{
    /// <summary>The file's name inside the versioned root.</summary>
    /// <remarks>
    /// A constant, never anything derived from a declaration. The one way a store that
    /// writes inside a user's install root can be turned into a write-anywhere primitive is
    /// a caller-supplied file name, so there is no parameter to supply one.
    /// <para>
    /// Internal rather than private because the restore-point realization must capture this
    /// file beside the rendered ones (CR-5, CR-23 rule 2): its name is stated by no
    /// declaration, so no layer permitted to plan may read it (Rule 3), and a removal that
    /// deleted it restored nothing. Both types are L1 Infrastructure, so one may know the
    /// other's file without crossing a layer (§6.13); it stays a constant, so nothing above
    /// this assembly can supply one.
    /// </para>
    /// </remarks>
    internal const string FileName = "devserver.config.json";

    /// <summary>
    /// The schema version of the file this build writes and is willing to read.
    /// </summary>
    /// <remarks>
    /// A file written by a later build is refused rather than guessed at. Guessing would
    /// mean starting a version with values this build misread — which surfaces as a Package
    /// that runs on the wrong port, not as an error anyone can trace back to here.
    /// </remarks>
    private const int SchemaVersion = 1;

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,

        // DictionaryKeyPolicy is deliberately left unset. The dictionary keys are the
        // declaration's placeholder names and they are looked up by exact spelling when
        // renderTemplate runs; a naming policy applied to them would rewrite a placeholder
        // called "DataDir" as "dataDir" on the way to disk, and the lookup would then miss
        // and render an empty value into a file the Package is started from.
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.All),

        // The file is one a developer opens and edits (CR-5). A comment or a trailing comma
        // left behind by a person is not a reason to declare their installation damaged.
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private readonly ILogger<JsonPackageConfigurationStore> _log;

    public JsonPackageConfigurationStore(ILogger<JsonPackageConfigurationStore> log)
    {
        _log = log;
    }

    /// <inheritdoc />
    public async Task<OperationResult<PackageConfiguration>> ReadAsync(
        PackageId packageId,
        string version,
        string versionedRoot,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(version);

        if (!TryResolveFilePath(versionedRoot, out var path))
        {
            return OperationResult<PackageConfiguration>.Failure(Problem.Error(
                ProblemCodes.PackageConfigurationPathOutsideRoot,
                component: packageId.Value,
                detail: "The versioned root given does not resolve to a location this store may read."));
        }

        if (!File.Exists(path))
        {
            // Reported, never answered with an empty configuration. An installation whose
            // configuration file has gone is damaged and belongs to `07`; handing back
            // defaults would repair it silently, discard whatever the user had set, and
            // leave no trace that anything had been wrong.
            _log.LogWarning(
                "Configuration for {Package} {Version} is absent from its versioned root",
                packageId.Value,
                version);

            return OperationResult<PackageConfiguration>.Failure(Problem.Error(
                ProblemCodes.PackageConfigurationMissing,
                component: packageId.Value,
                detail: $"{version}: no configuration file in the versioned root."));
        }

        PackageConfigurationDocument? document;

        try
        {
            await using var stream = new FileStream(
                path, FileMode.Open, FileAccess.Read, FileShare.Read,
                bufferSize: 4096, useAsync: true);

            document = await JsonSerializer
                .DeserializeAsync<PackageConfigurationDocument>(stream, Options, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return OperationResult<PackageConfiguration>.Cancelled();
        }
        catch (JsonException ex)
        {
            // Left exactly where it is. Unlike the application's own settings there is no
            // defaults path to continue from, so the only thing this store can offer repair
            // is the distinction between "corrupt" and "absent" — and moving the file aside
            // would collapse the two, turning a diagnosable file into a missing one.
            _log.LogError(
                ex,
                "Configuration for {Package} {Version} is not valid JSON",
                packageId.Value,
                version);

            return OperationResult<PackageConfiguration>.Failure(Problem.Error(
                ProblemCodes.PackageConfigurationCorrupt,
                component: packageId.Value,
                detail: $"{version}: {ex.Message}"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Distinct from corrupt because the answer differs: a locked or unreadable file
            // is retried, an unparseable one is repaired. Reported as one code, the user
            // would be told to repair an installation that is intact.
            _log.LogWarning(
                ex,
                "Configuration for {Package} {Version} could not be read",
                packageId.Value,
                version);

            return OperationResult<PackageConfiguration>.Failure(Problem.Error(
                ProblemCodes.PackageConfigurationUnreadable,
                component: packageId.Value,
                detail: $"{version}: {ex.Message}"));
        }

        if (document is null || document.SchemaVersion != SchemaVersion)
        {
            // A file containing literal "null" parses successfully and yields nothing; a
            // file from a later build parses and means something else. Both exist, so
            // neither may be read as values.
            return OperationResult<PackageConfiguration>.Failure(Problem.Error(
                document is null
                    ? ProblemCodes.PackageConfigurationCorrupt
                    : ProblemCodes.PackageConfigurationUnsupportedVersion,
                component: packageId.Value,
                detail: $"{version}: schema version {document?.SchemaVersion.ToString() ?? "(none)"}."));
        }

        if (!TryInterpret(document, out var storedId, out var values))
        {
            return OperationResult<PackageConfiguration>.Failure(Problem.Error(
                ProblemCodes.PackageConfigurationCorrupt,
                component: packageId.Value,
                detail: $"{version}: the file does not describe a configuration this build can read."));
        }

        if (storedId != packageId ||
            !string.Equals(document.Version, version, StringComparison.Ordinal))
        {
            // The file names a different installation than the root it was found in. That
            // happens when a root is copied rather than installed, and using it would apply
            // one version's port to another — the exact interference `03`'s isolation
            // exists to prevent, arriving as a working application on the wrong port rather
            // than as a failure.
            return OperationResult<PackageConfiguration>.Failure(Problem.Error(
                ProblemCodes.PackageConfigurationIdentityMismatch,
                component: packageId.Value,
                detail: $"The file in this root describes {document.PackageId} {document.Version}."));
        }

        return OperationResult<PackageConfiguration>.Success(new PackageConfiguration
        {
            PackageId = storedId,
            Version = document.Version,
            Values = values,

            // Carried back verbatim rather than compared here. The contract takes no
            // expected revision, and the caller is the only party that knows which
            // declaration it is about to render from — see the type's own remarks.
            DeclarationRevision = document.DeclarationRevision,
        });
    }

    /// <inheritdoc />
    public async Task<OperationResult> WriteAsync(
        PackageConfiguration configuration,
        string versionedRoot,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        if (!TryResolveFilePath(versionedRoot, out var path))
        {
            // Refused, not resolved to something plausible. This method creates a file
            // under a directory the caller names, so a root it cannot prove is a root is
            // the one input that turns it into a write-anywhere primitive.
            return OperationResult.Failure(Problem.Error(
                ProblemCodes.PackageConfigurationPathOutsideRoot,
                component: configuration.PackageId.Value,
                detail: "The versioned root given does not resolve to a location this store may write."));
        }

        var document = PackageConfigurationDocument.From(configuration, SchemaVersion);
        var temporaryPath = path + ".tmp";

        try
        {
            // Created rather than required to exist, so writing the initial configuration
            // is not ordered after some other step that happens to make the directory. The
            // caller already proved the root is one it owns by naming it.
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);

            await using (var stream = new FileStream(
                             temporaryPath, FileMode.Create, FileAccess.Write, FileShare.None,
                             bufferSize: 4096, useAsync: true))
            {
                await JsonSerializer
                    .SerializeAsync(stream, document, Options, cancellationToken)
                    .ConfigureAwait(false);

                // Flushed before the move so the replacement cannot expose a file whose
                // bytes are still in a buffer if the process dies immediately afterwards.
                await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
            }

            // The only step a reader can observe. Serializing straight onto the target
            // would leave a truncated file behind on any failure past the first byte, and a
            // truncated configuration is an installation that will not start.
            File.Move(temporaryPath, path, overwrite: true);

            _log.LogDebug(
                "Configuration for {Package} {Version} written",
                configuration.PackageId.Value,
                configuration.Version);

            return OperationResult.Success();
        }
        catch (OperationCanceledException)
        {
            TryDeleteTemporary(temporaryPath);
            return OperationResult.Cancelled();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            // The half-written temporary goes with the failure. Left behind it would sit
            // inside the versioned root, be captured by the next restore point, and be
            // restored later as a file nothing accounts for.
            TryDeleteTemporary(temporaryPath);

            _log.LogError(
                ex,
                "Configuration for {Package} {Version} could not be written",
                configuration.PackageId.Value,
                configuration.Version);

            return OperationResult.Failure(Problem.Error(
                ProblemCodes.PackageConfigurationWriteFailed,
                component: configuration.PackageId.Value,
                detail: $"{configuration.Version}: {ex.Message}"));
        }
    }

    /// <summary>
    /// Turns a document read from disk into the values it claims to describe, or rejects it.
    /// </summary>
    /// <remarks>
    /// <see cref="PackageId"/> is re-validated through its own type rather than trusted
    /// because this build wrote it. The file lives inside the user's install root and is
    /// meant to be edited by hand, so "we wrote it" is not a property that survives a text
    /// editor — and the identifier becomes part of a directory name everywhere else.
    /// </remarks>
    private static bool TryInterpret(
        PackageConfigurationDocument document,
        out PackageId packageId,
        out IReadOnlyDictionary<string, string> values)
    {
        packageId = default;
        values = new Dictionary<string, string>(StringComparer.Ordinal);

        if (!PackageId.TryCreate(document.PackageId, out var parsed) ||
            string.IsNullOrWhiteSpace(document.Version) ||
            string.IsNullOrWhiteSpace(document.DeclarationRevision))
        {
            return false;
        }

        // A hand-edited file can carry null where this build never writes one, so the map
        // is treated as possibly absent rather than assumed. An absent map is not an empty
        // one: a Package with no configurable placeholders still writes "values": {}.
        if (document.Values is not { } declared)
        {
            return false;
        }

        var interpreted = new Dictionary<string, string>(declared.Count, StringComparer.Ordinal);

        foreach (var (key, value) in declared)
        {
            // A placeholder whose value is null renders as nothing, which reaches the
            // technology's own configuration file as a blank setting rather than as a
            // reported problem. Refused here, where it can still be named.
            if (string.IsNullOrWhiteSpace(key) || value is null)
            {
                return false;
            }

            interpreted[key] = value;
        }

        packageId = parsed.Value;
        values = interpreted;

        return true;
    }

    /// <summary>
    /// Resolves the configuration file's path from a versioned root, proving it lands
    /// inside it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A root that is not fully qualified is refused rather than resolved: a relative or
    /// drive-relative root is completed from the process's working directory, which is not
    /// a location this application owns, and the file would then be written and read in two
    /// different places depending on how the process was started.
    /// </para>
    /// <para>
    /// The prefix test runs on the <em>resolved</em> paths and on a root terminated with a
    /// separator. Unterminated, <c>…\8.3</c> is a text prefix of <c>…\8.3.14</c>, and the
    /// same mistake made in the remover would have deleted a neighbouring version.
    /// Case-insensitively, because the file system this runs on is.
    /// </para>
    /// </remarks>
    private static bool TryResolveFilePath(string versionedRoot, out string path)
    {
        path = string.Empty;

        if (string.IsNullOrWhiteSpace(versionedRoot) || !Path.IsPathFullyQualified(versionedRoot))
        {
            return false;
        }

        try
        {
            var root = Path.GetFullPath(versionedRoot);

            var prefix = root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                + Path.DirectorySeparatorChar;

            var candidate = Path.GetFullPath(Path.Combine(prefix, FileName));

            // Unreachable while the file name is a constant, and checked anyway: this is
            // the guarantee CR-5 rests on, and the check is what keeps it true if the name
            // ever stops being one.
            if (!candidate.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            path = candidate;
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    private void TryDeleteTemporary(string temporaryPath)
    {
        try
        {
            if (File.Exists(temporaryPath))
            {
                File.Delete(temporaryPath);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Recorded, not escalated. Failing the write a second time because the cleanup
            // failed would replace a clear report with a confusing one.
            _log.LogWarning(ex, "Temporary configuration file could not be removed");
        }
    }
}

/// <summary>The on-disk shape of one installed version's configuration.</summary>
/// <remarks>
/// <para>
/// A shape of its own rather than <see cref="PackageConfiguration"/> serialized directly.
/// Two concrete reasons: <see cref="PackageId"/> has no public constructor, so a serializer
/// would reconstruct it without ever running the validation that keeps an identifier safe
/// to use as a directory name — and a file that mirrored a domain record would change
/// format the day that record gained a property, making every already-installed version's
/// configuration unreadable.
/// </para>
/// <para>
/// The identity is written into the file even though the file's location already implies
/// it. That redundancy is the only way a root copied from elsewhere can be told from one
/// this application installed.
/// </para>
/// </remarks>
internal sealed record PackageConfigurationDocument
{
    public int SchemaVersion { get; init; }

    public string PackageId { get; init; } = string.Empty;

    public string Version { get; init; } = string.Empty;

    /// <summary>The revision of the declaration whose defaults seeded this file.</summary>
    public string DeclarationRevision { get; init; } = string.Empty;

    /// <summary>The values, keyed by the declaration's placeholder names.</summary>
    /// <remarks>
    /// Nullable so a hand-edited file that dropped the map is rejected rather than read as
    /// a Package that has no settings.
    /// </remarks>
    public Dictionary<string, string?>? Values { get; init; }

    /// <summary>Describes a configuration as this build writes it.</summary>
    public static PackageConfigurationDocument From(PackageConfiguration configuration, int schemaVersion) => new()
    {
        SchemaVersion = schemaVersion,
        PackageId = configuration.PackageId.Value,
        Version = configuration.Version,
        DeclarationRevision = configuration.DeclarationRevision,
        Values = configuration.Values.ToDictionary(
            pair => pair.Key,
            pair => (string?)pair.Value,
            StringComparer.Ordinal),
    };
}
