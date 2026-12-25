using DevServer.Core.Domain;
using DevServer.Core.Results;

namespace DevServer.Core.Abstractions;

/// <summary>The files that hold the backups (CR-66).</summary>
public interface IDatabaseBackupFiles
{
    /// <summary>Every backup in the folder. Other files in it are left out.</summary>
    Task<IReadOnlyList<DatabaseBackup>> ListAsync(string folder, CancellationToken cancellationToken = default);

    /// <summary>The path for a new one. Nothing is made.</summary>
    string PathFor(
        string folder,
        PackageId package,
        string version,
        string database,
        DateTimeOffset takenAt,
        BackupReason reason,
        string extension = "sql");

    /// <summary>Its description once it is there.</summary>
    DatabaseBackup? Describe(string folder, string file);

    /// <summary>Reads all of it, so that a damaged one is found before anything is replaced.</summary>
    Task<bool> IsWholeAsync(string file, CancellationToken cancellationToken = default);

    OperationResult Delete(string file);
}
