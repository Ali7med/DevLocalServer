using DevServer.Core.Abstractions;
using DevServer.Core.Results;
using Microsoft.Extensions.Logging;

namespace DevServer.Core.Capabilities;

/// <summary>What the user brings in, takes out and deletes. None of it loses the last copy of anything.</summary>
public sealed partial class DatabaseBackups
{
    /// <inheritdoc />
    public async Task<OperationResult> ImportAsync(
        DatabaseServer server,
        DatabaseImport import,
        IProgress<DatabaseImportProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(server);
        ArgumentNullException.ThrowIfNull(import);

        using var work = _work.Begin(RunningWorkKind.ImportDatabase, import.Database, cancellationToken: cancellationToken);
        cancellationToken = work.Token;

        if (!await EnterAsync(cancellationToken).ConfigureAwait(false))
        {
            return OperationResult.Cancelled();
        }

        try
        {
            return await ImportAsync(server, import, work, progress).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return OperationResult.Cancelled();
        }
        finally
        {
            _one.Release();
        }
    }

    private async Task<OperationResult> ImportAsync(
        DatabaseServer server,
        DatabaseImport import,
        IRunningWorkHandle work,
        IProgress<DatabaseImportProgress>? progress)
    {
        var database = import.Database;
        var isNew = import.Mode == DatabaseImportMode.New;

        if (isNew && !DatabaseName.IsNew(database))
        {
            return OperationResult.Failure(Problem.Error(ProblemCodes.DatabaseNameUnusable, database));
        }

        // Everything that can be known from the file is known before anything is changed.
        var looked = await _databases
            .InspectAsync(server, import.File, new Reading(progress, DatabaseImportStage.Checking), work.Token)
            .ConfigureAwait(false);

        if (looked.Value is not { } content)
        {
            return looked.IsCancelled ? OperationResult.Cancelled() : OperationResult.Failure([.. looked.Problems]);
        }

        if (content.Databases.Count > 1)
        {
            return OperationResult.Failure(Problem.Error(ProblemCodes.DatabaseFileSeveral, string.Join(", ", content.Databases)));
        }

        if (content.Tied.FirstOrDefault(name => !IsSame(name, database)) is { } tied)
        {
            return OperationResult.Failure(Problem.Error(ProblemCodes.DatabaseFileTied, tied));
        }

        var there = await _databases.ListAsync(server, work.Token).ConfigureAwait(false);

        if (there.Value is not { } names)
        {
            return there.IsCancelled ? OperationResult.Cancelled() : OperationResult.Failure([.. there.Problems]);
        }

        if (names.Concat(isNew ? server.Declared.Own : []).Contains(database, StringComparer.OrdinalIgnoreCase) == isNew)
        {
            return OperationResult.Failure(Problem.Error(isNew ? ProblemCodes.DatabaseNameTaken : ProblemCodes.DatabaseGone, database));
        }

        if (!isNew && Twin(names, database) is { } twin)
        {
            return OperationResult.Failure(twin);
        }

        DatabaseBackup? saved = null;

        if (!isNew)
        {
            progress?.Report(new DatabaseImportProgress(DatabaseImportStage.Saving));
            var copied = await MakeWholeAsync(server, database, BackupReason.BeforeImport, work.Token, import.File).ConfigureAwait(false);

            if (copied.Value is null)
            {
                return copied.IsCancelled ? OperationResult.Cancelled() : OperationResult.Failure([.. copied.Problems]);
            }

            saved = copied.Value;

            if (await MayNotCreateAsync(server, work.Token).ConfigureAwait(false) is { } refused)
            {
                return refused;
            }
        }

        if (work.Token.IsCancellationRequested)
        {
            return OperationResult.Cancelled();
        }

        // Should the computer or DevServer end before this does, the next start has to know.
        var mark = new Mark(server.PackageId.Value, server.Version, database, saved?.File);

        // One that was cut off before kept the whole database, and what was saved just now is only what was left of it.
        var isWholeElsewhere = (await MarksAsync().ConfigureAwait(false)).Any(other => other.IsSame(mark) && other.Saved is not null);
        var marked = await MarkAsync(mark).ConfigureAwait(false);

        if (!marked.IsSuccess)
        {
            return marked;
        }

        var made = await MakeReadyAsync(server, import, saved).ConfigureAwait(false);

        if (!made.IsSuccess && isNew)
        {
            // Nothing was made. One of this name that is there all the same is somebody else's.
            if (!isWholeElsewhere)
            {
                await UnmarkAsync(mark).ConfigureAwait(false);
            }

            return made;
        }

        var filled = made.IsSuccess
            ? await _databases
                .ImportAsync(server, database, import.File, new Reading(progress, DatabaseImportStage.Importing), work.Token)
                .ConfigureAwait(false)
            : made;

        if (filled.IsSuccess)
        {
            if (!isWholeElsewhere || import.Mode != DatabaseImportMode.Add)
            {
                await UnmarkAsync(mark).ConfigureAwait(false);
            }

            _log.LogInformation("A file was imported into {Database}, {Mode}", database, import.Mode);

            // What was not kept is told with the success.
            var told = made.Problems.ToList();

            if (content.Databases.FirstOrDefault(name => !IsSame(name, database)) is { } original)
            {
                told.Add(Problem.Warning(ProblemCodes.DatabaseFileFromAnother, original));
            }

            if (content.HasAccounts)
            {
                told.Add(Problem.Warning(ProblemCodes.DatabaseFileAccounts, database));
            }

            return told.Count > 0 ? OperationResult.SuccessWithProblems([.. told]) : OperationResult.Success();
        }

        // Stopped or failed, it is undone to the end.
        work.Commit();
        progress?.Report(new DatabaseImportProgress(DatabaseImportStage.Undoing));
        _log.LogWarning("The import into {Database} did not finish. What was before is put back", database);

        var undone = saved is null
            ? await _databases.RemoveAsync(server, database, CancellationToken.None).ConfigureAwait(false)
            : await FillAsync(server, database, saved.File, exists: true).ConfigureAwait(false);

        if (!undone.IsSuccess)
        {
            // The mark stays: the next start offers the saved copy again, or says that a part was left.
            return OperationResult.Failure(
                [
                    saved is null
                        ? Problem.Error(ProblemCodes.DatabaseImportLeft, database)
                        : Problem.Error(ProblemCodes.DatabaseImportIncomplete, database, saved.File),
                    .. filled.Problems,
                    .. undone.Problems,
                ]);
        }

        if (!isWholeElsewhere)
        {
            await UnmarkAsync(mark).ConfigureAwait(false);
        }

        if (filled.IsCancelled)
        {
            return OperationResult.Cancelled();
        }

        var said = filled.Problems.FirstOrDefault(problem => problem.Code == ProblemCodes.DatabaseCommandFailed)?.Detail;

        return OperationResult.Failure(
            [
                Problem.Error(saved is null ? ProblemCodes.DatabaseImportUndone : ProblemCodes.DatabaseImportPutBack, database, said),
                .. filled.Problems,
            ]);
    }

