using System.IO;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Results;
using Microsoft.Extensions.Logging;

namespace DevServer.Infrastructure.Projects;

/// <summary>
/// One Project's configuration, as one JSON file (CR-5).
/// </summary>
/// <remarks>
/// <para>
/// <b>JSON, one file per Project.</b> CR-5 settles the store in those words: the storage
/// lists of `10` are split by editability rather than by subject, and Project Configuration
/// is the thing a developer opens and edits. The registration row stays in SQLite; these are
/// the values.
/// </para>
/// <para>
/// <b>Under the application's configuration directory, never inside the user's project.</b>
/// CR-5 does not say where the file goes, and only one reading survives the rest of `04`: a
/// file written into the source tree would mean that importing a Project modified it, which
/// `04` forbids in terms, and that removing a Project either left litter inside a directory
/// `04` protects or deleted something in it. So it goes beside the application's own
/// settings, in a <c>projects</c> folder, named for the Project's identifier.
/// </para>
/// <para>
/// <b>Isolation is the layout, not the caller's care</b> (`14` §11.3). One file per Project
/// means no Project's configuration is reachable as a side effect of loading another's:
/// there is no shared document to read the wrong section of, and a write naming the wrong
/// Project produces a file the other Project never opens. A single document holding every
/// Project's settings would satisfy the same contract and would make isolation a matter of
/// everybody indexing correctly, forever.
/// </para>
/// <para>
/// <b>The file name is the identifier, and that is safe by construction rather than by
/// sanitizing here.</b> <see cref="ProjectId"/> admits lower-case letters, digits and
/// hyphens, refuses a leading or trailing hyphen and admits no dot at all — so
/// <c>..</c> is not expressible, no separator can appear, and no value this application
/// mints can escape the directory. Sanitizing at this end instead would mean two identifiers
/// could map to one file.
/// </para>
/// <para>
/// Reading and writing go through <see cref="IJsonFileStore"/> rather than through the file
/// system directly, so this type inherits atomic replacement and corrupt-file preservation
/// (§10.6) instead of implementing them a second time and differently.
/// </para>
/// </remarks>
internal sealed class JsonProjectConfigurationStore : IProjectConfigurationStore
{
    /// <summary>Names this component in a <see cref="Problem"/>; never a file path.</summary>
    private const string Component = "ProjectConfigurationStore";

    /// <summary>The folder, under the application's configuration directory, that holds them.</summary>
    /// <remarks>
    /// A folder of its own rather than files beside <c>settings.json</c>: a directory
    /// listing that mixes the application's own settings with one file per Project makes the
    /// application's settings hard to find exactly as the number of Projects grows.
    /// </remarks>
    private const string ProjectsFolder = "projects";

    private readonly IAppPaths _paths;
    private readonly IJsonFileStore _files;
    private readonly ILogger<JsonProjectConfigurationStore> _log;

    public JsonProjectConfigurationStore(
        IAppPaths paths,
        IJsonFileStore files,
        ILogger<JsonProjectConfigurationStore> log)
    {
        _paths = paths;
        _files = files;
        _log = log;
    }

    /// <inheritdoc />
    public async Task<OperationResult<ProjectConfiguration>> ReadAsync(
        ProjectId projectId,
        CancellationToken cancellationToken = default)
    {
        var path = PathFor(projectId);

        var read = await _files
            .ReadAsync<StoredProjectConfiguration>(path, cancellationToken)
            .ConfigureAwait(false);

        if (!read.IsSuccess)
        {
            // A file that is there and cannot be read holds values the user set. Answering
            // with an empty configuration would discard them, and the next write would make
            // that permanent.
            _log.LogWarning("Configuration for project {ProjectId} could not be read", projectId.Value);

            return OperationResult<ProjectConfiguration>.Failure(Problem.Error(
                ProblemCodes.ProjectConfigurationUnreadable,
                component: Component,
                detail: projectId.Value));
        }

        // Absent is empty, and reported as success. `05` gives Project Configuration no
        // defaults and no keys, so a Project that has never been configured genuinely has
        // nothing — this is the one place a Project deliberately behaves unlike a Package,
        // whose configuration is seeded at install and whose absence therefore means damage.
        return OperationResult<ProjectConfiguration>.Success(new ProjectConfiguration
        {
            ProjectId = projectId,
            Values = read.Value?.Values ?? new Dictionary<string, string>(),
            Processes = read.Value?.Processes ?? [],
            AppPort = read.Value?.AppPort,
            AppIsOnIpv6 = read.Value?.AppIsOnIpv6 ?? false,
            IsUnfinished = read.Value?.IsUnfinished ?? false,
            IsPreparing = read.Value?.IsPreparing ?? false,
            UnfilledDatabase = read.Value?.UnfilledDatabase,
            NotMissed = read.Value?.NotMissed ?? [],
        });
    }

