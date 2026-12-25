using System.IO;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;

namespace DevServer.Infrastructure.Repository;

/// <summary>
/// The one type that decides where a retrieved artifact lives on this machine.
/// </summary>
/// <remarks>
/// <para>
/// Sole authority over the layout, deliberately. Availability reporting has to answer "is
/// this version already here" without downloading anything, and the obvious way to answer
/// it — a second piece of code composing the same path — is how two layouts come to
/// exist. They agree in testing and disagree on the machine of whoever pointed the
/// download directory somewhere else, at which point every artifact is fetched again, the
/// cache silently stops being one, and nothing reports a fault.
/// </para>
/// <para>
/// <b>Nothing here opens a file.</b> Presence is the only question this type answers, and
/// it is the only one it is <em>able</em> to answer: verification belongs to
/// <see cref="IArtifactSource"/> and runs on every retrieval, cache hit included (§12.6).
/// A cache that could pronounce something verified would be a second trust root, and the
/// cheapest way to get arbitrary content installed would be to put a file in a folder
/// (C45).
/// </para>
/// <para>
/// The Package identifier, the version and the declared location all originate outside
/// this process, so every path this type produces is proved to sit inside the cache root
/// before it is handed back. Without that proof a version of <c>..\..\Windows\System32</c>
/// would decide where a downloaded file is written.
/// </para>
/// <para>
/// <b>The root is <see cref="IAppPaths.DefaultDownloadDirectory"/> and never
/// <c>RepositoryDefinition.Directory</c>, and that is a reading of CR-6 rather than an
/// oversight.</b> `06` puts "Repository storage implementation" out of scope and settles
/// nothing here, so CR-6 is the only text that defines the Local Cache Repository, and it
/// defines it as <em>the application's own download directory</em> — singular, and the
/// application's. Several definitions of that kind could each name a different directory;
/// one <see cref="IArtifactCache"/> is registered, one type decides the layout, and a
/// retrieval writes to one place, so there is no answer to "which of them does a download
/// go into" that this build could give. Taking a directory from a definition would
/// therefore mean either honouring one arbitrarily or splitting the cache — and the
/// second contradicts §12.6's single layout while the first is a coin toss the user never
/// sees.
/// </para>
/// <para>
/// <b>What changed is that the setting is no longer silent.</b> Until this was fixed a
/// user could point the cache elsewhere in <c>repositories.json</c>, be accepted, and be
/// ignored: every artifact was fetched again into the directory they thought they had
/// left, and nothing reported anything. A value the application reads and does not honour
/// is the silent failure §17.4 rule 1 forbids and the unpredictability Rule 12 forbids, so
/// the definitions store now refuses a Local Cache directory that is not this one, with
/// <see cref="DevServer.Core.Results.ProblemCodes.RepositoryDefinitionsCacheDirectoryUnsupported"/>.
/// Whether a user ought to be able to relocate the cache is a product question no approved
/// document answers; it is raised as <b>CR-27</b>, and until it is answered this build
/// reports rather than guesses where verified artifacts are kept.
/// </para>
/// </remarks>
internal sealed class FileArtifactCache : IArtifactCache
{
    private readonly IAppPaths _paths;

    /// <summary>Creates a cache over the application's resolved locations.</summary>
    /// <remarks>
    /// The root is read from <paramref name="paths"/> on each call rather than copied into
    /// a field here. A captured copy would go on naming the previous download directory
    /// for the life of the process, so the artifacts a user moved would be re-fetched and
    /// the cache they configured would appear to do nothing.
    /// </remarks>
    /// <param name="paths">The resolved application locations.</param>
    public FileArtifactCache(IAppPaths paths)
    {
        ArgumentNullException.ThrowIfNull(paths);

        _paths = paths;
    }