    /// <summary>
    /// Makes the database as it has to be before the file is read. Not stopped: it takes a moment, and whoever undoes it
    /// has to know what is there.
    /// </summary>
    private async Task<OperationResult> MakeReadyAsync(DatabaseServer server, DatabaseImport import, DatabaseBackup? saved)
    {
        if (import.Mode == DatabaseImportMode.Add)
        {
            return OperationResult.Success();
        }

        if (import.Mode == DatabaseImportMode.Replace)
        {
            var removed = await _databases.RemoveAsync(server, import.Database, CancellationToken.None).ConfigureAwait(false);

            if (!removed.IsSuccess)
            {
                return removed;
            }
        }

        return await _databases
            .MakeLikeAsync(server, import.Database, saved?.File ?? import.File, CancellationToken.None)
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<OperationResult> ExportAsync(
        DatabaseServer server,
        string database,
        string file,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(server);

        using var work = _work.Begin(RunningWorkKind.ExportDatabase, database, cancellationToken: cancellationToken);

        if (!await EnterAsync(work.Token).ConfigureAwait(false))
        {
            return OperationResult.Cancelled();
        }

        try
        {
            return await _databases.SaveAsync(server, database, file, work.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return OperationResult.Cancelled();
        }
        finally
        {
            _one.Release();
        }
    }

    /// <inheritdoc />
    public async Task<OperationResult<DatabaseBackup>> DeleteDatabaseAsync(
        DatabaseServer server,
        string database,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(server);

        using var work = _work.Begin(RunningWorkKind.DeleteDatabase, database, cancellationToken: cancellationToken);

        if (!await EnterAsync(work.Token).ConfigureAwait(false))
        {
            return OperationResult<DatabaseBackup>.Cancelled();
        }

        try
        {
            var there = await _databases.ListAsync(server, work.Token).ConfigureAwait(false);

            if (there.Value is not { } names)
            {
                return there.IsCancelled
                    ? OperationResult<DatabaseBackup>.Cancelled()
                    : OperationResult<DatabaseBackup>.Failure([.. there.Problems]);
            }

            if (!names.Contains(database, StringComparer.OrdinalIgnoreCase))
            {
                return OperationResult<DatabaseBackup>.Failure(Problem.Error(ProblemCodes.DatabaseGone, database));
            }

            if (Twin(names, database) is { } twin)
            {
                return OperationResult<DatabaseBackup>.Failure(twin);
            }

            var saved = await MakeWholeAsync(server, database, BackupReason.BeforeDelete, work.Token).ConfigureAwait(false);

            if (saved.Value is not { } backup)
            {
                return saved.IsCancelled
                    ? saved
                    : OperationResult<DatabaseBackup>.Failure([Problem.Error(ProblemCodes.DatabaseNotDeleted, database), .. saved.Problems]);
            }

            if (!work.Commit())
            {
                return OperationResult<DatabaseBackup>.Cancelled();
            }

            var removed = await _databases.RemoveAsync(server, database, CancellationToken.None).ConfigureAwait(false);

            if (!removed.IsSuccess)
            {
                return OperationResult<DatabaseBackup>.Failure([.. removed.Problems]);
            }

            // One that was only half imported is what the user was told to delete. The next start must not speak of it,
            // when another one may be called the same by then.
            var mark = new Mark(server.PackageId.Value, server.Version, database, Saved: null);

            if ((await MarksAsync().ConfigureAwait(false)).Any(other => other.IsSame(mark) && other.Saved is null))
            {
                await UnmarkAsync(mark).ConfigureAwait(false);
            }

            return OperationResult<DatabaseBackup>.Success(backup);
        }
        catch (OperationCanceledException)
        {
            return OperationResult<DatabaseBackup>.Cancelled();
        }
        finally
        {
            _one.Release();
        }
    }

    /// <summary>A backup that is read again to its end, because what it was made of is about to go.</summary>
    private async Task<OperationResult<DatabaseBackup>> MakeWholeAsync(
        DatabaseServer server,
        string database,
        BackupReason reason,
        CancellationToken cancellationToken,
        string? needed = null)
    {
        var saved = await MakeAsync(server, database, reason, cancellationToken, needed).ConfigureAwait(false);

        return saved.Value is { } backup && !await _files.IsWholeAsync(backup.File, cancellationToken).ConfigureAwait(false)
            ? OperationResult<DatabaseBackup>.Failure(Problem.Error(ProblemCodes.DatabaseFileUnreadable, detail: backup.File))
            : saved;
    }

    private static bool IsSame(string one, string other) => string.Equals(one, other, StringComparison.OrdinalIgnoreCase);

    /// <summary>Tells how far the file is as a part of the whole import.</summary>
    private sealed class Reading(IProgress<DatabaseImportProgress>? progress, DatabaseImportStage stage) : IProgress<DatabaseFileProgress>
    {
        public void Report(DatabaseFileProgress value) => progress?.Report(new DatabaseImportProgress(stage, value.Read, value.Total));
    }
}
