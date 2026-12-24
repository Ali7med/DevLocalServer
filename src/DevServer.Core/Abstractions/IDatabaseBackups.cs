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
}

/// <param name="Failed">Databases that could not be backed up, and why.</param>
public sealed record BackupRun(int Made, IReadOnlyList<Problem> Failed);
