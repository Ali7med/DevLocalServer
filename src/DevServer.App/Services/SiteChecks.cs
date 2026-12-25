using System.Collections.Concurrent;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using Microsoft.Extensions.Logging;

namespace DevServer.App.Services;

/// <summary>What the first page of each Project came to, for every page that shows one.</summary>
/// <remarks>
/// One for the whole application, as <see cref="LiveProjects"/> is: a Project is started from the tray icon and looked at on its
/// own page, and its first page is asked for once.
/// </remarks>
public sealed class SiteChecks(
    ISiteCheck check, IApplicationSettingsService settings, ILogger<SiteChecks> log, SynchronizationContext? screen = null)
{
    private readonly ConcurrentDictionary<ProjectId, Entry> _entries = new();

    /// <summary>Raised where the pages live when a check begins, ends or is forgotten.</summary>
    public event EventHandler? Changed;

    /// <summary>Whether a Project that was started is checked by itself.</summary>
    public bool FollowsStarts => settings.Current.ChecksSites;

    public SiteResult? Of(ProjectId project) => _entries.TryGetValue(project, out var entry) ? entry.Result : null;

    /// <summary>Asks for the first page. While that goes on, whoever asks again waits for the same answer.</summary>
    public Task CheckAsync(ProjectId project)
    {
        var fresh = new Entry();

        while (true)
        {
            var entry = _entries.GetOrAdd(project, fresh);

            if (ReferenceEquals(entry, fresh) || (!entry.Result.IsChecking && _entries.TryUpdate(project, fresh, entry)))
            {
                return fresh.Running = RunAsync(project, fresh);
            }

            if (entry.Result.IsChecking)
            {
                return entry.Running;
            }
        }
    }

    /// <summary>What was said is about a Project that ran then.</summary>
    public void Forget(ProjectId project)
    {
        if (_entries.TryRemove(project, out var entry))
        {
            entry.Stop.Cancel();
            Tell();
        }
    }

    private async Task RunAsync(ProjectId project, Entry entry)
    {
        Tell();
        SiteResult result;

        try
        {
            result = new SiteResult(IsChecking: false, await Task.Run(() => check.CheckAsync(project, entry.Stop.Token)).ConfigureAwait(false));
        }
        catch (OperationCanceledException)
        {
            result = new SiteResult(IsChecking: false, null);
        }
        catch (Exception ex)
        {
            log.LogError(ex, "The first page of {Project} could not be checked", project.Value);
            result = new SiteResult(IsChecking: false, null, HasFailed: true);
        }

        entry.Result = result;
        Tell();
    }

    private void Tell()
    {
        if (screen is not null)
        {
            screen.Post(_ => Changed?.Invoke(this, EventArgs.Empty), null);
        }
        else
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    private sealed class Entry
    {
        public CancellationTokenSource Stop { get; } = new();

        public Task Running { get; set; } = Task.CompletedTask;

        public SiteResult Result { get; set; } = new(IsChecking: true, null);
    }
}

/// <param name="Finding">Null while it goes on, and for a Project without an address.</param>
/// <param name="HasFailed">Whether the check itself broke down. That says nothing about the Project.</param>
public sealed record SiteResult(bool IsChecking, SiteFinding? Finding, bool HasFailed = false);
