using DevServer.Core.Abstractions;
using DevServer.Core.Configuration;
using DevServer.Core.Results;
using Microsoft.Extensions.Logging;

namespace DevServer.Core.Capabilities;

/// <summary>Makes, restores and thins out the backups of the user's databases (CR-66).</summary>
public sealed class DatabaseBackups : IDatabaseBackups, IDisposable
{
    private const string FolderName = "backups";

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

    // One at a time. A scheduled backup must not read a database that is being replaced.
    private readonly SemaphoreSlim _one = new(1, 1);
    private readonly Dictionary<string, DateTimeOffset> _failedAt = new(StringComparer.Ordinal);

    public DatabaseBackups(
        IDatabases databases,
        IDatabaseBackupFiles files,
        IApplicationSettingsService settings,
        IAppPaths paths,
        IClock clock,
        ILogger<DatabaseBackups> log)
    {
        _databases = databases;
        _files = files;
        _settings = settings;
        _paths = paths;
        _clock = clock;
        _log = log;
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

        await _one.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            return await MakeAsync(server, database, BackupReason.Asked, cancellationToken).ConfigureAwait(false);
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

        await _one.WaitAsync(cancellationToken).ConfigureAwait(false);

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
            var restored = await FillAsync(server, backup.Database, backup.File, replaced is not null).ConfigureAwait(false);

            if (restored.IsSuccess || replaced is null)
            {
                return restored;
            }

            _log.LogWarning("A backup of {Database} could not be read into the server. What was there is put back", backup.Database);
            var undone = await FillAsync(server, backup.Database, replaced.File, exists: true).ConfigureAwait(false);

            return undone.IsSuccess
                ? OperationResult.Failure([Problem.Error(ProblemCodes.DatabaseRestoreUndone, backup.Database), .. restored.Problems])
                : OperationResult.Failure([Problem.Error(ProblemCodes.DatabaseRestoreIncomplete, backup.Database, replaced.File), .. restored.Problems]);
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

                    var result = await MakeAsync(server, name, BackupReason.Scheduled, cancellationToken).ConfigureAwait(false);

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

        // Only once the new one is there, and only those that nobody asked for.
        await ThinOutAsync(server, database, reason, cancellationToken).ConfigureAwait(false);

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

        foreach (var old in (await ListAsync(cancellationToken).ConfigureAwait(false))
            .Where(backup => backup.Reason == reason && IsOf(backup, server, database))
            .Skip(kept))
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

        var made = await _databases.MakeAsync(server, database, CancellationToken.None).ConfigureAwait(false);

        return made.IsSuccess
            ? await _databases.LoadAsync(server, database, file, CancellationToken.None).ConfigureAwait(false)
            : made;
    }

    private static bool IsOf(DatabaseBackup backup, DatabaseServer server, string database) =>
        backup.PackageId == server.PackageId &&
        string.Equals(backup.Version, server.Version, StringComparison.Ordinal) &&
        string.Equals(backup.Database, database, StringComparison.OrdinalIgnoreCase);
}