    /// <inheritdoc />
    public async Task<OperationResult> WriteAsync(
        ProjectConfiguration configuration,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var path = PathFor(configuration.ProjectId);

        // The whole set, in one replace-by-move. `14` §11.5 rule 3 requires a configuration
        // set to be accepted whole or rejected whole, and a partial write is exactly the
        // half-configured state Rule 13 exists to prevent — here it would also be
        // irreversible, since the previous values are what it overwrote.
        var written = await _files
            .WriteAsync(
                path,
                new StoredProjectConfiguration
                {
                    Values = new Dictionary<string, string>(configuration.Values),
                    Processes = [.. configuration.Processes],
                    AppPort = configuration.AppPort,
                    AppIsOnIpv6 = configuration.AppIsOnIpv6,
                    IsUnfinished = configuration.IsUnfinished,
                    IsPreparing = configuration.IsPreparing,
                    UnfilledDatabase = configuration.UnfilledDatabase,
                    NotMissed = [.. configuration.NotMissed],
                },
                cancellationToken)
            .ConfigureAwait(false);

        if (written.IsSuccess)
        {
            return OperationResult.Success();
        }

        _log.LogError(
            "Configuration for project {ProjectId} could not be written",
            configuration.ProjectId.Value);

        return OperationResult.Failure(Problem.Error(
            ProblemCodes.ProjectConfigurationWriteFailed,
            component: Component,
            detail: configuration.ProjectId.Value));
    }

    /// <inheritdoc />
    public Task<OperationResult> RemoveAsync(
        ProjectId projectId,
        CancellationToken cancellationToken = default) =>
        Task.Run(() => Remove(projectId), cancellationToken);

    /// <summary>Deletes this application's own file for a Project that is going away.</summary>
    /// <remarks>
    /// <para>
    /// Ours, not the user's. It sits in the application's configuration directory and was
    /// never part of the project's source tree, so this is not the deletion `04` protects
    /// against — and leaving it would be litter this application created and then abandoned.
    /// </para>
    /// <para>
    /// A file that is already gone is a success (Rule 12). Nothing else under that directory
    /// is touched: the path is composed from one identifier, and one identifier names one
    /// file.
    /// </para>
    /// </remarks>
    private OperationResult Remove(ProjectId projectId)
    {
        var path = PathFor(projectId);

        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }

            return OperationResult.Success();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.LogWarning(ex, "Configuration for project {ProjectId} could not be removed", projectId.Value);

            return OperationResult.Failure(Problem.Error(
                ProblemCodes.ProjectConfigurationWriteFailed,
                component: Component,
                detail: projectId.Value));
        }
    }

    /// <summary>The one file that holds this Project's values.</summary>
    private string PathFor(ProjectId projectId) =>
        Path.Combine(_paths.ConfigurationDirectory, ProjectsFolder, $"{projectId.Value}.json");

    /// <summary>The document as it sits on disk.</summary>
    /// <remarks>
    /// <para>
    /// A shape of its own rather than serializing <see cref="ProjectConfiguration"/>
    /// directly, because that record carries the <see cref="ProjectId"/> and the identifier
    /// is already the file's name. Writing it inside as well would create a second place for
    /// it to be, and a file whose contents disagreed with its name would be a Project's
    /// settings loaded for another Project.
    /// </para>
    /// <para>
    /// A mutable class with a settable property because the JSON serializer constructs it
    /// when reading; the record it becomes on the way out is what callers see.
    /// </para>
    /// </remarks>
    private sealed class StoredProjectConfiguration
    {
        /// <summary>The values, exactly as the user set them.</summary>
        /// <remarks>
        /// Nothing here interprets a key or a value: `05` names none, and a store that knew
        /// what any of them meant would be the Core learning a vocabulary Rule 3 keeps out.
        /// </remarks>
        public Dictionary<string, string> Values { get; set; } = [];

        public List<ConfiguredProcess>? Processes { get; set; }

        public int? AppPort { get; set; }

        public bool AppIsOnIpv6 { get; set; }

        public bool IsUnfinished { get; set; }

        public bool IsPreparing { get; set; }

        public string? UnfilledDatabase { get; set; }

        public List<string>? NotMissed { get; set; }
    }
}
