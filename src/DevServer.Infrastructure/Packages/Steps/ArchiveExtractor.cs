using System.Formats.Tar;
using System.IO.Compression;
using DevServer.Core.Results;
using Microsoft.Extensions.Logging;

namespace DevServer.Infrastructure.Packages.Steps;

/// <summary>
/// Expands an archive into a root, refusing any entry that would land outside it.
/// </summary>
/// <remarks>
/// <para>
/// An archive entry's name is attacker-controlled data, not a file name. Nothing in the
/// zip format stops an entry from being called <c>..\..\..\Startup\payload.exe</c>, and
/// the framework's own <c>ExtractToDirectory</c> is the only reason that is not a routine
/// remote code execution — this class exists because DevServer extracts entry by entry,
/// with a strip level applied, and so cannot use it. Every entry is therefore resolved
/// and confirmed inside the root <em>before</em> it is opened for writing (`14` §12.5,
/// C37, and §3.5 rule 4's zip-slip case by name).
/// </para>
/// <para>
/// The check is made three ways because the three escapes are unrelated. A <c>..</c>
/// segment climbs out textually. A rooted name — <c>C:\\</c>, a UNC share, a leading
/// separator — escapes through <c>Path.Combine</c> discarding its first argument. A
/// symlink or junction entry escapes without any suspicious text at all, by making the
/// destination itself a door to somewhere else. Defeating two of the three is defeating
/// none.
/// </para>
/// <para>
/// The first refusal aborts the extraction. Carrying on would finish writing an archive
/// already known to be hostile or corrupt, and the payload of the entries after the bad
/// one is no more trustworthy than the bad one. What is already on disk is left for the
/// restore point to undo (CR-23); deleting it here would be this layer deciding how to
/// recover, which belongs to the workflow (§5.7).
/// </para>
/// </remarks>
internal static class ArchiveExtractor
{
    /// <summary>High half of the external attributes holds the Unix mode.</summary>
    private const int UnixModeShift = 16;

    /// <summary>Unix <c>S_IFMT</c>: the file-type field of a mode.</summary>
    private const int UnixFileTypeMask = 0xF000;

    /// <summary>Unix <c>S_IFLNK</c>: the file type of a symbolic link.</summary>
    private const int UnixSymbolicLink = 0xA000;

    /// <summary>Windows <c>FILE_ATTRIBUTE_REPARSE_POINT</c>: a junction or link.</summary>
    private const int WindowsReparsePoint = 0x400;

