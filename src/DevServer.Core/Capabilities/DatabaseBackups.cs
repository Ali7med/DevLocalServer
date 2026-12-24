using DevServer.Core.Abstractions;
using DevServer.Core.Configuration;
using DevServer.Core.Domain;
using DevServer.Core.Results;
using Microsoft.Extensions.Logging;

namespace DevServer.Core.Capabilities;

/// <summary>Makes, restores and thins out the backups of the user's databases (CR-66).</summary>
public sealed class DatabaseBackups : IDatabaseBackups, IDisposable
{
    private const string FolderName = "backups";

    /// <summary>Which restores have begun and are not finished. Read at the next start, when they were cut off.</summary>
    private const string MarksName = "unfinished-restores.json";

    /// <summary>What a restore replaced is kept a few times over, in case the first restore was the mistake.</summary>
    private const int KeptBeforeRestore = 5;

    /// <summary>One that failed is not tried again at every look, or its error would fill the log.</summary>
    private static readonly TimeSpan RetryAfter = TimeSpan.FromHours(1);

    private readonly IDatabases _databases;
    private readonly IDatabaseBackupFiles _files;
    private readonly IApplicationSettingsService _settings;
    private readonly IAppPaths _paths;
    private readonly IClock _clock;
    private readonly ILogger<DatabaseBackups> _log;
    private readonly IJsonFileStore _marks;
    private readonly IRunningWork _work;

    // One at a time. A scheduled backup must not read a database that is being replaced.
    private readonly SemaphoreSlim _one = new(1, 1);
    private readonly Dictionary<string, DateTimeOffset> _failedAt = new(StringComparer.Ordinal);

    public DatabaseBackups(
        IDatabases databases,
        IDatabaseBackupFiles files,
        IApplicationSettingsService settings,
        IAppPaths paths,
        IClock clock,
        ILogger<DatabaseBackups> log,
        IJsonFileStore marks,
        IRunningWork? work = null)
    {
        _databases = databases;
        _files = files;
        _settings = settings;
        _paths = paths;
        _clock = clock;
        _log = log;
        _marks = marks;
        _work = work ?? new RunningWork();
    }

    /// <inheritdoc />
    public string Folder => _settings.Current.BackupFolder is { } chosen && Path.IsPathFullyQualified(chosen)
        ? chosen
        : Path.Combine(_paths.DataDirectory, FolderName);

    /// <inheritdoc />
    public async Task<IReadOnlyList<DatabaseBackup>> ListAsync(CancellationToken cancellationToken = default) =>
        [.. (await _files.ListAsync(Folder, cancellationToken).ConfigureAwait(false)).OrderByDescending(backup => backup.TakenAt)];

