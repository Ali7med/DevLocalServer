using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Results;
using DevServer.Infrastructure.Packages;
using Microsoft.Extensions.Logging;

namespace DevServer.Infrastructure.Recovery;

/// <summary>
/// Keeps restore points as directories under the application's data root: one directory
/// per point, holding the captured configuration and a manifest describing it.
/// </summary>
/// <remarks>
/// <para>
/// <b>On disk, not in memory.</b> CR-23 requires a point to survive restart, and the
/// reason is the whole point of the mechanism: recovery that does not survive a crash is
/// absent exactly when it is needed. A process killed mid-update is the case this exists
/// for, so the point has to outlive the process.
/// </para>
/// <para>
/// <b>Files rather than the operational store.</b> What is captured is file content, and
/// a manifest kept in SQLite while the content sat in a directory would be two stores
/// that can disagree after a crash — a row promising a file that was never written. Here
/// the manifest is written <em>last</em>, so a directory without one is an incomplete
/// capture, is never listed, and is never restored from. That also keeps the JSON
/// configuration store out of it: <see cref="IJsonFileStore"/> is for human-editable
/// configuration and says so, and this is operational data.
/// </para>
/// <para>
/// <b>Every path is proven contained.</b> This type writes over files and deletes them,
/// which is a delete-anything primitive unless each path is shown to sit inside the root
/// it claims to belong to. Containment is decided by <see cref="Path.GetFullPath(string)"/>
/// plus a prefix test on the normalized root, on capture <em>and</em> again on restore —
/// again, because a manifest is a file on the user's disk and the second check is the one
/// that survives a manifest being edited.
/// </para>
/// </remarks>
internal sealed class FileRestorePointService : IRestorePointService
{
    private const string PointsFolderName = "restore-points";
    private const string ConfigurationFolderName = "configuration";
    private const string ManifestFileName = "manifest.json";

    /// <summary>
    /// The manifest schema version. A point written by an earlier build is refused rather
    /// than guessed at: restoring from a description this build does not understand is
    /// how a recovery mechanism becomes the thing that damages the installation.
    /// </summary>
    private const int ManifestSchemaVersion = 1;

    private static readonly JsonSerializerOptions ManifestOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        // By name, so a manifest can be read by a person diagnosing a failed restore and
        // so reordering the enumeration cannot silently change what a point says it is.
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly IAppPaths _paths;
    private readonly IClock _clock;
    private readonly IInstalledPackageStore _installedPackages;
    private readonly ILogger<FileRestorePointService> _log;

    public FileRestorePointService(
        IAppPaths paths,
        IClock clock,
        IInstalledPackageStore installedPackages,
        ILogger<FileRestorePointService> log)
    {
        _paths = paths;
        _clock = clock;
        _installedPackages = installedPackages;
        _log = log;
    }

    private string PointsRoot => Path.Combine(_paths.DataDirectory, PointsFolderName);