    /// <summary>
    /// Extracts every entry of <paramref name="archivePath"/> into <paramref name="root"/>.
    /// </summary>
    /// <param name="archivePath">The retrieved, already verified archive.</param>
    /// <param name="root">The only directory this extraction may write into.</param>
    /// <param name="strip">Leading path components to drop from each entry.</param>
    /// <param name="label">The step label, for the reported problem's component.</param>
    /// <param name="log">Where refusals are recorded for diagnosis.</param>
    /// <param name="cancellationToken">Stops between entries.</param>
    /// <param name="hasWritten">Whether any file was written, or may have been written in part.</param>
    /// <returns>Null when every entry was written; the first refusal otherwise.</returns>
    internal static Problem? Extract(
        string archivePath,
        string root,
        int strip,
        string label,
        ILogger log,
        CancellationToken cancellationToken,
        out bool hasWritten,
        IReadOnlyCollection<string>? skip = null)
    {
        hasWritten = false;
        string destinationRoot;
        string terminatedRoot;

        try
        {
            destinationRoot = Path.GetFullPath(root);
            terminatedRoot = PathContainment.Terminate(destinationRoot);
        }
        catch (Exception ex) when (ex is ArgumentException or PathTooLongException or NotSupportedException)
        {
            return Problem.Error(ProblemCodes.StepParameterInvalid, label, $"root: {ex.GetType().Name}");
        }

        try
        {
            Directory.CreateDirectory(destinationRoot);

            var written = 0;

            foreach (var entry in EntriesOf(archivePath))
            {
                cancellationToken.ThrowIfCancellationRequested();

                var refusal = ExtractEntry(entry, destinationRoot, terminatedRoot, strip, skip ?? [], label, log, ref hasWritten);

                if (refusal is not null)
                {
                    return refusal;
                }

                written++;
            }

            log.LogInformation("Extracted {Count} entries into {Root} for step {Step}", written, destinationRoot, label);
            return null;
        }
        catch (Exception ex) when (ex is InvalidDataException or EndOfStreamException)
        {
            // Not an archive, or a truncated one. The artifact passed integrity
            // verification before this step ran (§12.5), so reaching here means the file
            // is intact and still not what the declaration said it was.
            log.LogError(ex, "Archive {Archive} is not readable for step {Step}", archivePath, label);
            return Problem.Error(ProblemCodes.StepArchiveUnreadable, label, $"{archivePath}: {ex.GetType().Name}");
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            log.LogError(ex, "Archive {Archive} is absent for step {Step}", archivePath, label);
            return Problem.Error(ProblemCodes.StepArchiveUnreadable, label, $"{archivePath}: {ex.GetType().Name}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A locked or unwritable destination is an environment condition, reported as
            // data so the pipeline can say how far it got (§17.2 class 1, Rule 13).
            log.LogError(ex, "Extraction into {Root} failed for step {Step}", destinationRoot, label);
            return Problem.Error(ProblemCodes.StepExtractFailed, label, $"{destinationRoot}: {ex.GetType().Name}");
        }
    }

    /// <summary>Whether writing failed because the file is in use or may not be written, which leaves it as it was.</summary>
    internal static bool WasNotOpened(Exception ex)
    {
        const int sharingViolation = 32;
        const int lockViolation = 33;

        return ex is UnauthorizedAccessException || (ex is IOException && (ex.HResult & 0xFFFF) is sharingViolation or lockViolation);
    }

    /// <summary>One entry of an archive of either kind, written by <paramref name="WriteTo"/> while it is the current one.</summary>
    private sealed record Entry(string FullName, bool IsDirectory, bool IsLink, Action<string> WriteTo);

    /// <summary>A zip, or a tar packed with gzip (CR-80), told apart by what the file begins with.</summary>
    private static IEnumerable<Entry> EntriesOf(string archivePath)
    {
        using var file = File.OpenRead(archivePath);

        if (file.ReadByte() == 0x1F && file.ReadByte() == 0x8B)
        {
            file.Position = 0;
            using var unpacked = new GZipStream(file, CompressionMode.Decompress);
            using var tar = new TarReader(unpacked);

            while (tar.GetNextEntry() is { } entry)
            {
                // Which paths follow is said for every file at once, and is no file itself.
                if (entry.EntryType is TarEntryType.GlobalExtendedAttributes)
                {
                    continue;
                }

                // Only what is plainly a file or a folder. Links, devices and the rest are refused alike.
                var isFile = entry.EntryType is TarEntryType.RegularFile or TarEntryType.V7RegularFile or TarEntryType.ContiguousFile;

                yield return new Entry(
                    entry.Name, entry.EntryType is TarEntryType.Directory, !isFile && entry.EntryType is not TarEntryType.Directory,
                    destination => entry.ExtractToFile(destination, overwrite: true));
            }

            yield break;
        }

        file.Position = 0;
        using var zip = new ZipArchive(file, ZipArchiveMode.Read);

        foreach (var entry in zip.Entries)
        {
            yield return new Entry(entry.FullName, IsDirectory(entry), IsLink(entry), destination => entry.ExtractToFile(destination, overwrite: true));
        }
    }

    /// <summary>
    /// Writes one entry, or refuses it.
    /// </summary>
    /// <param name="entry">The archive entry.</param>
    /// <param name="destinationRoot">The absolute extraction root.</param>
    /// <param name="terminatedRoot">The same root, terminated for prefix tests.</param>
    /// <param name="strip">Leading path components to drop.</param>
    /// <param name="label">The step label.</param>
    /// <param name="log">Where refusals are recorded.</param>
    /// <returns>Null when written or deliberately skipped; a problem when refused.</returns>
    private static Problem? ExtractEntry(
        Entry entry,
        string destinationRoot,
        string terminatedRoot,
        int strip,
        IReadOnlyCollection<string> skip,
        string label,
        ILogger log,
        ref bool hasWritten)
    {
        if (entry.IsLink)
        {
            // Refused rather than followed. A link entry is the one escape that needs no
            // suspicious characters in its name: extracting it plants a door in the root,
            // and every later entry written through that door lands wherever it points.
            return Refuse(entry.FullName, "the entry is a link", label, log);
        }

        if (NameEscapes(entry.FullName))
        {
            // Refused on the text, before any resolution, mirroring the validator's
            // treatment of declared paths. An archive containing a `..` segment or a
            // rooted name has already told us what it is; there is no benign reading of it
            // that is worth the risk of a resolution step getting the arithmetic wrong.
            return Refuse(entry.FullName, "the name climbs out of the root or is rooted", label, log);
        }

        var relative = StripLeading(entry.FullName, strip);

        if (relative is null)
        {
            // The entry lies entirely inside the stripped prefix — it is the wrapper
            // directory the strip level exists to remove. Nothing to write.
            return null;
        }

        if (skip.Any(folder => IsUnder(relative, folder)))
        {
            return null;
        }

        if (!PathContainment.TryResolveWithin(destinationRoot, relative, out var destination))
        {
            return Refuse(entry.FullName, "the resolved path is outside the root", label, log);
        }

        if (entry.IsDirectory)
        {
            Directory.CreateDirectory(destination);
            return null;
        }

        var parent = Path.GetDirectoryName(destination);

        if (string.IsNullOrEmpty(parent))
        {
            return Refuse(entry.FullName, "the resolved path has no parent directory", label, log);
        }

        Directory.CreateDirectory(parent);

        if (!PathContainment.StaysWithinAfterLinkResolution(parent, terminatedRoot))
        {
            return Refuse(entry.FullName, "the destination directory resolves outside the root", label, log);
        }

        // Overwriting is correct here and only here: update and repair re-extract over an
        // existing installation on purpose (`17` §4.1), and a step that refused to
        // overwrite would make repair a no-op that reports success.
        var before = hasWritten;
        hasWritten = true;

        try
        {
            entry.WriteTo(destination);
        }
        catch (Exception ex) when (WasNotOpened(ex))
        {
            // It was never opened, so it is as it was. Whatever else fails may leave half a file.
            hasWritten = before;
            throw;
        }

        return null;
    }

    /// <summary>Records a refusal and turns it into the reported problem.</summary>
    /// <param name="entryName">The offending entry name, for the log and the detail.</param>
    /// <param name="reason">Why it was refused.</param>
    /// <param name="label">The step label.</param>
    /// <param name="log">Where the refusal is recorded.</param>
    /// <returns>The problem to report.</returns>
    private static Problem Refuse(string entryName, string reason, string label, ILogger log)
    {
        log.LogError(
            "Refused archive entry {Entry} in step {Step}: {Reason}",
            entryName,
            label,
            reason);

        return Problem.Error(
            ProblemCodes.StepArchiveEntryEscapesRoot,
            label,
            $"{entryName}: {reason}");
    }

    /// <summary>True when the entry's name cannot be a contained relative path.</summary>
    /// <param name="entryName">The entry name as the archive stores it.</param>
    /// <returns>Whether the name must be refused on its text alone.</returns>
    private static bool NameEscapes(string entryName)
    {
        if (string.IsNullOrWhiteSpace(entryName))
        {
            return true;
        }

        // Rooted in any of its three forms: a drive qualifier, a UNC share, or a leading
        // separator. Each one makes Path.Combine discard the root it was given.
        if (entryName.Length > 1 && entryName[1] == ':')
        {
            return true;
        }

        if (entryName.StartsWith('/') || entryName.StartsWith('\\'))
        {
            return true;
        }

        var segments = entryName.Split('/', '\\');

        return Array.Exists(segments, segment => string.Equals(segment, "..", StringComparison.Ordinal));
    }

    /// <summary>Whether an entry is a folder the declaration leaves out, or lies inside one.</summary>
    private static bool IsUnder(string relative, string folder)
    {
        var top = folder.Replace('/', Path.DirectorySeparatorChar);

        return relative.Equals(top, StringComparison.OrdinalIgnoreCase) ||
            relative.StartsWith(top + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>True when the entry denotes a symbolic link, junction or reparse point.</summary>
    /// <param name="entry">The archive entry.</param>
    /// <returns>Whether the entry must be refused as a link.</returns>
    private static bool IsLink(ZipArchiveEntry entry)
    {
        var attributes = entry.ExternalAttributes;

        // A zip written on Unix carries its mode in the high half; one written on Windows
        // leaves that half zero and puts FILE_ATTRIBUTE_* in the low half. Both are
        // checked because an archive can be built anywhere and still be extracted here.
        if (((attributes >> UnixModeShift) & UnixFileTypeMask) == UnixSymbolicLink)
        {
            return true;
        }

        return (attributes & WindowsReparsePoint) != 0;
    }

    /// <summary>True when the entry is a directory rather than a file.</summary>
    /// <param name="entry">The archive entry.</param>
    /// <returns>Whether the entry only needs a directory created.</returns>
    private static bool IsDirectory(ZipArchiveEntry entry) =>
        entry.FullName.EndsWith('/') ||
        entry.FullName.EndsWith('\\') ||
        entry.Name.Length == 0;

    /// <summary>
    /// Drops <paramref name="strip"/> leading components from an entry name.
    /// </summary>
    /// <remarks>
    /// This is what lets a declaration name a wrapper directory away: the PHP archive
    /// unpacks straight into its root (<c>strip: 0</c>) while the MariaDB one arrives
    /// inside <c>mariadb-11.4.4-winx64/</c> and needs <c>strip: 1</c>. Without it, every
    /// resolved path in the declaration would have to spell a version-specific directory
    /// name that changes with every release.
    /// </remarks>
    /// <param name="entryName">The entry name as the archive stores it.</param>
    /// <param name="strip">How many leading components to drop.</param>
    /// <returns>The remaining relative path, or null when nothing remains.</returns>
    private static string? StripLeading(string entryName, int strip)
    {
        var segments = entryName.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);

        if (segments.Length <= strip)
        {
            return null;
        }

        return string.Join(Path.DirectorySeparatorChar, segments, strip, segments.Length - strip);
    }
}
