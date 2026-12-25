using DevServer.Core.Abstractions;
using DevServer.Core.Results;

namespace DevServer.Tests.Support;

internal sealed class FakeDatabaseBackups : IDatabaseBackups
{
    public List<DatabaseBackup> Backups { get; } = [];

    public List<string> Operations { get; } = [];

    public Problem? Refusal { get; set; }

    public BackupRun? Due { get; set; }

    public string Folder { get; set; } = @"D:\backups";

    public Task<IReadOnlyList<DatabaseBackup>> ListAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<DatabaseBackup>>([.. Backups.OrderByDescending(backup => backup.TakenAt)]);

    public Task<OperationResult<DatabaseBackup>> BackUpAsync(DatabaseServer server, string database, CancellationToken cancellationToken = default)
    {
        Operations.Add($"back up {database}");

        if (Refusal is not null)
        {
            return Task.FromResult(OperationResult<DatabaseBackup>.Failure(Refusal));
        }

        var backup = new DatabaseBackup
        {
            PackageId = server.PackageId, Version = server.Version, Database = database,
            TakenAt = DateTimeOffset.UnixEpoch.AddYears(60), Reason = BackupReason.Asked, SizeInBytes = 2048, File = "new",
        };
        Backups.Add(backup);

        return Task.FromResult(OperationResult<DatabaseBackup>.Success(backup));
    }

    public Task<OperationResult> RestoreAsync(DatabaseServer server, DatabaseBackup backup, CancellationToken cancellationToken = default) =>
        RestoreProblem is { } problem
            ? Task.FromResult(OperationResult.SuccessWithProblems(problem))
            : Done($"restore {backup.File} into {server.Version}");

    /// <summary>What a restore that succeeds still has to tell.</summary>
    public Problem? RestoreProblem { get; set; }

    public List<UnfinishedRestore> Unfinished { get; } = [];

    public Task<IReadOnlyList<UnfinishedRestore>> UnfinishedAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<UnfinishedRestore>>([.. Unfinished]);

    public Task<OperationResult> PutBackAsync(DatabaseServer server, UnfinishedRestore unfinished, CancellationToken cancellationToken = default) =>
        Done($"put {unfinished.Saved} back into {server.Version}");

    public Task ForgetAsync(UnfinishedRestore unfinished, CancellationToken cancellationToken = default) =>
        Done($"forget {unfinished.Database}");

    public Task<OperationResult> DeleteAsync(DatabaseBackup backup, CancellationToken cancellationToken = default)
    {
        Backups.Remove(backup);
        return Done($"delete {backup.File}");
    }

    /// <summary>What an import that succeeds still has to tell.</summary>
    public Problem? ImportProblem { get; set; }

    /// <summary>Held until a test lets an import go on.</summary>
    public TaskCompletionSource? Importing { get; set; }

    public async Task<OperationResult> ImportAsync(
        DatabaseServer server, DatabaseImport import, IProgress<DatabaseImportProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        var result = await Done($"import {import.File} into {import.Database}, {import.Mode}");

        if (Importing is { } held)
        {
            progress?.Report(new DatabaseImportProgress(DatabaseImportStage.Importing, 1, 4));
            using var stopped = cancellationToken.Register(() => held.TrySetResult());
            await held.Task;
        }

        return cancellationToken.IsCancellationRequested ? OperationResult.Cancelled()
            : result.IsSuccess && ImportProblem is { } told ? OperationResult.SuccessWithProblems(told)
            : result;
    }

    public Task<OperationResult> ExportAsync(DatabaseServer server, string database, string file, CancellationToken cancellationToken = default) =>
        Done($"export {database} to {file}");

    public Task<OperationResult<DatabaseBackup>> DeleteDatabaseAsync(
        DatabaseServer server, string database, CancellationToken cancellationToken = default)
    {
        Operations.Add($"delete the database {database}");

        return Task.FromResult(Refusal is { } refusal
            ? OperationResult<DatabaseBackup>.Failure(refusal)
            : OperationResult<DatabaseBackup>.Success(new DatabaseBackup
            {
                PackageId = server.PackageId, Version = server.Version, Database = database,
                TakenAt = DateTimeOffset.UnixEpoch, Reason = BackupReason.BeforeDelete, SizeInBytes = 1, File = "deleted",
            }));
    }

    public Task<BackupRun?> RunDueAsync(CancellationToken cancellationToken = default) => Task.FromResult(Due);

    private Task<OperationResult> Done(string operation)
    {
        Operations.Add(operation);
        return Task.FromResult(Refusal is null ? OperationResult.Success() : OperationResult.Failure(Refusal));
    }
}
