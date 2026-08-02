using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using DevServer.Core.Abstractions;
using DevServer.Core.Results;
using Microsoft.Extensions.Logging;

namespace DevServer.Infrastructure.Repository;

// The conditions this store reports live in DevServer.Core.Results.ProblemCodes, under the
// `repository_definitions.*` group — a separate area from `repository.*`, which is about
// retrieving and verifying an artifact: a user reading "repository.file_corrupt" would look
// for a damaged download, not for the configuration file they edited. They are not declared
// here, because codes that stay beside their raise site are exactly how
// `installed_packages.*` once became unnameable from the layer that had to branch on it.

/// <summary>
/// Reads and writes the Repository Definitions as human-editable JSON.
/// </summary>
/// <remarks>
/// <para>
/// JSON and not the operational store, because `10` names Repository Definitions in its
/// JSON list: this is configuration a user opens and edits, not data the application
/// accumulates.
/// </para>
/// <para>
/// It does not go through <c>IJsonFileStore</c>, and the reason is the one behaviour that
/// store has which is wrong here. <c>JsonFileStore</c> answers an unparseable file by
/// moving it aside to a <c>.bak</c> and reporting; the caller then continues from
/// defaults. For Application Configuration that is right — a language and a theme are
/// re-chosen in seconds. Here the file holds whether the Official Repository is consulted
/// at all, and moving it aside means the <em>next</em> start finds no file, silently
/// returns the shipped defaults, and reports nothing. A developer who switched the
/// official repository off would find it back on with no trace of either event. The file
/// is therefore left exactly where the user wrote it, and the condition is reported on
/// every read until it is fixed.
/// </para>
/// <para>
/// A missing file is a first run and not a damaged installation, so it is answered with
/// the shipped defaults in the order Section 12.6 requires — the Local Cache Repository
/// before the Official Repository, so a previously retrieved artifact is reused instead of
/// fetched again.
/// </para>
/// <para>
/// Nothing is cached between calls. A store constructed over a directory another instance
/// has written to must read what is on disk; a cached list would let the running
/// application and the file disagree about which repositories are consulted.
/// </para>
/// </remarks>
internal sealed class JsonRepositoryDefinitionStore : IRepositoryDefinitionStore
{
    /// <summary>The file name inside <see cref="IAppPaths.ConfigurationDirectory"/>.</summary>
    /// <remarks>
    /// Only the leaf is named here. The directory comes from <c>IAppPaths</c> so that no
    /// machine-specific path is ever compiled in and nothing is written beside the
    /// executable, which is not writable for a standard user.
    /// </remarks>
    internal const string FileName = "repositories.json";

    /// <summary>The identifier of the shipped Official Repository definition.</summary>
    internal const string OfficialRepositoryId = "official";

    /// <summary>The identifier of the shipped Local Cache Repository definition.</summary>
    internal const string LocalCacheRepositoryId = "local-cache";

    /// <summary>The document revision this build writes and understands.</summary>
    /// <remarks>
    /// Written on every save so that a later build meeting this file can tell what it is
    /// reading. A versionless configuration file is one a future format change can only
    /// misread, because there is nothing in it to disagree with.
    /// </remarks>
    internal const int CurrentFileVersion = 1;

    /// <summary>How the document is read and written.</summary>
    /// <remarks>
    /// One options object for both directions. Two would be free to drift apart, and the
    /// first symptom of that is a file this store writes and then refuses to read.
    /// Comments and trailing commas are tolerated because `10` puts this file in JSON
    /// precisely so a human can edit it, and an editor that rejects a trailing comma
    /// punishes them for the format's own awkwardness.
    /// </remarks>
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,

        // Absent rather than null. Written out, the official repository would carry a
        // "directory": null line that reads as an invitation to fill it in — and the value
        // a user then wrote there is the one CR-6 makes this store refuse.
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly IAppPaths _paths;
    private readonly ILogger<JsonRepositoryDefinitionStore> _log;

    /// <summary>
    /// Serializes writes so two callers never share the temporary file.
    /// </summary>
    /// <remarks>
    /// The atomic write stages through one fixed temporary name. Two writes running at
    /// once would overwrite each other's staging file and the move would publish a
    /// document neither caller asked for.
    /// </remarks>
    private readonly SemaphoreSlim _writeLock = new(1, 1);