    public async Task<OperationResult<RestorePoint>> CaptureAsync(
        RestorePointRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var record = request.InstallationRecord;
        var packageId = record.PackageId;

        if (!TryResolveRoot(record.InstallRoot, out var root))
        {
            return OperationResult<RestorePoint>.Failure(Problem.Error(
                ProblemCodes.RestorePointCaptureFailed,
                component: packageId.Value,
                detail: "The installation record does not name a resolvable versioned root."));
        }

        var sources = new List<(string FullPath, ManifestFileEntry Entry)>(request.ConfigurationFiles.Count);

        foreach (var declared in request.ConfigurationFiles)
        {
            if (!TryContain(root, declared, out var fullPath, out var relativePath))
            {
                // Refused, not skipped. A capture that quietly dropped the one file it
                // could not prove it owned would report protection it does not provide.
                return OperationResult<RestorePoint>.Failure(Problem.Error(
                    ProblemCodes.RestorePointPathOutsideRoot,
                    component: packageId.Value,
                    detail: declared));
            }

            sources.Add((fullPath, new ManifestFileEntry
            {
                RelativePath = relativePath,

                // A file that is absent now is recorded as absent, because the absence is
                // part of the state being protected: if the operation creates it and then
                // fails, restoring means removing it again.
                Captured = File.Exists(fullPath),
            }));
        }

        // The authoritative package configuration (CR-5). It holds the user's chosen port
        // inside the versioned root, and CR-23 rule 2 counts it among "the rendered
        // configuration" a protected operation must be able to put back — but its name is
        // stated by no declaration, so no layer permitted to plan may name it (Rule 3), and
        // every request.ConfigurationFiles list reaches here without it. So a removal or
        // repair that failed after deleting it restored the rendered files and lost the
        // values they are rendered from. Captured here, beside the files the planner did
        // name, because the JSON configuration store and this realization are both L1
        // Infrastructure and one may know the other's file without crossing a layer (§6.13).
        // Contained through the same proof as every other entry, and added only when it is
        // present and the caller did not already name it. It is seeded at install and only
        // ever overwritten thereafter (§10.4), so a protected operation never creates it —
        // which makes recording its absence, the way a rendered file's is recorded, protect
        // nothing. When it is there, it is the only copy of the user's chosen values.
        if (File.Exists(Path.Combine(root, JsonPackageConfigurationStore.FileName)) &&
            TryContain(root, JsonPackageConfigurationStore.FileName, out var configPath, out var configRelative) &&
            !sources.Any(s => string.Equals(s.Entry.RelativePath, configRelative, StringComparison.OrdinalIgnoreCase)))
        {
            sources.Add((configPath, new ManifestFileEntry
            {
                RelativePath = configRelative,
                Captured = true,
            }));
        }

        var pointId = NewPointId();
        var pointDirectory = PointDirectory(packageId, pointId);
        var configurationDirectory = Path.Combine(pointDirectory, ConfigurationFolderName);

        var manifest = new RestorePointManifest
        {
            SchemaVersion = ManifestSchemaVersion,
            Id = pointId.Value,
            PackageId = packageId.Value,
            Version = record.Version,
            Operation = request.Operation,
            InstallRoot = root,
            CapturedAt = _clock.UtcNow,
            Files = [.. sources.Select(s => s.Entry)],
            InstallationRecord = ManifestInstallationRecord.From(record),
            ServiceDefinition = request.ServiceDefinition is null
                ? null
                : new ManifestServiceDefinition
                {
                    Name = request.ServiceDefinition.Name,
                    Definition = request.ServiceDefinition.Definition,
                },
        };

        try
        {
            Directory.CreateDirectory(pointDirectory);

            foreach (var (fullPath, entry) in sources)
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (!entry.Captured)
                {
                    continue;
                }

                if (!TryContain(configurationDirectory, entry.RelativePath, out var destination, out _))
                {
                    TryDeleteDirectory(pointDirectory);

                    return OperationResult<RestorePoint>.Failure(Problem.Error(
                        ProblemCodes.RestorePointPathOutsideRoot,
                        component: packageId.Value,
                        detail: entry.RelativePath));
                }

                await CopyAsync(fullPath, destination, cancellationToken).ConfigureAwait(false);
            }

            // Last, deliberately: until this exists the directory is an incomplete capture
            // and every reader ignores it.
            await WriteManifestAsync(pointDirectory, manifest, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            TryDeleteDirectory(pointDirectory);
            return OperationResult<RestorePoint>.Cancelled();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or JsonException)
        {
            // All or nothing: a half-captured point would let the pipeline run a
            // destructive operation believing it is protected (C43).
            TryDeleteDirectory(pointDirectory);
            _log.LogError(ex, "Restore point for {PackageId} could not be captured", packageId.Value);

            return OperationResult<RestorePoint>.Failure(Problem.Error(
                ProblemCodes.RestorePointCaptureFailed,
                component: packageId.Value,
                detail: ex.Message));
        }

        var descriptor = new RestorePoint
        {
            Id = pointId,
            PackageId = packageId,
            Version = record.Version,
            Operation = request.Operation,
            CapturedAt = manifest.CapturedAt,
            ConfigurationFileCount = manifest.Files.Count,
            IncludesServiceDefinition = manifest.ServiceDefinition is not null,
        };

        List<Problem> pruning;

        try
        {
            pruning = await EnforceBoundAsync(packageId, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // The capture itself finished. Reporting the whole call as cancelled because
            // housekeeping was interrupted would tell the caller it has no protection when
            // it does, and the caller would then refuse an operation it could safely run.
            pruning = [];
        }

        return pruning.Count == 0
            ? OperationResult<RestorePoint>.Success(descriptor)
            : OperationResult<RestorePoint>.SuccessWithProblems(descriptor, [.. pruning]);
    }

    public async Task<RestoreReport> RestoreAsync(
        PackageId packageId,
        RestorePointId pointId,
        CancellationToken cancellationToken = default)
    {
        var restored = new List<RestoredItem>();
        var notRestored = new List<RestoredItem>();
        var problems = new List<Problem>();

        var pointDirectory = PointDirectory(packageId, pointId);
        var load = await LoadAsync(pointDirectory, packageId, cancellationToken).ConfigureAwait(false);

        if (load.Value is not { } point)
        {
            return new RestoreReport
            {
                PointId = pointId,
                PackageId = packageId,
                Status = load.IsCancelled ? OperationStatus.Cancelled : OperationStatus.Failed,
                Restored = [],
                NotRestored = [],
                Problems = load.Problems,
            };
        }

        var configurationDirectory = Path.Combine(pointDirectory, ConfigurationFolderName);

        try
        {
            foreach (var entry in point.Files)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var item = new RestoredItem
                {
                    Kind = RestoredItemKind.Configuration,
                    Name = entry.RelativePath,
                };

                // Checked again here, against the root the manifest names, because the
                // manifest is a file on the user's disk. Without this, editing one line of
                // JSON turns a restore into "overwrite or delete any file on this machine".
                if (!TryContain(point.Root, entry.RelativePath, out var target, out _) ||
                    !TryContain(configurationDirectory, entry.RelativePath, out var source, out _))
                {
                    notRestored.Add(item);
                    problems.Add(Problem.Error(
                        ProblemCodes.RestorePointPathOutsideRoot,
                        component: packageId.Value,
                        detail: entry.RelativePath));

                    continue;
                }

                try
                {
                    if (entry.Captured)
                    {
                        if (!File.Exists(source))
                        {
                            notRestored.Add(item);
                            problems.Add(Problem.Error(
                                ProblemCodes.RestorePointIncomplete,
                                component: packageId.Value,
                                detail: entry.RelativePath));

                            continue;
                        }

                        await CopyAsync(source, target, cancellationToken).ConfigureAwait(false);
                    }
                    else if (File.Exists(target))
                    {
                        // The file did not exist when the point was taken, so the operation
                        // created it. Leaving it behind would report a restored environment
                        // that still carries the failed operation's output.
                        File.Delete(target);
                    }

                    restored.Add(item);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
                {
                    notRestored.Add(item);
                    problems.Add(Problem.Error(
                        ProblemCodes.RestorePointRestoreFailed,
                        component: packageId.Value,
                        detail: $"{entry.RelativePath}: {ex.Message}"));
                }
            }
        }
        catch (OperationCanceledException)
        {
            return new RestoreReport
            {
                PointId = pointId,
                PackageId = packageId,
                Status = OperationStatus.Cancelled,
                Restored = restored,
                NotRestored = notRestored,
                ServiceDefinition = point.ServiceDefinition,
                Problems = problems,
            };
        }

        await RestoreRecordAsync(point, restored, notRestored, problems, cancellationToken).ConfigureAwait(false);

        if (notRestored.Count > 0)
        {
            // Fatal and reported (CR-23). The point is deliberately left where it is: a
            // second attempt has to be possible, and this is the only copy of the state.
            _log.LogError(
                "Restore point {PointId} for {PackageId} did not fully restore: {Count} item(s) outstanding",
                pointId.Value,
                packageId.Value,
                notRestored.Count);
        }

        return new RestoreReport
        {
            PointId = pointId,
            PackageId = packageId,
            Status = notRestored.Count == 0 ? OperationStatus.Succeeded : OperationStatus.Failed,
            Restored = restored,
            NotRestored = notRestored,
            ServiceDefinition = point.ServiceDefinition,
            Problems = problems,
        };
    }

    public Task<OperationResult> ReleaseAsync(
        PackageId packageId,
        RestorePointId pointId,
        CancellationToken cancellationToken = default)
    {
        var pointDirectory = PointDirectory(packageId, pointId);

        if (!TryContain(PointsRoot, pointDirectory, out var contained, out _))
        {
            // Unreachable while both identifiers are validated types, and checked anyway:
            // this is the one method that deletes a directory tree.
            return Task.FromResult(OperationResult.Failure(Problem.Error(
                ProblemCodes.RestorePointPathOutsideRoot,
                component: packageId.Value,
                detail: pointId.Value)));
        }

        try
        {
            if (Directory.Exists(contained))
            {
                Directory.Delete(contained, recursive: true);
            }

            // Releasing something already gone is success. The caller releases after a
            // successful operation, and reporting a failure here would turn an operation
            // that worked into one the user is told failed.
            return Task.FromResult(OperationResult.Success());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.LogWarning(ex, "Restore point {PointId} could not be released", pointId.Value);

            return Task.FromResult(OperationResult.Failure(Problem.Error(
                ProblemCodes.RestorePointReleaseFailed,
                component: packageId.Value,
                detail: ex.Message)));
        }
    }

    /// <remarks>
    /// Cancellation propagates as <see cref="OperationCanceledException"/> rather than as
    /// a result: this is a read with no envelope to describe an outcome in, and a
    /// truncated list returned as if it were complete would be worse than no list.
    /// </remarks>
    public async Task<IReadOnlyList<RestorePoint>> ListAsync(
        PackageId packageId,
        CancellationToken cancellationToken = default)
    {
        var packageDirectory = PackageDirectory(packageId);

        if (!Directory.Exists(packageDirectory))
        {
            return [];
        }

        string[] candidates;

        try
        {
            candidates = Directory.GetDirectories(packageDirectory);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.LogWarning(ex, "Restore points for {PackageId} could not be listed", packageId.Value);
            return [];
        }

        var points = new List<RestorePoint>(candidates.Length);

        foreach (var candidate in candidates)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var load = await LoadAsync(candidate, packageId, cancellationToken).ConfigureAwait(false);

            if (load.Value is { } point)
            {
                points.Add(point.Descriptor);
                continue;
            }

            // Not an error for the listing: an unreadable point is one nothing can be
            // restored from, and failing the whole call would hide the points that are
            // still good.
            _log.LogWarning(
                "Restore point directory {Directory} was ignored: {Code}",
                candidate,
                load.Problems.Count > 0 ? load.Problems[0].Code : ProblemCodes.RestorePointManifestCorrupt);
        }

        return
        [
            .. points
                .OrderByDescending(p => p.CapturedAt)
                .ThenByDescending(p => p.Id.Value, StringComparer.Ordinal)
        ];
    }

