using DevServer.Core.Domain;
using DevServer.Core.Results;

namespace DevServer.Core.Abstractions;

/// <summary>Copies of the user's databases, made on request and on a schedule (CR-66).</summary>
public interface IDatabaseBackups
{
    /// <summary>Where they are kept.</summary>
    string Folder { get; }

    /// <summary>Every backup there is, newest first.</summary>
    Task<IReadOnlyList<DatabaseBackup>> ListAsync(CancellationToken cancellationToken = default);

    /// <summary>Makes one now. The server has to run.</summary>
    Task<OperationResult<DatabaseBackup>> BackUpAsync(
        DatabaseServer server,
        string database,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Replaces a database with what a backup holds. What is there now is backed up first, and put
    /// back when the backup cannot be read into the server.
    /// </summary>
    Task<OperationResult> RestoreAsync(
        DatabaseServer server,
        DatabaseBackup backup,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// The restores that began and never ended, because the computer or DevServer was ended first, or that could be
    /// neither finished nor undone. Each of these databases may hold only a part of its data.
    /// </summary>
    Task<IReadOnlyList<UnfinishedRestore>> UnfinishedAsync(CancellationToken cancellationToken = default);

    /// <summary>Puts back the copy that was made before one of them began.</summary>
    Task<OperationResult> PutBackAsync(
        DatabaseServer server,
        UnfinishedRestore unfinished,
        CancellationToken cancellationToken = default);

    /// <summary>The user knows of it and leaves the database as it is. The copy stays among the backups.</summary>
    Task ForgetAsync(UnfinishedRestore unfinished, CancellationToken cancellationToken = default);

    Task<OperationResult> DeleteAsync(DatabaseBackup backup, CancellationToken cancellationToken = default);

    /// <summary>
    /// Reads a file from elsewhere into a database. The file is read to its end first. A database that is there is saved
    /// first. When it fails or is stopped, a new one is taken away again and any other is put back as it was.
    /// </summary>
    Task<OperationResult> ImportAsync(
        DatabaseServer server,
        DatabaseImport import,
        IProgress<DatabaseImportProgress>? progress = null,
        CancellationToken cancellationToken = default);

    /// <summary>Writes a database to a file of the user's, compressed when its name ends with <c>.gz</c>.</summary>
    Task<OperationResult> ExportAsync(DatabaseServer server, string database, string file, CancellationToken cancellationToken = default);

    /// <summary>Saves a database, reads the backup to its end, and only then deletes the database.</summary>
    /// <returns>The backup.</returns>
    Task<OperationResult<DatabaseBackup>> DeleteDatabaseAsync(
        DatabaseServer server, string database, CancellationToken cancellationToken = default);

    /// <summary>
    /// Makes the scheduled backups that are due, of the servers that are running, and deletes the
    /// scheduled ones that are too many. Returns null when nothing was due.
    /// </summary>
    Task<BackupRun?> RunDueAsync(CancellationToken cancellationToken = default);
}

/// <summary>One backup.</summary>
public sealed record DatabaseBackup
{
    public required PackageId PackageId { get; init; }

    /// <summary>The server it was made from. Another version of the same product can read it.</summary>
    public required string Version { get; init; }

    public required string Database { get; init; }

    public required DateTimeOffset TakenAt { get; init; }

    public required BackupReason Reason { get; init; }

    public required long SizeInBytes { get; init; }

    public required string File { get; init; }
}

/// <param name="Saved">The copy of what was there before, or null when there was no such database.</param>
public sealed record UnfinishedRestore(PackageId PackageId, string Version, string Database, string? Saved);

public enum BackupReason
{
    /// <summary>The user asked for it. Kept until the user deletes it.</summary>
    Asked = 0,

    /// <summary>On the schedule. The oldest go when there are more than the user wants.</summary>
    Scheduled = 1,

    /// <summary>What a restore replaced.</summary>
    BeforeRestore = 2,

    /// <summary>What was there before a file was imported.</summary>
    BeforeImport = 3,

    /// <summary>What was in a database that was deleted. Kept until the user deletes it: there is no other copy.</summary>
    BeforeDelete = 4,

    /// <summary>What was read out of damaged files. Kept until the user deletes it.</summary>
    Rescued = 5,
}

/// <param name="File">Made elsewhere: plain text, compressed, or a zip with one of them.</param>
/// <param name="Database">Where it goes.</param>
public sealed record DatabaseImport(string File, string Database, DatabaseImportMode Mode);

public enum DatabaseImportMode
{
    /// <summary>Into a new database. Refused when there is one of this name.</summary>
    New = 0,

    /// <summary>In place of everything that is in the database.</summary>
    Replace = 1,

    /// <summary>To what is in the database.</summary>
    Add = 2,
}

/// <param name="Read">How much of the file has been read, in bytes. Zero where the file is not what is waited for.</param>
public readonly record struct DatabaseImportProgress(DatabaseImportStage Stage, long Read = 0, long Total = 0);

public enum DatabaseImportStage
{
    /// <summary>The file is read to its end, and nothing is changed yet.</summary>
    Checking,

    /// <summary>What is there now is backed up.</summary>
    Saving,

    Importing,

    /// <summary>It failed or was stopped, and what was before is put back.</summary>
    Undoing,
}

/// <param name="Failed">Databases that could not be backed up, and why.</param>
public sealed record BackupRun(int Made, IReadOnlyList<Problem> Failed);