    /// <summary>Creates a store over the application's configuration directory.</summary>
    public JsonRepositoryDefinitionStore(IAppPaths paths, ILogger<JsonRepositoryDefinitionStore> log)
    {
        _paths = paths;
        _log = log;
    }

    /// <summary>The full path of the definitions file.</summary>
    private string FilePath => Path.Combine(_paths.ConfigurationDirectory, FileName);

    /// <inheritdoc />
    public async Task<OperationResult<IReadOnlyList<RepositoryDefinition>>> ReadAsync(
        CancellationToken cancellationToken = default)
    {
        var path = FilePath;

        if (!File.Exists(path))
        {
            // First run. Reported as a plain success: an installation that has never been
            // configured is the normal state of a new one, and a problem attached here
            // would tell every new user that something was wrong on their first launch.
            _log.LogInformation("No repository definitions file found; shipped defaults apply");
            return OperationResult<IReadOnlyList<RepositoryDefinition>>.Success(CreateDefaults());
        }

        RepositoryDefinitionsDocument? document;

        try
        {
            await using var stream = new FileStream(
                path, FileMode.Open, FileAccess.Read, FileShare.Read,
                bufferSize: 4096, useAsync: true);

            document = await JsonSerializer
                .DeserializeAsync<RepositoryDefinitionsDocument>(stream, Options, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return OperationResult<IReadOnlyList<RepositoryDefinition>>.Cancelled();
        }
        catch (JsonException ex)
        {
            // Left on disk. It is the only record of what the user meant, and the next
            // read has to reach this same branch rather than find an empty directory and
            // conclude the application had never been configured.
            _log.LogWarning(ex, "Repository definitions file is not valid JSON; left in place for correction");

            return Corrupt(path, ex.Message);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.LogWarning(ex, "Repository definitions file could not be read");

            return OperationResult<IReadOnlyList<RepositoryDefinition>>.Failure(Problem.Error(
                ProblemCodes.RepositoryDefinitionsFileUnreadable,
                component: FileName,
                detail: $"{path}: {ex.Message}"));
        }

        // A file holding literal "null" parses and yields nothing. It is corrupt rather
        // than absent, because the file does exist and something wrote it.
        if (document is null)
        {
            return Corrupt(path, "The document deserialized to null.");
        }

        // A document with no list at all says nothing about which repositories are
        // consulted. Answering it with defaults would silently discard whatever the user
        // was in the middle of writing.
        if (document.Repositories is null)
        {
            return Corrupt(path, "The document declares no 'repositories' list.");
        }

        var problems = new List<Problem>();

        if (document.Version < 1 || document.Version > CurrentFileVersion)
        {
            problems.Add(Problem.Warning(
                ProblemCodes.RepositoryDefinitionsUnsupportedVersion,
                component: FileName,
                detail: $"version={document.Version}, supported=1..{CurrentFileVersion}"));
        }

        var definitions = new List<RepositoryDefinition>(document.Repositories.Length);

        foreach (var entry in document.Repositories)
        {
            if (entry is null)
            {
                problems.Add(Problem.Error(
                    ProblemCodes.RepositoryDefinitionsUnknownKind,
                    component: FileName,
                    detail: "A null entry appears in the 'repositories' list."));

                continue;
            }

            if (!TryParseKind(entry.Kind, out var kind))
            {
                problems.Add(Problem.Error(
                    ProblemCodes.RepositoryDefinitionsUnknownKind,
                    component: Describe(entry.Id),
                    detail: $"kind={entry.Kind ?? "(absent)"}"));

                continue;
            }

            definitions.Add(new RepositoryDefinition
            {
                Id = entry.Id ?? string.Empty,
                Kind = kind,
                // Absent means consulted. The file is edited by hand, and a user who
                // deletes a line they consider noise must not thereby switch a repository
                // off — least of all the cache, whose absence turns every install into a
                // fresh download.
                Enabled = entry.Enabled ?? true,
                Directory = entry.Directory,
            });
        }

        problems.AddRange(Validate(definitions));

        if (problems.Exists(problem => problem.Severity >= ProblemSeverity.Error))
        {
            // Not applied, and not replaced with defaults either. `05` requires invalid
            // configuration to be reported and withheld; substituting defaults would meet
            // neither half, because the caller could not tell a rejected file from a
            // machine that has never had one.
            _log.LogWarning(
                "Repository definitions are invalid and were not applied; {ProblemCount} problem(s) found",
                problems.Count);

            return OperationResult<IReadOnlyList<RepositoryDefinition>>.Failure([.. problems]);
        }

        _log.LogInformation("Loaded {Count} repository definition(s)", definitions.Count);

        return problems.Count > 0
            ? OperationResult<IReadOnlyList<RepositoryDefinition>>.SuccessWithProblems(definitions, [.. problems])
            : OperationResult<IReadOnlyList<RepositoryDefinition>>.Success(definitions);
    }

    /// <inheritdoc />
    public async Task<OperationResult> WriteAsync(
        IReadOnlyList<RepositoryDefinition> definitions,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(definitions);

        // Checked before the file is touched, and by the same rules the read applies. A
        // store that accepted what it would later refuse to read would produce an
        // installation whose repositories stop resolving at the next start, with the
        // failure appearing nowhere near the change that caused it.
        var problems = Validate(definitions);
        var blocking = problems.Where(problem => problem.Severity >= ProblemSeverity.Error).ToArray();

        if (blocking.Length > 0)
        {
            _log.LogWarning("Rejected an invalid set of repository definitions; the stored file is unchanged");
            return OperationResult.Failure(blocking);
        }

        var path = FilePath;
        var temporaryPath = path + ".tmp";

        await _writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            Directory.CreateDirectory(_paths.ConfigurationDirectory);

            await using (var stream = new FileStream(
                             temporaryPath, FileMode.Create, FileAccess.Write, FileShare.None,
                             bufferSize: 4096, useAsync: true))
            {
                await JsonSerializer
                    .SerializeAsync(stream, ToDocument(definitions), Options, cancellationToken)
                    .ConfigureAwait(false);

                // Flushed before the move so a process that dies immediately after cannot
                // leave a truncated file where a complete one used to be.
                await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
            }

            // The move is the only step a reader can observe, which is what makes a crash
            // part-way through a write leave the previous definitions intact (§10.6).
            File.Move(temporaryPath, path, overwrite: true);

            _log.LogInformation("Stored {Count} repository definition(s)", definitions.Count);
            return OperationResult.Success();
        }
        catch (OperationCanceledException)
        {
            TryDeleteTemporary(temporaryPath);
            return OperationResult.Cancelled();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            TryDeleteTemporary(temporaryPath);
            _log.LogError(ex, "Repository definitions could not be written");

            return OperationResult.Failure(Problem.Error(
                ProblemCodes.RepositoryDefinitionsWriteFailed,
                component: FileName,
                detail: $"{path}: {ex.Message}"));
        }
        finally
        {
            _writeLock.Release();
        }
    }