    /// <summary>
    /// Puts the installation record back, so the store again describes the installation
    /// that is on disk.
    /// </summary>
    /// <remarks>
    /// Removed and re-added rather than updated in place, because
    /// <see cref="IInstalledPackageStore"/> exposes exactly those two operations and a
    /// restore must produce the captured record, not a merge of it with whatever the
    /// failed operation wrote. A failed removal skips the add: adding on top of a record
    /// that is still there would leave two records for one version, which is a worse
    /// state than the one being recovered from.
    /// </remarks>
    private async Task RestoreRecordAsync(
        LoadedPoint point,
        List<RestoredItem> restored,
        List<RestoredItem> notRestored,
        List<Problem> problems,
        CancellationToken cancellationToken)
    {
        var item = new RestoredItem
        {
            Kind = RestoredItemKind.InstallationRecord,
            Name = point.Record.Version,
        };

        var removal = await _installedPackages
            .RemoveAsync(point.Record.PackageId, point.Record.Version, cancellationToken)
            .ConfigureAwait(false);

        if (!removal.IsSuccess)
        {
            notRestored.Add(item);
            problems.Add(Problem.Error(
                ProblemCodes.RestorePointRestoreFailed,
                component: point.Record.PackageId.Value,
                detail: "The existing installation record could not be cleared."));

            return;
        }

        var addition = await _installedPackages
            .AddAsync(point.Record, cancellationToken)
            .ConfigureAwait(false);

        if (addition.IsSuccess)
        {
            restored.Add(item);
            return;
        }

        notRestored.Add(item);
        problems.Add(Problem.Error(
            ProblemCodes.RestorePointRestoreFailed,
            component: point.Record.PackageId.Value,
            detail: "The captured installation record could not be written back."));
    }