    /// <inheritdoc />
    public async Task<OperationResult<DatabaseBackup>> BackUpAsync(
        DatabaseServer server,
        string database,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(server);

        using var work = _work.Begin(RunningWorkKind.BackUpDatabase, database, cancellationToken: cancellationToken);
        cancellationToken = work.Token;

        if (!await EnterAsync(cancellationToken).ConfigureAwait(false))
        {
            return OperationResult<DatabaseBackup>.Cancelled();
        }

        try
        {
            return await MakeAsync(server, database, BackupReason.Asked, cancellationToken).ConfigureAwait(false);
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

    /// <inheritdoc />
    public async Task<OperationResult> RestoreAsync(
        DatabaseServer server,
        DatabaseBackup backup,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(server);
        ArgumentNullException.ThrowIfNull(backup);

        using var work = _work.Begin(RunningWorkKind.RestoreDatabase, backup.Database, cancellationToken: cancellationToken);
        cancellationToken = work.Token;

        if (!await EnterAsync(cancellationToken).ConfigureAwait(false))
        {
            return OperationResult.Cancelled();
        }

        try
        {
            if (!await _files.IsWholeAsync(backup.File, cancellationToken).ConfigureAwait(false))
            {
                return OperationResult.Failure(Problem.Error(ProblemCodes.DatabaseFileUnreadable, detail: backup.File));
            }

            var there = await _databases.ListAsync(server, cancellationToken).ConfigureAwait(false);

            if (there.Value is not { } names)
            {
                return OperationResult.Failure([.. there.Problems]);
            }

            DatabaseBackup? replaced = null;

            if (names.Contains(backup.Database, StringComparer.OrdinalIgnoreCase))
            {
                var saved = await MakeAsync(server, backup.Database, BackupReason.BeforeRestore, cancellationToken).ConfigureAwait(false);

                if (saved.Value is null)
                {
                    return saved.IsCancelled ? OperationResult.Cancelled() : OperationResult.Failure([.. saved.Problems]);
                }

                replaced = saved.Value;
            }

            // From here on it is finished whatever the user presses: stopped half way, the database
            // would be neither what it was nor what was asked for.
            if (!work.Commit())
            {
                return OperationResult.Cancelled();
            }

            // Should the computer or DevServer end before this does, the next start has to know.
            var mark = new Mark(server.PackageId.Value, server.Version, backup.Database, replaced?.File);

            // One that was cut off before kept the whole database. What this one replaces is only what was left of it.
            var isWholeElsewhere = (await MarksAsync().ConfigureAwait(false)).Any(other => other.IsSame(mark) && other.Saved is not null);
            var marked = await MarkAsync(mark).ConfigureAwait(false);

            if (!marked.IsSuccess)
            {
                return marked;
            }

            var restored = await FillAsync(server, backup.Database, backup.File, replaced is not null).ConfigureAwait(false);

            if (restored.IsSuccess || replaced is null)
            {
                if (restored.IsSuccess || !isWholeElsewhere)
                {
                    await UnmarkAsync(mark).ConfigureAwait(false);
                }

                return restored;
            }

            _log.LogWarning("A backup of {Database} could not be read into the server. What was there is put back", backup.Database);
            var undone = await FillAsync(server, backup.Database, replaced.File, exists: true).ConfigureAwait(false);

            if (undone.IsSuccess)
            {
                if (!isWholeElsewhere)
                {
                    await UnmarkAsync(mark).ConfigureAwait(false);
                }

                return OperationResult.Failure([Problem.Error(ProblemCodes.DatabaseRestoreUndone, backup.Database), .. restored.Problems]);
            }

            // The mark stays: the next start offers the same copy again.
            return OperationResult.Failure([Problem.Error(ProblemCodes.DatabaseRestoreIncomplete, backup.Database, replaced.File), .. restored.Problems]);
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
    public async Task<IReadOnlyList<UnfinishedRestore>> UnfinishedAsync(CancellationToken cancellationToken = default)
    {
        // One that is running now holds this, and is no longer marked when it lets go.
        await _one.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            var unfinished = new List<UnfinishedRestore>();

            foreach (var mark in await MarksAsync().ConfigureAwait(false))
            {
                if (PackageId.TryCreate(mark.Package, out var package))
                {
                    unfinished.Add(new UnfinishedRestore(package.Value, mark.Version, mark.Database, mark.Saved));
                }
            }

            return unfinished;
        }
        finally
        {
            _one.Release();
        }
    }

    /// <inheritdoc />
    public async Task<OperationResult> PutBackAsync(
        DatabaseServer server,
        UnfinishedRestore unfinished,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(server);
        ArgumentNullException.ThrowIfNull(unfinished);

        using var work = _work.Begin(RunningWorkKind.RestoreDatabase, unfinished.Database, cancellationToken: cancellationToken);
        cancellationToken = work.Token;

        if (!await EnterAsync(cancellationToken).ConfigureAwait(false))
        {
            return OperationResult.Cancelled();
        }

        try
        {
            if (unfinished.Saved is not { } saved || !await _files.IsWholeAsync(saved, cancellationToken).ConfigureAwait(false))
            {
                return OperationResult.Failure(Problem.Error(ProblemCodes.DatabaseFileUnreadable, detail: unfinished.Saved));
            }

            var there = await _databases.ListAsync(server, cancellationToken).ConfigureAwait(false);

            if (there.Value is not { } names)
            {
                return OperationResult.Failure([.. there.Problems]);
            }

            if (!work.Commit())
            {
                return OperationResult.Cancelled();
            }

            // What is there now is half of something, so no copy of it is made. The mark stays until this is done.
            var filled = await FillAsync(
                server, unfinished.Database, saved, names.Contains(unfinished.Database, StringComparer.OrdinalIgnoreCase)).ConfigureAwait(false);

            if (!filled.IsSuccess)
            {
                return OperationResult.Failure(
                    [Problem.Error(ProblemCodes.DatabaseRestoreIncomplete, unfinished.Database, saved), .. filled.Problems]);
            }

            await UnmarkAsync(MarkOf(unfinished)).ConfigureAwait(false);
            return filled;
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
    public async Task ForgetAsync(UnfinishedRestore unfinished, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(unfinished);

        await _one.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            await UnmarkAsync(MarkOf(unfinished)).ConfigureAwait(false);
        }
        finally
        {
            _one.Release();
        }
    }

    /// <inheritdoc />
    public async Task<OperationResult> DeleteAsync(DatabaseBackup backup, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(backup);

        await _one.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            return _files.Delete(backup.File);
        }
        finally
        {
            _one.Release();
        }
    }

    /// <inheritdoc />
    public async Task<BackupRun?> RunDueAsync(CancellationToken cancellationToken = default)
    {
        TimeSpan? every = _settings.Current.BackupSchedule switch
        {
            BackupSchedule.Daily => TimeSpan.FromDays(1),
            BackupSchedule.Weekly => TimeSpan.FromDays(7),
            _ => null,
        };

        if (every is not { } interval)
        {
            return null;
        }

        await _one.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            var made = 0;
            var failed = new List<Problem>();
            var kept = await ListAsync(cancellationToken).ConfigureAwait(false);

            // A server that is not running has not changed since it last was.
            foreach (var server in (await _databases.ServersAsync(cancellationToken).ConfigureAwait(false)).Where(server => server.IsRunning))
            {
                var listed = await _databases.ListAsync(server, cancellationToken).ConfigureAwait(false);

                if (listed.Value is not { } names)
                {
                    Failed($"{server.PackageId.Value} {server.Version}", listed.Problems);
                    continue;
                }

                foreach (var name in names)
                {
                    var key = $"{server.PackageId.Value} {server.Version} {name}";
                    var last = kept.FirstOrDefault(backup => IsOf(backup, server, name) && backup.Reason != BackupReason.BeforeRestore);

                    if (_clock.UtcNow - last?.TakenAt < interval)
                    {
                        continue;
                    }

                    if (_failedAt.TryGetValue(key, out var when) && _clock.UtcNow - when < RetryAfter)
                    {
                        continue;
                    }

                    using var work = _work.Begin(RunningWorkKind.BackUpDatabase, name, cancellationToken: cancellationToken);
                    var result = await MakeAsync(server, name, BackupReason.Scheduled, work.Token).ConfigureAwait(false);

                    if (result.IsCancelled)
                    {
                        return made > 0 ? new BackupRun(made, failed) : null;
                    }

                    if (result.IsSuccess)
                    {
                        _failedAt.Remove(key);
                        made++;
                    }
                    else
                    {
                        Failed(key, [.. result.Problems.Select(problem => problem with { Component = name })]);
                    }
                }
            }

            return made > 0 || failed.Count > 0 ? new BackupRun(made, failed) : null;

            void Failed(string key, IReadOnlyList<Problem> problems)
            {
                if (_failedAt.TryGetValue(key, out var when) && _clock.UtcNow - when < RetryAfter)
                {
                    return;
                }

                _failedAt[key] = _clock.UtcNow;
                failed.AddRange(problems);
            }
        }
        finally
        {
            _one.Release();
        }
    }

    /// <inheritdoc />
    public void Dispose() => _one.Dispose();

    /// <summary>Waits for what is being done with another database. False when this was stopped meanwhile.</summary>
    private async Task<bool> EnterAsync(CancellationToken cancellationToken)
    {
        try
        {
            await _one.WaitAsync(cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }

    private async Task<OperationResult<DatabaseBackup>> MakeAsync(
        DatabaseServer server,
        string database,
        BackupReason reason,
        CancellationToken cancellationToken)
    {
        var file = _files.PathFor(Folder, server.PackageId, server.Version, database, _clock.UtcNow, reason);
        var saved = await _databases.SaveAsync(server, database, file, cancellationToken).ConfigureAwait(false);

        if (!saved.IsSuccess)
        {
            return saved.IsCancelled
                ? OperationResult<DatabaseBackup>.Cancelled()
                : OperationResult<DatabaseBackup>.Failure([.. saved.Problems]);
        }

        if (_files.Describe(Folder, file) is not { } backup)
        {
            return OperationResult<DatabaseBackup>.Failure(Problem.Error(ProblemCodes.DatabaseFileUnwritable, detail: file));
        }

        _log.LogInformation("{Database} was backed up, {Reason}, {Size} bytes", database, reason, backup.SizeInBytes);

        // Only once the new one is there, and only those that nobody asked for. That one stays, whoever stops this now.
        await ThinOutAsync(server, database, reason, CancellationToken.None).ConfigureAwait(false);

        return OperationResult<DatabaseBackup>.Success(backup);
    }

    private async Task ThinOutAsync(DatabaseServer server, string database, BackupReason reason, CancellationToken cancellationToken)
    {
        var kept = reason switch
        {
            BackupReason.Scheduled => Math.Max(1, _settings.Current.BackupsKept),
            BackupReason.BeforeRestore => KeptBeforeRestore,
            _ => int.MaxValue,
        };

        // What the next start will offer to put back is never one too many.
        var offered = (await MarksAsync().ConfigureAwait(false)).Select(mark => mark.Saved).ToList();

        foreach (var old in (await ListAsync(cancellationToken).ConfigureAwait(false))
            .Where(backup => backup.Reason == reason && IsOf(backup, server, database))
            .Skip(kept)
            .Where(backup => !offered.Contains(backup.File, StringComparer.OrdinalIgnoreCase)))
        {
            _files.Delete(old.File);
        }
    }

    /// <summary>Empties the database by making it anew, and reads the file into it.</summary>
    private async Task<OperationResult> FillAsync(DatabaseServer server, string database, string file, bool exists)
    {
        if (exists)
        {
            var removed = await _databases.RemoveAsync(server, database, CancellationToken.None).ConfigureAwait(false);

            if (!removed.IsSuccess)
            {
                return removed;
            }
        }

        var made = await _databases.MakeLikeAsync(server, database, file, CancellationToken.None).ConfigureAwait(false);

        if (!made.IsSuccess)
        {
            return made;
        }

        var loaded = await _databases.LoadAsync(server, database, file, CancellationToken.None).ConfigureAwait(false);

        // What was not kept is told with the success.
        return loaded.IsSuccess ? made : loaded;
    }

    private static bool IsOf(DatabaseBackup backup, DatabaseServer server, string database) =>
        backup.PackageId == server.PackageId &&
        string.Equals(backup.Version, server.Version, StringComparison.Ordinal) &&
        string.Equals(backup.Database, database, StringComparison.OrdinalIgnoreCase);

    private string MarksFile => Path.Combine(_paths.DataDirectory, MarksName);

    private async Task<IReadOnlyList<Mark>> MarksAsync() =>
        (await _marks.ReadAsync<List<Mark>>(MarksFile, CancellationToken.None).ConfigureAwait(false)).Value ?? [];

    private async Task<OperationResult> MarkAsync(Mark mark)
    {
        var marks = await MarksAsync().ConfigureAwait(false);

        // One that was cut off before kept the whole database. The copy made just now is of what was left of it.
        var first = marks.FirstOrDefault(other => other.IsSame(mark));

        return await _marks
            .WriteAsync(MarksFile, new List<Mark>([.. marks.Where(other => !other.IsSame(mark)), first?.Saved is null ? mark : first]), CancellationToken.None)
            .ConfigureAwait(false);
    }

    private async Task UnmarkAsync(Mark mark)
    {
        var marks = await MarksAsync().ConfigureAwait(false);

        if (marks.Any(other => other.IsSame(mark)) &&
            !(await _marks.WriteAsync(MarksFile, marks.Where(other => !other.IsSame(mark)).ToList(), CancellationToken.None).ConfigureAwait(false)).IsSuccess)
        {
            _log.LogWarning("The restore of {Database} is over and is still marked as unfinished", mark.Database);
        }
    }

    private static Mark MarkOf(UnfinishedRestore unfinished) =>
        new(unfinished.PackageId.Value, unfinished.Version, unfinished.Database, unfinished.Saved);

    /// <summary>How one is written down.</summary>
    private sealed record Mark(string Package, string Version, string Database, string? Saved)
    {
        public bool IsSame(Mark other) =>
            Package == other.Package && Version == other.Version && string.Equals(Database, other.Database, StringComparison.OrdinalIgnoreCase);
    }
}