    /// <summary>
    /// The definitions a machine with no file has.
    /// </summary>
    /// <remarks>
    /// Cache before official, because Section 12.6 makes that the resolution order and
    /// this list <em>is</em> the order. Expressed as data rather than as a comparison in
    /// the resolver so that the default is visible in the file a user opens; a rule buried
    /// in a sort could not be read, and could not be changed.
    /// </remarks>
    private IReadOnlyList<RepositoryDefinition> CreateDefaults() =>
    [
        new RepositoryDefinition
        {
            Id = LocalCacheRepositoryId,
            Kind = RepositoryKind.LocalCache,
            Enabled = true,
            Directory = _paths.DefaultDownloadDirectory,
        },
        new RepositoryDefinition
        {
            Id = OfficialRepositoryId,
            Kind = RepositoryKind.Official,
            Enabled = true,

            // No location, by construction rather than by omission. The Official
            // Repository is the shipped catalog and each version names its own vendor
            // address inside its declaration (CR-6).
            Directory = null,
        },
    ];

    /// <summary>
    /// Every problem in a set of definitions. An empty list means they may be used.
    /// </summary>
    /// <remarks>
    /// An instance method, and only because of the cache directory: the one rule that
    /// cannot be checked from the definitions alone is whether a Local Cache Repository
    /// names the directory this application actually caches into, and that directory comes
    /// from <see cref="IAppPaths"/>. Read from the paths at validation time rather than
    /// copied into a field, so a build whose download directory moves does not go on
    /// judging definitions against the one it started with.
    /// </remarks>
    private IReadOnlyList<Problem> Validate(IReadOnlyList<RepositoryDefinition> definitions)
    {
        var problems = new List<Problem>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var definition in definitions)
        {
            if (string.IsNullOrWhiteSpace(definition.Id))
            {
                problems.Add(Problem.Error(
                    ProblemCodes.RepositoryDefinitionsIdMissing,
                    component: FileName,
                    detail: $"kind={definition.Kind}"));
            }
            else if (!seen.Add(definition.Id))
            {
                // Compared without regard to case: "Official" and "official" are one
                // repository to every human who reads the file, and treating them as two
                // would let a stray capital create a second definition that quietly
                // shadowed the first.
                problems.Add(Problem.Error(
                    ProblemCodes.RepositoryDefinitionsDuplicateId,
                    component: definition.Id,
                    detail: $"id={definition.Id}"));
            }

            if (!Enum.IsDefined(definition.Kind))
            {
                // Reachable only from a caller, never from the file: the reader refuses an
                // unrecognized name before a definition exists to hold it.
                problems.Add(Problem.Error(
                    ProblemCodes.RepositoryDefinitionsUnknownKind,
                    component: Describe(definition.Id),
                    detail: $"kind={(int)definition.Kind}"));

                continue;
            }

            switch (definition.Kind)
            {
                case RepositoryKind.Official when definition.Directory is not null:
                    problems.Add(Problem.Error(
                        ProblemCodes.RepositoryDefinitionsOfficialHasDirectory,
                        component: Describe(definition.Id),
                        detail: "The official repository has no configurable location (CR-6)."));
                    break;

                case RepositoryKind.LocalCache when string.IsNullOrWhiteSpace(definition.Directory):
                    problems.Add(Problem.Error(
                        ProblemCodes.RepositoryDefinitionsCacheDirectoryMissing,
                        component: Describe(definition.Id),
                        detail: "A local cache repository must name the directory it keeps artifacts in."));
                    break;

                // The directory is checked against the one the application actually caches
                // into, and refused when it is a different place. Accepting it was the
                // defect: the value was stored, read back, and never reached the cache —
                // so a user who moved the cache kept downloading into the old directory
                // with nothing said (§17.4 rule 1, Rule 12). CR-6 gives this build one
                // cache, the application's own download directory, which is also why one
                // IArtifactCache is registered; a second directory has no code that could
                // read it. Whether relocation should be possible at all is CR-27.
                case RepositoryKind.LocalCache when !IsTheDownloadDirectory(definition.Directory):
                    problems.Add(Problem.Error(
                        ProblemCodes.RepositoryDefinitionsCacheDirectoryUnsupported,
                        component: Describe(definition.Id),

                        // The configured value and the only accepted one, both named. A
                        // report that said only "unsupported" would leave the user editing
                        // the file by guesswork. Detail reaches the log, never the screen
                        // (`11`, §17.3 rule 5).
                        detail: $"directory='{definition.Directory}', "
                              + $"the only cache this build has is '{_paths.DefaultDownloadDirectory}' (CR-6)."));
                    break;

                default:
                    break;
            }
        }

