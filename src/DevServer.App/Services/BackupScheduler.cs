using DevServer.Core.Abstractions;
using Microsoft.Extensions.Logging;

namespace DevServer.App.Services;

/// <summary>Looks now and then whether a scheduled backup is due, while the application runs (CR-66).</summary>
public interface IBackupScheduler : IDisposable
{
    void Start();

    /// <summary>What the last look that did something did.</summary>
    BackupRun? Last { get; }

    /// <summary>Raised on a background thread after backups were made or failed.</summary>
    event EventHandler<BackupRun>? Ran;
}

internal sealed class BackupScheduler : IBackupScheduler
{
    /// <summary>After the application has settled, so that starting it is not slower for this.</summary>
    private static readonly TimeSpan FirstLook = TimeSpan.FromMinutes(2);

    private static readonly TimeSpan Between = TimeSpan.FromMinutes(10);

    private readonly IDatabaseBackups _backups;
    private readonly ILogger<BackupScheduler> _log;

    private CancellationTokenSource? _stop;
    private Task? _loop;

    public BackupScheduler(IDatabaseBackups backups, ILogger<BackupScheduler> log)
    {
        _backups = backups;
        _log = log;
    }

    public event EventHandler<BackupRun>? Ran;

    public BackupRun? Last { get; private set; }

    public void Start()
    {
        if (_stop is null)
        {
            _stop = new CancellationTokenSource();
            _loop = Task.Run(() => LoopAsync(_stop.Token));
        }
    }

    public void Dispose()
    {
        if (_stop is null)
        {
            return;
        }

        // A backup that is cut off leaves no file, and is due again at the next start.
        _stop.Cancel();
        _loop?.Wait(TimeSpan.FromSeconds(5));
        _stop.Dispose();
        _stop = null;
    }

    private async Task LoopAsync(CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(FirstLook, cancellationToken).ConfigureAwait(false);

            while (true)
            {
                await LookAsync(cancellationToken).ConfigureAwait(false);
                await Task.Delay(Between, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // The application is closing.
        }
    }

    internal async Task LookAsync(CancellationToken cancellationToken)
    {
        try
        {
            if (await _backups.RunDueAsync(cancellationToken).ConfigureAwait(false) is { } run)
            {
                Last = run;
                Ran?.Invoke(this, run);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.LogError(ex, "The scheduled backups did not complete");
        }
    }
}
