using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Results;
using Microsoft.Extensions.Logging;

namespace DevServer.Infrastructure.Databases;

/// <summary>
/// Backups as <c>package version\database\2026-12-23 140509Z scheduled.sql.gz</c>. The path says
/// everything about one, so a folder copied to another computer is complete.
/// </summary>
internal sealed class DatabaseBackupFiles : IDatabaseBackupFiles
{
    private const string Packed = ".gz";

    private const string TimeFormat = "yyyy-MM-dd HHmmss'Z'";

    private readonly ILogger<DatabaseBackupFiles> _log;

    public DatabaseBackupFiles(ILogger<DatabaseBackupFiles> log)
    {
        _log = log;
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<DatabaseBackup>> ListAsync(string folder, CancellationToken cancellationToken = default) =>
        Task.Run<IReadOnlyList<DatabaseBackup>>(() =>
        {
            try
            {
                return Directory.Exists(folder)
                    ? [.. Directory.EnumerateFiles(folder, "*" + Packed, new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 2 })
                        .Select(file => Describe(folder, file)).OfType<DatabaseBackup>()]
                    : [];
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _log.LogWarning(ex, "The backups in {Folder} could not be listed", folder);
                return [];
            }
        }, cancellationToken);

    /// <inheritdoc />
    public string PathFor(
        string folder,
        PackageId package,
        string version,
        string database,
        DateTimeOffset takenAt,
        BackupReason reason,
        string extension = "sql")
    {
        var suffix = $".{extension}{Packed}";
        var name = string.Create(
            CultureInfo.InvariantCulture,
            $"{takenAt.UtcDateTime.ToString(TimeFormat, CultureInfo.InvariantCulture)} {WordOf(reason)}");
        var place = Path.Combine(folder, $"{package.Value} {version}", database);
        var path = Path.Combine(place, name + suffix);

        // Two in the same second keep apart.
        for (var number = 2; File.Exists(path); number++)
        {
            path = Path.Combine(place, string.Create(CultureInfo.InvariantCulture, $"{name} {number}{suffix}"));
        }

        return path;
    }

    /// <inheritdoc />
    public DatabaseBackup? Describe(string folder, string file)
    {
        try
        {
            var parts = Path.GetRelativePath(folder, file).Split(Path.DirectorySeparatorChar);
            var server = parts[0].Split(' ', 2);

            if (parts.Length != 3 || server.Length != 2 || !PackageId.TryCreate(server[0], out var package))
            {
                return null;
            }

            var words = Path.GetFileNameWithoutExtension(parts[2][..^Packed.Length]).Split(' ');

            if (words.Length < 3 ||
                !DateTime.TryParseExact(
                    $"{words[0]} {words[1]}", TimeFormat, CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var takenAt) ||
                ReasonOf(words[2]) is not { } reason)
            {
                return null;
            }

            return new DatabaseBackup
            {
                PackageId = package.Value,
                Version = server[1],
                Database = parts[1],
                TakenAt = new DateTimeOffset(takenAt, TimeSpan.Zero),
                Reason = reason,
                SizeInBytes = new FileInfo(file).Length,
                File = file,
            };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <inheritdoc />
    public Task<bool> IsWholeAsync(string file, CancellationToken cancellationToken = default) => Task.Run(async () =>
    {
        try
        {
            await using var stored = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);

            if (stored.Length < 18)
            {
                return false;
            }

            // The last four bytes are the length of the text. A file that was cut short unpacks
            // without a complaint up to where it ends.
            var end = new byte[4];
            stored.Seek(-end.Length, SeekOrigin.End);
            await stored.ReadExactlyAsync(end, cancellationToken).ConfigureAwait(false);
            stored.Position = 0;

            await using var text = new GZipStream(stored, CompressionMode.Decompress);
            var buffer = new byte[81920];
            var length = (uint)await text.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false, cancellationToken).ConfigureAwait(false);

            // A file with nothing but our own note in it holds no database.
            var hasContent = length > DatabaseFileNote.LengthIn(buffer.AsSpan(0, (int)length));

            while (await text.ReadAsync(buffer, cancellationToken).ConfigureAwait(false) is > 0 and var count)
            {
                length += (uint)count;
            }

            return hasContent && length == BinaryPrimitives.ReadUInt32LittleEndian(end);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            _log.LogWarning(ex, "The backup {File} could not be read", file);
            return false;
        }
    }, cancellationToken);

    /// <inheritdoc />
    public OperationResult Delete(string file)
    {
        try
        {
            File.Delete(file);
            return OperationResult.Success();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.LogWarning(ex, "The backup {File} could not be deleted", file);
            return OperationResult.Failure(Problem.Error(ProblemCodes.DatabaseBackupNotDeleted, detail: file));
        }
    }

    private static string WordOf(BackupReason reason) => reason switch
    {
        BackupReason.Scheduled => "scheduled",
        BackupReason.BeforeRestore => "replaced",
        BackupReason.BeforeImport => "imported",
        BackupReason.BeforeDelete => "deleted",
        BackupReason.Rescued => "rescued",
        _ => "asked",
    };

    private static BackupReason? ReasonOf(string word) => word switch
    {
        "scheduled" => BackupReason.Scheduled,
        "replaced" => BackupReason.BeforeRestore,
        "imported" => BackupReason.BeforeImport,
        "deleted" => BackupReason.BeforeDelete,
        "rescued" => BackupReason.Rescued,
        "asked" => BackupReason.Asked,
        _ => null,
    };
}