        return problems;
    }

    /// <summary>
    /// Whether a configured directory names the application's own download directory —
    /// the one and only Local Cache Repository CR-6 defines.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Compared as paths and not as text. A user editing JSON by hand writes a trailing
    /// backslash, a forward slash, a different capital or a relative segment, and every
    /// one of those names the same folder to Windows and to them. A string comparison
    /// would report their correct answer as wrong, which is a worse failure than the
    /// silence being fixed: it is a rejection they cannot act on.
    /// </para>
    /// <para>
    /// A value the file system cannot even parse into a path is not the download
    /// directory, so it is refused rather than thrown from. Validation runs on the path
    /// that reads and the path that writes; letting it throw would turn a mistyped
    /// directory into an unhandled defect (§17.2 class 1, not class 3).
    /// </para>
    /// </remarks>
    /// <param name="directory">The directory the definition names. Never null or blank here.</param>
    /// <returns>True when it resolves to the application's download directory.</returns>
    private bool IsTheDownloadDirectory(string? directory)
    {
        try
        {
            return string.Equals(
                Normalize(directory!),
                Normalize(_paths.DefaultDownloadDirectory),
                StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }

        // Trailing separators are removed after the path is made absolute, because
        // "…\cache" and "…\cache\" are one directory and only one of them is what
        // IAppPaths happens to hold.
        static string Normalize(string path) =>
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
    }

    /// <summary>
    /// Reads a repository kind written by name.
    /// </summary>
    /// <remarks>
    /// Names only: a numeric value is refused even though the runtime would accept it,
    /// because a file holding <c>"kind": "1"</c> changes meaning the day the enum is
    /// reordered, and it changes it without anyone touching the file.
    /// </remarks>
    private static bool TryParseKind(string? text, out RepositoryKind kind)
    {
        kind = default;

        var name = text?.Trim();

        if (string.IsNullOrEmpty(name) || !char.IsLetter(name[0]))
        {
            return false;
        }

        // Case-insensitive, because this file is edited by hand and "localcache" is a
        // spelling, not a different repository. It is not a near-miss match: the name
        // still has to be one this build defines.
        return Enum.TryParse(name, ignoreCase: true, out kind) && Enum.IsDefined(kind);
    }

    /// <summary>The document form of a set of definitions.</summary>
    private static RepositoryDefinitionsDocument ToDocument(IReadOnlyList<RepositoryDefinition> definitions) =>
        new()
        {
            Version = CurrentFileVersion,

            // Order is preserved exactly as given. It is the consultation order, so a
            // write that sorted or de-duplicated would change which repository answers
            // first while appearing to have stored what it was handed.
            Repositories = [.. definitions.Select(definition => new RepositoryDefinitionEntry
            {
                Id = definition.Id,
                Kind = definition.Kind.ToString(),
                Enabled = definition.Enabled,
                Directory = definition.Directory,
            })],
        };

    /// <summary>Reports an unparseable file, which is left exactly where it is.</summary>
    private static OperationResult<IReadOnlyList<RepositoryDefinition>> Corrupt(string path, string detail) =>
        OperationResult<IReadOnlyList<RepositoryDefinition>>.Failure(Problem.Error(
            ProblemCodes.RepositoryDefinitionsFileCorrupt,
            component: FileName,
            detail: $"{path}: {detail}"));

    /// <summary>Names a definition for a report, without inventing one it does not have.</summary>
    private static string Describe(string? id) =>
        string.IsNullOrWhiteSpace(id) ? FileName : id;

    /// <summary>Removes the staging file after a failed write.</summary>
    /// <remarks>
    /// Best effort. A leftover temporary is untidy; failing here would replace the real
    /// reason the write failed with a second, less useful one.
    /// </remarks>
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
            _log.LogWarning(ex, "Temporary repository definitions file could not be removed");
        }
    }
}