    /// <summary>
    /// Releases the oldest points until the Package is back within
    /// <see cref="RestorePointPolicy.MaximumPerPackage"/>.
    /// </summary>
    /// <remarks>
    /// Runs after the capture succeeded, never before it. Pruning first would mean a
    /// housekeeping failure prevents an operation from being protected, and oldest-first
    /// is what makes the bound predictable: the point most likely to still be needed is
    /// the newest one.
    /// </remarks>
    private async Task<List<Problem>> EnforceBoundAsync(PackageId packageId, CancellationToken cancellationToken)
    {
        var problems = new List<Problem>();
        var points = await ListAsync(packageId, cancellationToken).ConfigureAwait(false);

        if (points.Count <= RestorePointPolicy.MaximumPerPackage)
        {
            return problems;
        }

        var oldestFirst = points
            .OrderBy(p => p.CapturedAt)
            .ThenBy(p => p.Id.Value, StringComparer.Ordinal)
            .Take(points.Count - RestorePointPolicy.MaximumPerPackage);

        foreach (var point in oldestFirst)
        {
            var release = await ReleaseAsync(packageId, point.Id, cancellationToken).ConfigureAwait(false);

            if (!release.IsSuccess)
            {
                // Reported, never silent (§17.4 rule 1) — and never escalated into a
                // failed capture, because the point the caller asked for does exist.
                problems.AddRange(release.Problems);
            }
        }

        return problems;
    }