    /// <summary>True when an artifact for this version is already present locally.</summary>
    /// <remarks>
    /// <para>
    /// <see cref="File.Exists(string)"/> and nothing more. It cannot hash, cannot open and
    /// cannot consult the integrity index, because the moment presence is allowed to imply
    /// usability a caller will skip the verification §12.6 requires on every retrieval —
    /// and the skip is invisible until the day someone drops a file into the directory.
    /// </para>
    /// <para>
    /// The token is accepted for symmetry with the rest of the contract and not acted on:
    /// the answer is one file-system probe, and reporting cancellation from it would turn
    /// a place that used to answer into a place that throws, part-way through a retrieval
    /// that has its own cancellation reporting.
    /// </para>
    /// </remarks>
    /// <param name="packageId">The Package the artifact belongs to.</param>
    /// <param name="version">The version being asked about.</param>
    /// <param name="location">The artifact location, as the declaration names it.</param>
    /// <param name="cancellationToken">Accepted for contract symmetry.</param>
    /// <returns>True when a file is present at the resolved path.</returns>
    public Task<bool> ContainsAsync(
        PackageId packageId,
        string version,
        string location,
        CancellationToken cancellationToken = default)
    {
        var path = ResolvePath(packageId, version, location);

        return Task.FromResult(path is not null && File.Exists(path));
    }

    /// <summary>Where an artifact for this version would be stored.</summary>
    /// <remarks>
    /// Null rather than a repaired path. A location that reduces to somewhere outside the
    /// cache root is a condition to report — quietly rewriting it would hide whatever
    /// produced it, and the declaration that named it would keep naming it on every
    /// machine that installs the Package.
    /// </remarks>
    /// <param name="packageId">The Package the artifact belongs to.</param>
    /// <param name="version">The version being asked about.</param>
    /// <param name="location">The artifact location, as the declaration names it.</param>
    /// <returns>The resolved path, or null when there is no path inside the root.</returns>
    public string? ResolvePath(PackageId packageId, string version, string location) =>
        TryResolvePath(packageId, version, location, out var path, out _) ? path : null;

    /// <summary>A link in it leads to somebody else's files.</summary>
    private static readonly EnumerationOptions Everything = new() { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = true };

    private static readonly EnumerationOptions Here = new() { AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = true };

    /// <inheritdoc />
    public Task<long> ClearAsync(CancellationToken cancellationToken = default) =>
        Task.Run(() => Clear(new DirectoryInfo(_paths.DefaultDownloadDirectory), cancellationToken), cancellationToken);

    /// <inheritdoc />
    public Task<IReadOnlyList<KeptDownload>> ListAsync(CancellationToken cancellationToken = default) => Task.Run<IReadOnlyList<KeptDownload>>(
        () =>
        {
            var root = new DirectoryInfo(_paths.DefaultDownloadDirectory);

            return !root.Exists ? [] :
            [
                .. root.EnumerateDirectories("*", Here)
                    .SelectMany(package => package.EnumerateDirectories("*", Here).Select(version => new KeptDownload(
                        package.Name, version.Name, version.EnumerateFiles("*", Everything).Sum(file => file.Length))))
                    .Where(kept => kept.SizeInBytes > 0)
                    .OrderByDescending(kept => kept.SizeInBytes),
            ];
        },
        cancellationToken);

    /// <inheritdoc />
    public Task<long> RemoveAsync(IReadOnlyCollection<KeptDownload> kept, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(kept);

        return Task.Run(
            () => kept.Sum(entry =>
            {
                // Only ever one of the folders that were listed, whatever the names say.
                var folder = new DirectoryInfo(_paths.DefaultDownloadDirectory).EnumerateDirectories("*", Here)
                    .Where(package => package.Name == entry.Package)
                    .SelectMany(package => package.EnumerateDirectories("*", Here))
                    .FirstOrDefault(version => version.Name == entry.Version);

                if (folder is null)
                {
                    return 0L;
                }

                var freed = Clear(folder, cancellationToken);
                RemoveEmpty(folder);
                RemoveEmpty(folder.Parent!);

                return freed;
            }),
            cancellationToken);
    }

