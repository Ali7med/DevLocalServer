using CommunityToolkit.Mvvm.ComponentModel;
using DevServer.App.Presentation;
using DevServer.App.Resources;
using DevServer.Core.Abstractions;
using DevServer.Core.Results;

namespace DevServer.App.Services;

/// <summary>
/// What is done with a database now, whichever Databases page asked for it. A page is built again each time it is
/// opened, and an import can take longer than anybody stays on one.
/// </summary>
/// <remarks>Used on the window's thread only. One at a time, as <see cref="IDatabaseBackups"/> does them.</remarks>
public sealed class DatabaseJobs
{
    private DatabaseOutcome? _last;

    /// <summary>One began or ended.</summary>
    public event EventHandler? Changed;

    public DatabaseJob? Current { get; private set; }

    /// <summary>Does the work and keeps how it ended, until a page has shown it.</summary>
    /// <param name="done">What to say when it succeeds, or empty.</param>
    /// <param name="failed">What to say when it fails without a reason.</param>
    public async Task RunAsync(DatabaseJob job, Func<DatabaseJob, Task<OperationResult>> work, string done, string failed)
    {
        ArgumentNullException.ThrowIfNull(job);
        ArgumentNullException.ThrowIfNull(work);

        Current = job;
        Changed?.Invoke(this, EventArgs.Empty);
        OperationResult? result = null;

        try
        {
            result = await work(job).ConfigureAwait(true);
        }
        finally
        {
            job.Dispose();
            _last = new DatabaseOutcome(job.Server, job.Database, result, done, failed);
            Current = null;
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>How the last one ended, told once.</summary>
    public DatabaseOutcome? TakeLast()
    {
        var last = _last;
        _last = null;

        return last;
    }
}

/// <param name="Server">The title of the server, as the page shows it.</param>
/// <param name="Result">Null when the work itself broke down.</param>
public sealed record DatabaseOutcome(string Server, string Database, OperationResult? Result, string Done, string Failed);

/// <summary>One piece of work on a database, as a page shows it.</summary>
public sealed partial class DatabaseJob(string server, string database, string text, bool canStop = false) : ObservableObject, IDisposable
{
    private readonly CancellationTokenSource _stop = new();
    private bool _isOver;

    /// <summary>What is read is told from whichever thread reads it, and must not undo what a stop has just said.</summary>
    private readonly Lock _saying = new();
    private bool _isStopping;

    public string Server { get; } = server;

    public string Database { get; } = database;

    public CancellationToken Token => _stop.Token;

    [ObservableProperty]
    private string text = text;

    [ObservableProperty]
    private bool canStop = canStop;

    [ObservableProperty]
    private double percent;

    /// <summary>Whether nobody knows how long it takes.</summary>
    [ObservableProperty]
    private bool isIndeterminate = true;

    public void Stop()
    {
        lock (_saying)
        {
            if (!CanStop || _isOver)
            {
                return;
            }

            _isStopping = true;
            CanStop = false;
            IsIndeterminate = true;
            Text = Strings.Databases_Stopping;
        }

        _stop.Cancel();
    }

    /// <summary>Shows how far an import is.</summary>
    public void Show(DatabaseImportProgress progress)
    {
        lock (_saying)
        {
            Say(progress);
        }
    }

    private void Say(DatabaseImportProgress progress)
    {
        // What was read before the stop arrives after it.
        if (_isOver || (_isStopping && progress.Stage != DatabaseImportStage.Undoing))
        {
            return;
        }

        var read = SizeText.Of(progress.Read);
        var total = SizeText.Of(progress.Total);

        Text = progress.Stage switch
        {
            DatabaseImportStage.Checking => Strings.Format(nameof(Strings.Databases_Import_Checking), read, total),
            DatabaseImportStage.Saving => Strings.Format(nameof(Strings.Databases_Import_Saving), Database),
            DatabaseImportStage.Importing => Strings.Format(nameof(Strings.Databases_Import_Importing), Database, read, total),
            _ => Strings.Format(nameof(Strings.Databases_Import_Undoing), Database),
        };

        // The server goes on with the last statements after the whole file is read.
        IsIndeterminate = progress.Total == 0 || progress.Read >= progress.Total;
        Percent = progress.Total == 0 ? 0 : 100.0 * progress.Read / progress.Total;
        CanStop = progress.Stage != DatabaseImportStage.Undoing;
    }

    public void Dispose()
    {
        _isOver = true;
        _stop.Dispose();
    }
}
