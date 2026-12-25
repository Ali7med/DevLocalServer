using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Results;
using Microsoft.Extensions.Logging;

namespace DevServer.Infrastructure.Packages;

/// <summary>
/// Deletes an installation from disk, within the boundary CR-14 defines.
/// </summary>
/// <remarks>
/// <para>
/// Every path is checked twice before it is touched: once against the Package's own data
/// directory, and once against the versioned root. Neither check is a formality. The
/// installation record is durable data that survives application updates, so a record
/// written by an older build — or edited by hand — must not be able to direct a delete
/// outside the root it belongs to.
/// </para>
/// <para>
/// The data-directory check runs <em>first</em>, and that order is the design. A
/// declaration may place its data directory inside the versioned root, and in that case
/// the root check would pass and the deletion would take the user's databases with it
/// (`14` §21, CR-14 rule 3). Retention has to win over containment, not the other way
/// round.
/// </para>
/// </remarks>
internal sealed class FileInstallationRemover : IInstallationRemover
{
    private readonly ILogger<FileInstallationRemover> _log;

    public FileInstallationRemover(ILogger<FileInstallationRemover> log)
    {
        _log = log;
    }

    /// <inheritdoc />
    public bool HasRoot(InstallationRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);

        return Directory.Exists(record.InstallRoot);
    }

    public Task<RemovalOutcome> DeleteAsync(
        InstallationRecord record,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(record);

        var root = Terminated(record.InstallRoot);
        var dataDirectory = record.DataDirectory is null ? null : Terminated(record.DataDirectory);

        var deleted = new List<string>();
        var retained = new List<RetainedPath>();
        var problems = new List<Problem>();

        // Deepest first, so a directory is only considered once everything the record put
        // inside it has already gone. Deleting a parent first would take children the
        // record never claimed — including, in the worst case, a data directory the
        // retention check was about to protect.
        var ordered = record.CreatedPaths
            .Select(Path.GetFullPath)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(path => path.Count(c => c == Path.DirectorySeparatorChar))
            .ThenByDescending(path => path, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        foreach (var path in ordered)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (dataDirectory is not null && IsWithin(path, dataDirectory))
            {
                retained.Add(new RetainedPath { Path = path, Reason = RetentionReason.DataDirectory });
                continue;
            }

            if (!IsWithin(path, root))
            {
                _log.LogError(
                    "Installation record for {Package} named {Path}, which is outside its install root",
                    record.PackageId.Value,
                    path);

                retained.Add(new RetainedPath { Path = path, Reason = RetentionReason.OutsideInstallRoot });
                continue;
            }

            Delete(path, record, deleted, retained, problems);
        }

        // A record lists the files an installation wrote and rarely the directories it
        // created on the way. Deleting only what is listed leaves an empty skeleton of
        // folders behind, and a "removed" Package that still has a directory tree on disk
        // is a removal the user can see did not finish.
        PruneEmptyDirectories(root, dataDirectory, record, deleted, problems);

        // The root itself is not in CreatedPaths — it is derived, and it is what removal
        // is actually removing. It goes last, and only if nothing survived inside it.
        FinishRoot(record, root, dataDirectory, deleted, retained, problems);

        _log.LogInformation(
            "Removal of {Package} {Version} deleted {Deleted} paths and retained {Retained}",
            record.PackageId.Value,
            record.Version,
            deleted.Count,
            retained.Count);

        return Task.FromResult(new RemovalOutcome
        {
            Deleted = deleted,
            Retained = retained,
            Problems = problems,
        });
    }

    private void Delete(
        string path,
        InstallationRecord record,
        List<string> deleted,
        List<RetainedPath> retained,
        List<Problem> problems)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
                deleted.Add(path);
                return;
            }

            if (!Directory.Exists(path))
            {
                // Already absent. The postcondition the caller asked for holds, so this
                // is not a problem to report — a removal that failed because something
                // was already gone would be a removal that cannot be retried.
                deleted.Add(path);
                return;
            }

            if (Directory.EnumerateFileSystemEntries(path).Any())
            {
                // Something inside survived — a retained data directory, or a file the
                // user put there. Recursing would delete it, which is the one thing this
                // whole class exists to prevent.
                retained.Add(new RetainedPath { Path = path, Reason = RetentionReason.NotEmpty });
                return;
            }

            DeleteEmpty(path);
            deleted.Add(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A locked file is an environment condition, not a defect, so it travels as a
            // reported problem (§17.2 class 1). The removal continues: stopping here would
            // leave more behind than carrying on does, and the report names all of it.
            _log.LogWarning(ex, "Could not delete {Path} while removing {Package}", path, record.PackageId.Value);

            problems.Add(Problem.Error(
                ProblemCodes.RemovalPathNotDeleted,
                record.PackageId.Value,
                $"{path}: {ex.GetType().Name}"));
        }
    }

    /// <summary>
    /// Deletes directories under the root that are empty once the recorded paths are gone.
    /// </summary>
    /// <remarks>
    /// Only ever empty ones, and only ever under the root. That is what makes this safe to
    /// do without a record entry authorizing it: an empty directory holds nothing that
    /// could be lost, so pruning it cannot destroy anything, while leaving it behind
    /// visibly contradicts the report the user was given.
    /// </remarks>
    private void PruneEmptyDirectories(
        string root,
        string? dataDirectory,
        InstallationRecord record,
        List<string> deleted,
        List<Problem> problems)
    {
        var directory = root.TrimEnd(Path.DirectorySeparatorChar);

        if (!Directory.Exists(directory))
        {
            return;
        }

        // Not into a link: what it leads to is somebody else's.
        var candidates = Directory
            .EnumerateDirectories(directory, "*", new EnumerationOptions
            {
                RecurseSubdirectories = true,
                IgnoreInaccessible = false,
                AttributesToSkip = FileAttributes.ReparsePoint,
            })
            .OrderByDescending(path => path.Count(c => c == Path.DirectorySeparatorChar))
            .ToArray();

        foreach (var candidate in candidates)
        {
            // The data directory is protected even when it is empty. A server that has
            // been installed and never started has an empty data directory, and removing
            // it would silently change what a reinstall inherits.
            if (dataDirectory is not null && IsWithin(candidate, dataDirectory))
            {
                continue;
            }

            try
            {
                if (Directory.Exists(candidate) && !Directory.EnumerateFileSystemEntries(candidate).Any())
                {
                    Directory.Delete(candidate);
                    deleted.Add(candidate);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _log.LogWarning(ex, "Could not prune {Path} while removing {Package}", candidate, record.PackageId.Value);

                problems.Add(Problem.Error(
                    ProblemCodes.RemovalPathNotDeleted,
                    record.PackageId.Value,
                    $"{candidate}: {ex.GetType().Name}"));
            }
        }
    }

    /// <summary>
    /// Deletes the versioned root itself, skipping anything the data directory protects.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Recursive, and it has to be.</b> An installation record lists the paths an
    /// installation is known to have created, and for an archive that is not every file:
    /// an extraction writes hundreds of them and recording each one would put hundreds of
    /// rows in the operational store to describe something already derivable. Deleting only
    /// what is listed would leave the root full, so the root would never be removed and
    /// every archive-shaped Package would be unremovable — which is most of them.
    /// </para>
    /// <para>
    /// CR-14 says removal deletes exactly one versioned root, and this is that sentence in
    /// code. The root is safe to delete wholesale precisely because it is <em>derived</em>
    /// from identity and version rather than chosen: nothing else can be inside it, because
    /// nothing else was ever given the path.
    /// </para>
    /// <para>
    /// It is a hand-written walk rather than <c>Directory.Delete(root, recursive: true)</c>
    /// because that call cannot skip a subtree, and the one subtree that must survive is
    /// the user's data directory when a declaration placed it inside the root
    /// (CR-14 rule 3). A recursive delete that cannot make an exception is a recursive
    /// delete that takes the databases.
    /// </para>
    /// </remarks>
    private void FinishRoot(
        InstallationRecord record,
        string root,
        string? dataDirectory,
        List<string> deleted,
        List<RetainedPath> retained,
        List<Problem> problems)
    {
        var directory = root.TrimEnd(Path.DirectorySeparatorChar);

        if (!Directory.Exists(directory))
        {
            return;
        }

        DeleteTree(directory, record, root, dataDirectory, deleted, retained, problems);
    }

    /// <summary>
    /// Deletes one directory and everything under it, except what is protected.
    /// </summary>
    /// <remarks>
    /// Children first, so a directory is only removed once what survives inside it is
    /// known. Returns without deleting the directory when anything survived — the parent
    /// then survives too, all the way up, which is how a retained data directory keeps the
    /// root alive without any special case for the root.
    /// </remarks>
    private void DeleteTree(
        string directory,
        InstallationRecord record,
        string root,
        string? dataDirectory,
        List<string> deleted,
        List<RetainedPath> retained,
        List<Problem> problems)
    {
        if (dataDirectory is not null && IsWithin(directory, dataDirectory))
        {
            retained.Add(new RetainedPath { Path = directory, Reason = RetentionReason.DataDirectory });
            return;
        }

        // Defence in depth. The root is derived, so this cannot fail — which is exactly
        // why it is checked: a recursive delete that trusts its argument is one refactor
        // away from being handed something else.
        if (!IsWithin(directory, root))
        {
            retained.Add(new RetainedPath { Path = directory, Reason = RetentionReason.OutsideInstallRoot });
            return;
        }

        var survivors = 0;

        try
        {
            // A link to a folder goes, and what is in that folder stays. A tool for packages links the
            // folder of a program the user is writing into the installation it belongs to.
            if (File.GetAttributes(directory).HasFlag(FileAttributes.ReparsePoint))
            {
                Directory.Delete(directory);
                deleted.Add(directory);
                return;
            }

            foreach (var file in Directory.EnumerateFiles(directory))
            {
                if (dataDirectory is not null && IsWithin(file, dataDirectory))
                {
                    retained.Add(new RetainedPath { Path = file, Reason = RetentionReason.DataDirectory });
                    survivors++;
                    continue;
                }

                try
                {
                    File.Delete(file);
                    deleted.Add(file);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    _log.LogWarning(ex, "Could not delete {Path} while removing {Package}", file, record.PackageId.Value);

                    problems.Add(Problem.Error(
                        ProblemCodes.RemovalPathNotDeleted,
                        record.PackageId.Value,
                        $"{file}: {ex.GetType().Name}"));

                    survivors++;
                }
            }

            foreach (var child in Directory.EnumerateDirectories(directory).ToArray())
            {
                var before = retained.Count + problems.Count;

                DeleteTree(child, record, root, dataDirectory, deleted, retained, problems);

                if (retained.Count + problems.Count > before || Directory.Exists(child))
                {
                    survivors++;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.LogWarning(ex, "Could not read {Path} while removing {Package}", directory, record.PackageId.Value);

            problems.Add(Problem.Error(
                ProblemCodes.RemovalPathNotDeleted,
                record.PackageId.Value,
                $"{directory}: {ex.GetType().Name}"));
            return;
        }

        if (survivors > 0)
        {
            retained.Add(new RetainedPath { Path = directory, Reason = RetentionReason.NotEmpty });
            return;
        }

        try
        {
            DeleteEmpty(directory);
            deleted.Add(directory);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.LogWarning(ex, "Could not delete {Path} while removing {Package}", directory, record.PackageId.Value);

            problems.Add(Problem.Error(
                ProblemCodes.RemovalPathNotDeleted,
                record.PackageId.Value,
                $"{directory}: {ex.GetType().Name}"));
        }
    }

    /// <summary>
    /// Deletes an empty folder. A server that was stopped just before works in its own folder, and
    /// Windows holds that for a moment after it ends.
    /// </summary>
    private static void DeleteEmpty(string directory)
    {
        const int MostTries = 10;

        for (var tries = 1; ; tries++)
        {
            try
            {
                Directory.Delete(directory);
                return;
            }
            catch (IOException) when (tries < MostTries)
            {
                Thread.Sleep(200);
            }
        }
    }

    /// <summary>
    /// True when <paramref name="candidate"/> is <paramref name="terminatedRoot"/> or sits
    /// beneath it.
    /// </summary>
    /// <remarks>
    /// The root carries a trailing separator so that a sibling directory whose name merely
    /// starts with the same text — <c>php-8.3</c> against <c>php-8</c> — does not read as
    /// contained. Without it this check would authorize deleting the neighbouring version,
    /// which is precisely the isolation guarantee `03` asks for.
    /// </remarks>
    private static bool IsWithin(string candidate, string terminatedRoot) =>
        string.Equals(
            candidate,
            terminatedRoot.TrimEnd(Path.DirectorySeparatorChar),
            StringComparison.OrdinalIgnoreCase) ||
        candidate.StartsWith(terminatedRoot, StringComparison.OrdinalIgnoreCase);

    private static string Terminated(string path) =>
        Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
}
