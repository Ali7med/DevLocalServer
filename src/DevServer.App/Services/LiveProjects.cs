using DevServer.App.ViewModels;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;

namespace DevServer.App.Services;

/// <summary>What is being done with Projects at this moment, for every page that shows one (CR-88).</summary>
/// <remarks>
/// One for the whole application, as <see cref="LiveWork"/> is for Packages and for the same reason: making a
/// Project takes minutes, and the page that began it is gone as soon as another one is opened.
/// </remarks>
public sealed class LiveProjects : IDisposable
{
    private readonly IProjectActivity _activity;
    private readonly SynchronizationContext? _screen;
    private readonly TimeProvider _time;
    private ITimer? _everySecond;
    private bool _disposed;

    /// <param name="screen">Where the pages live. Null does everything at once, which is what a test wants.</param>
    public LiveProjects(IProjectActivity activity, SynchronizationContext? screen = null, TimeProvider? time = null)
    {
        _activity = activity;
        _screen = screen;
        _time = time ?? TimeProvider.System;
        _activity.Changed += OnChanged;
    }

    /// <summary>Raised where the pages live when a job began, is further or ended, and every second meanwhile.</summary>
    public event EventHandler? Changed;

    /// <summary>What is running, as it was looked at last.</summary>
    public IReadOnlyList<ProjectJob> Current { get; private set; } = [];

    /// <summary>For how long something has been going on is asked of the same clock that said when it began.</summary>
    public DateTimeOffset Now => _time.GetUtcNow();

    /// <summary>
    /// The forms of a Projects page that was left while they were at work. The next one takes them over, so
    /// that nothing they say is lost: how far they are, why they failed, and what was typed.
    /// </summary>
    public ProjectForms? Forms { get; set; }

    /// <summary>What is being done with a Project, or null.</summary>
    public ProjectJob? Of(ProjectId project) => Current.FirstOrDefault(job => job.Project == project);

    /// <summary>Stops a job, whichever page began it.</summary>
    public void Stop(Guid job) => _activity.Stop(job);

    /// <summary>Asks how far everything is.</summary>
    internal void Look()
    {
        if (_disposed)
        {
            return;
        }

        Current = _activity.Current;

        if (Current.Count > 0)
        {
            _everySecond ??= _time.CreateTimer(_ => OnChanged(null, EventArgs.Empty), null, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
        }
        else
        {
            _everySecond?.Dispose();
            _everySecond = null;
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void OnChanged(object? sender, EventArgs e)
    {
        if (_screen is { } screen)
        {
            screen.Post(_ => Look(), null);
        }
        else
        {
            Look();
        }
    }

    public void Dispose()
    {
        _disposed = true;
        _activity.Changed -= OnChanged;
        _everySecond?.Dispose();
    }
}

/// <param name="LetGo">Ends what the page that had them does with what they say.</param>
public sealed record ProjectForms(NewProjectViewModel New, ImportViewModel Import, Action LetGo)
{
    public bool AreWorking => New.IsWorking || Import.IsWorking;
}