/// <summary>
/// The on-disk shape of the definitions file.
/// </summary>
/// <remarks>
/// An object with a list inside rather than a bare array, so a later build can add a field
/// beside the list. A file whose root is an array has nowhere to put one, and the only way
/// to add it is a format change that every existing file fails.
/// </remarks>
internal sealed record RepositoryDefinitionsDocument
{
    /// <summary>The document revision.</summary>
    public int Version { get; init; } = JsonRepositoryDefinitionStore.CurrentFileVersion;

    /// <summary>The repositories, in the order they are consulted.</summary>
    /// <remarks>
    /// Nullable so that "the list is absent" and "the list is empty" stay distinguishable.
    /// Merged, a truncated file would be indistinguishable from a user who deliberately
    /// defined nothing.
    /// </remarks>
    public RepositoryDefinitionEntry?[]? Repositories { get; init; }
}

/// <summary>
/// One repository as the file holds it.
/// </summary>
/// <remarks>
/// Every field is optional and <see cref="Kind"/> is text rather than the enum, because
/// this document is whatever a user typed. Bound straight onto
/// <see cref="RepositoryDefinition"/> instead, a misspelled kind would surface as a parse
/// failure covering the whole file, and the report would say the file was corrupt when one
/// word in it was wrong.
/// </remarks>
internal sealed record RepositoryDefinitionEntry
{
    /// <summary>The stable identifier.</summary>
    public string? Id { get; init; }

    /// <summary>The repository type, written by name.</summary>
    public string? Kind { get; init; }

    /// <summary>Whether the repository is consulted. Absent means it is.</summary>
    public bool? Enabled { get; init; }

    /// <summary>Where a local cache keeps its artifacts. Absent for the official repository.</summary>
    public string? Directory { get; init; }
}