    private async Task<OperationResult<LoadedPoint>> LoadAsync(
        string pointDirectory,
        PackageId packageId,
        CancellationToken cancellationToken)
    {
        var manifestPath = Path.Combine(pointDirectory, ManifestFileName);

        if (!File.Exists(manifestPath))
        {
            return OperationResult<LoadedPoint>.Failure(Problem.Error(
                ProblemCodes.RestorePointNotFound,
                component: packageId.Value,
                detail: pointDirectory));
        }

        RestorePointManifest? manifest;

        try
        {
            await using var stream = new FileStream(
                manifestPath, FileMode.Open, FileAccess.Read, FileShare.Read,
                bufferSize: 4096, useAsync: true);

            manifest = await JsonSerializer
                .DeserializeAsync<RestorePointManifest>(stream, ManifestOptions, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return OperationResult<LoadedPoint>.Cancelled();
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return OperationResult<LoadedPoint>.Failure(Problem.Error(
                ProblemCodes.RestorePointManifestCorrupt,
                component: packageId.Value,
                detail: ex.Message));
        }

        if (manifest is null ||
            !TryInterpret(manifest, Path.GetFileName(pointDirectory), out var point) ||
            point.Descriptor.PackageId != packageId)
        {
            return OperationResult<LoadedPoint>.Failure(Problem.Error(
                ProblemCodes.RestorePointManifestCorrupt,
                component: packageId.Value,
                detail: pointDirectory));
        }

        return OperationResult<LoadedPoint>.Success(point);
    }

    /// <summary>
    /// Turns a manifest into the domain values it claims to describe, or rejects it.
    /// </summary>
    /// <remarks>
    /// Every identifier is re-validated through its own type rather than trusted because
    /// it came from a file this application wrote. The manifest lives on the user's disk;
    /// "we wrote it" is not a property that survives a text editor, and the identifiers
    /// become directory names.
    /// </remarks>
    private static bool TryInterpret(
        RestorePointManifest manifest,
        string expectedDirectoryName,
        out LoadedPoint point)
    {
        point = null!;

        if (manifest.SchemaVersion != ManifestSchemaVersion ||
            !string.Equals(manifest.Id, expectedDirectoryName, StringComparison.Ordinal) ||
            !RestorePointId.TryCreate(manifest.Id, out var pointId) ||
            !PackageId.TryCreate(manifest.PackageId, out var packageId) ||
            string.IsNullOrWhiteSpace(manifest.Version) ||
            !TryResolveRoot(manifest.InstallRoot, out var root))
        {
            return false;
        }

        var record = manifest.InstallationRecord;

        if (record is null ||
            !PackageId.TryCreate(record.PackageId, out var recordPackageId) ||
            string.IsNullOrWhiteSpace(record.Version) ||
            string.IsNullOrWhiteSpace(record.InstallRoot) ||
            string.IsNullOrWhiteSpace(record.DeclarationRevision))
        {
            return false;
        }

        if (manifest.ServiceDefinition is { } declaredService &&
            (string.IsNullOrWhiteSpace(declaredService.Name) || declaredService.Definition is null))
        {
            // A point that claims to hold a service definition but holds half of one would
            // restore an environment the report describes as complete.
            return false;
        }

        // A hand-edited manifest can contain null where the writer never writes one, so
        // every collection is treated as possibly absent rather than assumed.
        ManifestFileEntry[] files = manifest.Files is { } declared
            ? declared.Where(f => f is not null && !string.IsNullOrWhiteSpace(f.RelativePath)).ToArray()
            : [];

        point = new LoadedPoint
        {
            Descriptor = new RestorePoint
            {
                Id = pointId.Value,
                PackageId = packageId.Value,
                Version = manifest.Version,
                Operation = manifest.Operation,
                CapturedAt = manifest.CapturedAt,
                ConfigurationFileCount = files.Length,
                IncludesServiceDefinition = manifest.ServiceDefinition is not null,
            },
            Record = new InstallationRecord
            {
                PackageId = recordPackageId.Value,
                Version = record.Version,
                InstallRoot = record.InstallRoot,
                DataDirectory = record.DataDirectory,
                DeclarationRevision = record.DeclarationRevision,
                InstalledAt = record.InstalledAt,
                CreatedPaths = record.CreatedPaths is { } paths ? paths : [],
            },
            Root = root,
            Files = files,
            ServiceDefinition = manifest.ServiceDefinition is { Name: not null, Definition: not null } definition
                ? new ServiceDefinitionSnapshot
                {
                    Name = definition.Name,
                    Definition = definition.Definition,
                }
                : null,
        };

        return true;
    }

    private RestorePointId NewPointId()
    {
        // Sortable time first so the directory listing reads chronologically for whoever
        // is diagnosing, and a random suffix so two captures within the same millisecond —
        // or under a test clock that does not move — cannot collide.
        var stamp = _clock.UtcNow.UtcDateTime.ToString("yyyyMMdd'T'HHmmssfff'Z'", CultureInfo.InvariantCulture);
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var candidate = $"{stamp}-{suffix}";

        if (!RestorePointId.TryCreate(candidate, out var id))
        {
            // A generated identifier its own type rejects is a defect, not an operational
            // failure, and travels as one (§17.2 class 3).
            throw new InvalidOperationException($"Generated restore point identifier '{candidate}' is not valid.");
        }

        return id.Value;
    }

    private string PackageDirectory(PackageId packageId) => Path.Combine(PointsRoot, packageId.Value);

    private string PointDirectory(PackageId packageId, RestorePointId pointId) =>
        Path.Combine(PackageDirectory(packageId), pointId.Value);

    /// <summary>Resolves a root to a full path, or reports that it cannot be one.</summary>
    private static bool TryResolveRoot(string candidate, out string root)
    {
        root = string.Empty;

        if (string.IsNullOrWhiteSpace(candidate) || !Path.IsPathFullyQualified(candidate))
        {
            // A relative root has no meaning here: it would be resolved against the
            // process's working directory, which is not a location this application owns.
            return false;
        }

        try
        {
            root = Path.GetFullPath(candidate);
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    /// <summary>
    /// Resolves <paramref name="candidate"/> against <paramref name="root"/> and proves
    /// the result sits inside it.
    /// </summary>
    /// <remarks>
    /// The prefix test runs on the <em>resolved</em> paths, so <c>..</c>, a doubled
    /// separator and a short 8.3-style spelling have all been collapsed before anything is
    /// compared. Comparing the text as given would accept
    /// <c>{root}\config\..\..\windows</c>, which is the failure this check exists for.
    /// Case-insensitively, because the file system this runs on is.
    /// </remarks>
    private static bool TryContain(string root, string candidate, out string fullPath, out string relativePath)
    {
        fullPath = string.Empty;
        relativePath = string.Empty;

        if (string.IsNullOrWhiteSpace(root) || string.IsNullOrWhiteSpace(candidate))
        {
            return false;
        }

        try
        {
            var resolvedRoot = Path.GetFullPath(root);

            var combined = Path.IsPathFullyQualified(candidate) || candidate.StartsWith('\\') || candidate.StartsWith('/')
                ? candidate
                : Path.Combine(resolvedRoot, candidate);

            var resolved = Path.GetFullPath(combined);

            var prefix = resolvedRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                + Path.DirectorySeparatorChar;

            if (!resolved.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            fullPath = resolved;
            relativePath = resolved[prefix.Length..];

            // The root itself is not something inside the root; a caller that names it is
            // asking to capture or overwrite a directory as though it were a file.
            return relativePath.Length > 0;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    private static async Task CopyAsync(string source, string destination, CancellationToken cancellationToken)
    {
        var parent = Path.GetDirectoryName(destination);

        if (!string.IsNullOrEmpty(parent))
        {
            Directory.CreateDirectory(parent);
        }

        await using var input = new FileStream(
            source, FileMode.Open, FileAccess.Read, FileShare.Read,
            bufferSize: 4096, useAsync: true);

        await using var output = new FileStream(
            destination, FileMode.Create, FileAccess.Write, FileShare.None,
            bufferSize: 4096, useAsync: true);

        await input.CopyToAsync(output, cancellationToken).ConfigureAwait(false);
        await output.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Writes the manifest through a temporary file, so it is never half-written.</summary>
    /// <remarks>
    /// The manifest is what makes a directory a point. A truncated one would describe a
    /// capture that is not there, and the move is the only step a reader can observe
    /// (§10.6).
    /// </remarks>
    private static async Task WriteManifestAsync(
        string pointDirectory,
        RestorePointManifest manifest,
        CancellationToken cancellationToken)
    {
        var path = Path.Combine(pointDirectory, ManifestFileName);
        var temporaryPath = path + ".tmp";

        await using (var stream = new FileStream(
                         temporaryPath, FileMode.Create, FileAccess.Write, FileShare.None,
                         bufferSize: 4096, useAsync: true))
        {
            await JsonSerializer
                .SerializeAsync(stream, manifest, ManifestOptions, cancellationToken)
                .ConfigureAwait(false);

            await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
        }

        File.Move(temporaryPath, path, overwrite: true);
    }

    private void TryDeleteDirectory(string directory)
    {
        try
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Leaving a partial directory behind is untidy; failing the capture a second
            // time because the cleanup failed would replace a clear report with a
            // confusing one. It is recorded, not suppressed.
            _log.LogWarning(ex, "Incomplete restore point directory {Directory} could not be removed", directory);
        }
    }

    /// <summary>A point as this build understands it, after its manifest was validated.</summary>
    private sealed record LoadedPoint
    {
        public required RestorePoint Descriptor { get; init; }

        public required InstallationRecord Record { get; init; }

        /// <summary>The versioned root, resolved. Every restored path must sit inside it.</summary>
        public required string Root { get; init; }

        public required IReadOnlyList<ManifestFileEntry> Files { get; init; }

        public ServiceDefinitionSnapshot? ServiceDefinition { get; init; }
    }
}

/// <summary>The on-disk description of one restore point.</summary>
/// <remarks>
/// <para>
/// A shape of its own rather than the domain records serialized directly. Two reasons,
/// both concrete: <see cref="PackageId"/> is a validated wrapper with no public
/// constructor, so a serializer would reconstruct it without ever running its validation
/// — and a manifest that mirrored a domain type would change format the day that type
/// gained a property, silently making every existing point unreadable.
/// </para>
/// <para>
/// <see cref="SchemaVersion"/> is what allows a later build to refuse a point it does not
/// understand instead of misreading it.
/// </para>
/// </remarks>
internal sealed record RestorePointManifest
{
    public int SchemaVersion { get; init; }

    public string Id { get; init; } = string.Empty;

    public string PackageId { get; init; } = string.Empty;

    public string Version { get; init; } = string.Empty;

    public ProtectedOperation Operation { get; init; }

    /// <summary>The versioned root the captured files belong to.</summary>
    public string InstallRoot { get; init; } = string.Empty;

    public DateTimeOffset CapturedAt { get; init; }

    public IReadOnlyList<ManifestFileEntry> Files { get; init; } = [];

    public ManifestInstallationRecord? InstallationRecord { get; init; }

    public ManifestServiceDefinition? ServiceDefinition { get; init; }
}

/// <summary>One configuration file the point accounts for.</summary>
internal sealed record ManifestFileEntry
{
    /// <summary>Where it lives, relative to the versioned root.</summary>
    /// <remarks>
    /// Relative, so a point stays meaningful if the root is ever spelled differently, and
    /// so nothing in the manifest is an absolute path that a restore could follow
    /// somewhere else.
    /// </remarks>
    public string RelativePath { get; init; } = string.Empty;

    /// <summary>
    /// True when the file existed at capture and its content is held in the point; false
    /// when it was absent, which restoring reproduces by deleting it.
    /// </summary>
    public bool Captured { get; init; }
}

/// <summary>The captured installation record, as plain values.</summary>
internal sealed record ManifestInstallationRecord
{
    public string PackageId { get; init; } = string.Empty;

    public string Version { get; init; } = string.Empty;

    public string InstallRoot { get; init; } = string.Empty;

    public string? DataDirectory { get; init; }

    public string DeclarationRevision { get; init; } = string.Empty;

    public DateTimeOffset InstalledAt { get; init; }

    public IReadOnlyList<string> CreatedPaths { get; init; } = [];

    public static ManifestInstallationRecord From(InstallationRecord record) => new()
    {
        PackageId = record.PackageId.Value,
        Version = record.Version,
        InstallRoot = record.InstallRoot,
        DataDirectory = record.DataDirectory,
        DeclarationRevision = record.DeclarationRevision,
        InstalledAt = record.InstalledAt,
        CreatedPaths = record.CreatedPaths,
    };
}

/// <summary>The captured service definition.</summary>
internal sealed record ManifestServiceDefinition
{
    public string Name { get; init; } = string.Empty;

    public string Definition { get; init; } = string.Empty;
}