    private static void RemoveEmpty(DirectoryInfo folder)
    {
        try
        {
            folder.Delete(recursive: false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Something is still in it.
        }
    }

    private static long Clear(DirectoryInfo root, CancellationToken cancellationToken)
    {
        var freed = 0L;

        if (!root.Exists)
        {
            return freed;
        }

        foreach (var file in root.EnumerateFiles("*", Everything).ToArray())
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                var size = file.Length;
                file.Delete();
                freed += size;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // In use, or not ours to delete. It stays and is counted again the next time.
            }
        }

        // The deepest first, and only those with nothing left in them.
        foreach (var folder in root.EnumerateDirectories("*", Everything).OrderByDescending(folder => folder.FullName.Length).ToArray())
        {
            RemoveEmpty(folder);
        }

        return freed;
    }

    /// <summary>
    /// Resolves the cache path and, on refusal, says what was wrong with it.
    /// </summary>
    /// <remarks>
    /// The reason exists because a caller has to put something in
    /// <see cref="DevServer.Core.Results.Problem.Detail"/> that a maintainer can act on:
    /// "this declaration has no file name at the end of it" and "this identity climbs out
    /// of the cache root" are corrected in different places, and a single null tells the
    /// log neither. It stays developer-facing — 11-NON_FUNCTIONAL_REQUIREMENTS.md keeps
    /// internals off the screen — which is why it is a sentence here and a stable code at
    /// the raise site.
    /// </remarks>
    /// <param name="packageId">The Package the artifact belongs to.</param>
    /// <param name="version">The version being asked about.</param>
    /// <param name="location">The artifact location, as the declaration names it.</param>
    /// <param name="path">The resolved path, or null when the request was refused.</param>
    /// <param name="rejection">Developer-facing reason for a refusal, or null on success.</param>
    /// <returns>True when a path inside the cache root was formed.</returns>
    internal bool TryResolvePath(
        PackageId packageId,
        string version,
        string location,
        out string? path,
        out string? rejection)
    {
        ArgumentNullException.ThrowIfNull(version);
        ArgumentNullException.ThrowIfNull(location);

        path = null;
        rejection = null;

        var name = FileNameOf(location);

        if (string.IsNullOrWhiteSpace(name) || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            rejection = $"'{location}' does not end in a usable file name.";

            return false;
        }

        try
        {
            // Terminated with a separator before the comparison. Without it "…\cache" is a
            // prefix of "…\cache-evil", and a sibling directory would pass a containment
            // test named after the root it is not inside.
            var root = Path.GetFullPath(_paths.DefaultDownloadDirectory + Path.DirectorySeparatorChar);

            // Path.Combine offers no protection on its own: it silently discards
            // everything before a rooted segment, so an identity or a version of
            // "C:\Windows\System32" would decide the destination by itself. The full path
            // is what gets tested, after the climbing segments have been collapsed.
            var candidate = Path.GetFullPath(Path.Combine(root, packageId.Value, version, name));

            if (!candidate.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            {
                rejection = "The resolved cache path is outside the download directory.";

                return false;
            }

            path = candidate;

            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            // A path that cannot be formed is refused like one that escapes. Treating it
            // as "no cache entry" instead would send every retrieval to the network
            // forever, with nothing said about why.
            rejection = ex.Message;

            return false;
        }
    }

    /// <summary>The file name a declared location ends in.</summary>
    /// <remarks>
    /// Taken from the location's path rather than from the text, so a query string or a
    /// fragment never becomes part of a file name. Only the last segment survives, which
    /// is what keeps a location from contributing directory separators to the layout —
    /// the identity and the version are the only things that decide it.
    /// </remarks>
    private static string FileNameOf(string location) =>
        Uri.TryCreate(location, UriKind.Absolute, out var uri)
            ? Path.GetFileName(uri.LocalPath)
            : Path.GetFileName(location);
}
