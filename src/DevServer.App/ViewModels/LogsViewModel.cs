using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevServer.App.Presentation;
using DevServer.App.Resources;
using DevServer.App.Services;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.EnvironmentManager;
using DevServer.Core.Modules.ProjectManager;
using Microsoft.Extensions.Logging;

namespace DevServer.App.ViewModels;

/// <summary>
/// What the user's projects and the installed servers wrote down, in one place (CR-63). The projects come first:
/// an error that a page shows is most often in the log its own code writes.
/// </summary>
/// <remarks>
/// It only reads. The files belong to the programs that write them, so nothing here empties or
/// deletes one: <see cref="ClearCommand"/> starts the view from now and leaves the file alone.
/// </remarks>
public sealed partial class LogsViewModel : ObservableObject, ITabPage
{
    private readonly ILogFiles _files;
    private readonly IInstalledServices _installed;
    private readonly IProjectOperations _projects;
    private readonly IProjectProcesses _processes;
    private readonly IDialogService _dialogs;
    private readonly ILogger<LogsViewModel> _log;
    private readonly IProjectLogs? _projectLogs;

    /// <summary>What another page wants to be open here, as soon as it is on the list.</summary>
    private Wanted? _wanted;

    /// <summary>Kept while the page stays open; more than this and the oldest are let go.</summary>
    private const int MostLines = 20_000;

    /// <summary>More new lines than this at once are drawn as a new list.</summary>
    private const int MostAdded = 200;

    private List<LogLineItem> _read = [];
    private bool _partial;
    private bool _unfinished;
    private bool _cleared;
    private LogStamp? _stamp;
    private long _next;
    private int _generation;
    private bool _following;

    public LogsViewModel(
        ILogFiles files,
        IInstalledServices installed,
        IProjectOperations projects,
        IProjectProcesses processes,
        IDialogService dialogs,
        ILogger<LogsViewModel> log,
        IProjectLogs? projectLogs = null)
    {
        _projectLogs = projectLogs;
        _projects = projects;
        _processes = processes;
        _files = files;
        _installed = installed;
        _dialogs = dialogs;
        _log = log;
    }

    public string Title { get; } = Strings.Logs_Title;

    public string Description { get; } = Strings.Logs_Description;

    public ObservableCollection<LogSourceItem> Sources { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection))]
    [NotifyPropertyChangedFor(nameof(Path))]
    [NotifyPropertyChangedFor(nameof(OffersSwitch))]
    [NotifyCanExecuteChangedFor(nameof(TurnOnCommand))]
    [NotifyCanExecuteChangedFor(nameof(OpenFileCommand))]
    [NotifyCanExecuteChangedFor(nameof(OpenFolderCommand))]
    [NotifyCanExecuteChangedFor(nameof(ClearCommand))]
    private LogSourceItem? selected;

    public bool HasSelection => Selected is not null;

    public string Path => Selected?.File.Path ?? string.Empty;

    /// <summary>Whether the project's own settings keep this log from being written, which can be changed here.</summary>
    public bool OffersSwitch => Selected is { Log.Off.Count: > 0 };

    private bool IsThere => Selected is { Log: null or { IsThere: true } };

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    private bool hasLoaded;

    /// <summary>Whether nothing installed has written anything yet.</summary>
    public bool IsEmpty => HasLoaded && Sources.Count == 0;

    [ObservableProperty]
    private string search = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsAll))]
    [NotifyPropertyChangedFor(nameof(ShowsProblems))]
    [NotifyPropertyChangedFor(nameof(ShowsErrors))]
    private LogFilter filter;

    public bool ShowsAll
    {
        get => Filter == LogFilter.All;
        set => Choose(value, LogFilter.All);
    }

    public bool ShowsProblems
    {
        get => Filter == LogFilter.Problems;
        set => Choose(value, LogFilter.Problems);
    }

    public bool ShowsErrors
    {
        get => Filter == LogFilter.Errors;
        set => Choose(value, LogFilter.Errors);
    }

    /// <summary>
    /// The lines to show, oldest first. New ones are added to it, so that what is chosen and
    /// where the user scrolled to survive; anything else replaces it.
    /// </summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CopyCommand))]
    private ObservableCollection<LogLineItem> lines = [];

    /// <summary>Why there is nothing to see, or that there is more than what is shown.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNote))]
    private string note = string.Empty;

    public bool HasNote => Note.Length > 0;

    [ObservableProperty]
    private string statusMessage = string.Empty;

    /// <summary>The reading of the chosen log, while it runs.</summary>
    internal Task Reading { get; private set; } = Task.CompletedTask;

    [RelayCommand]
    private async Task LoadAsync(CancellationToken cancellationToken)
    {
        StatusMessage = string.Empty;

        try
        {
            var found = await OfProjectsAsync(cancellationToken).ConfigureAwait(true);

            foreach (var entry in await _installed.ListAsync(cancellationToken).ConfigureAwait(true))
            {
                found.AddRange((await _files.OfAsync(entry.Record, cancellationToken).ConfigureAwait(true))
                    .Select(file => new LogSourceItem(entry.Title, file)
                    {
                        Supplied = new SuppliedPackage { PackageId = entry.Record.PackageId, Version = entry.Record.Version },
                    }));
            }

            if (await _files.OwnAsync(cancellationToken).ConfigureAwait(true) is { } own)
            {
                found.Add(new LogSourceItem(Strings.App_Title, own));
            }

            var before = Selected;

            // Two installed versions of a database share their data, and the log in it.
            var sources = found.DistinctBy(source => source.File.Path, StringComparer.OrdinalIgnoreCase).ToArray();

            var isSame = sources.SequenceEqual(Sources);

            if (!isSame)
            {
                Sources.Clear();

                foreach (var source in sources)
                {
                    Sources.Add(source);
                }

                // Not one that nothing was written to yet, when there is another.
                Selected = SameAs(before)
                    ?? Sources.FirstOrDefault(source => source.Project is null || source.Log is { IsThere: true })
                    ?? Sources.FirstOrDefault();
            }

            if (Find(_wanted) is { } wanted && wanted != Selected)
            {
                Selected = wanted;
            }
            else if (isSame)
            {
                Reading = ReadAsync();
                await Reading.ConfigureAwait(true);
            }

            _wanted = null;
            HasLoaded = true;
            OnPropertyChanged(nameof(IsEmpty));
        }
        catch (OperationCanceledException)
        {
            // Stopped by the user. What was on screen stays.
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "The logs could not be listed");
            StatusMessage = Strings.Logs_ReadFailed;
        }
    }

    /// <summary>What every Project writes itself, and then what the commands that run with it say (CR-78).</summary>
    private async Task<List<LogSourceItem>> OfProjectsAsync(CancellationToken cancellationToken)
    {
        var found = new List<LogSourceItem>();

        foreach (var project in await _projects.ListAsync(cancellationToken).ConfigureAwait(true))
        {
            if (_projectLogs is { } own)
            {
                found.AddRange((await own.OfAsync(project, cancellationToken).ConfigureAwait(true))
                    .Select(log => new LogSourceItem(project.Name, new LogFile(LogKind.Errors, log.Path)) { Project = project, Log = log }));
            }

            found.AddRange((await _processes.ListAsync(project.Id, cancellationToken).ConfigureAwait(true))
                .Where(process => process is { IsOn: true, Command.Length: > 0 })
                .Select(process => new LogSourceItem(
                    $"{project.Name}: {process.Name ?? ProcessText.Name(process.Id)}", _files.OfService(ServiceName.ForProject(project.Id, process.Id)))
                {
                    Project = project,
                }));
        }

        return found;
    }

    /// <summary>The same log, or for a Project's the one that took its place: a new day, or its first entry.</summary>
    private LogSourceItem? SameAs(LogSourceItem? before) =>
        before is null ? null
        : Sources.FirstOrDefault(source => source.File.Path == before.File.Path)
            ?? (before.Log is { } log
                ? Sources.FirstOrDefault(source => source.Project?.Id == before.Project?.Id && source.Log?.Set == log.Set)
                    ?? Sources.FirstOrDefault(source => source.Project?.Id == before.Project?.Id && source.Log is not null)
                : null);

    /// <summary>Opens the log of a Project as soon as the list is there. For another page that leads here.</summary>
    /// <param name="path">One of its logs, or null for the one its code writes.</param>
    /// <param name="runsOn">Where to look for the errors of one whose code writes no log of its own.</param>
    internal void OpenWhenListed(ProjectId project, string? path, IReadOnlyList<SuppliedPackage> runsOn) =>
        Open(new Wanted(project, path, runsOn));

    /// <summary>Opens a log by its file, such as the one of a server that did not start.</summary>
    internal void OpenWhenListed(string path) => Open(new Wanted(null, path, []));

    private void Open(Wanted wanted)
    {
        _wanted = wanted;

        if (HasLoaded && Find(_wanted) is { } found)
        {
            Selected = found;
        }
    }

    private LogSourceItem? Find(Wanted? wanted) =>
        wanted is null ? null
        : Sources.FirstOrDefault(source => wanted.Path is not null && string.Equals(source.File.Path, wanted.Path, StringComparison.OrdinalIgnoreCase))
            ?? Sources.FirstOrDefault(source => wanted.Project is { } project && source.Project?.Id == project)
            ?? wanted.RunsOn
                .Select(supplied => Sources.FirstOrDefault(source => source.File.Kind == LogKind.Errors && source.Supplied == supplied))
                .FirstOrDefault(source => source is not null);

    private sealed record Wanted(ProjectId? Project, string? Path, IReadOnlyList<SuppliedPackage> RunsOn);

    /// <summary>Whether a Project's logs are other files now: its first one came, or a new day began.</summary>
    private async Task<bool> HasMovedAsync(LogSourceItem source)
    {
        if (_projectLogs is not { } own || source is not { Log: not null, Project: { } project })
        {
            return false;
        }

        var listed = Sources.Where(other => other.Project?.Id == project.Id && other.Log is not null).Select(other => other.Log!).ToHashSet();

        return !listed.SetEquals(await own.OfAsync(project).ConfigureAwait(true));
    }

    /// <summary>Reads the chosen log again if it changed. Called every second while the page is open.</summary>
    public async Task FollowAsync()
    {
        if (_following || Selected is not { } source)
        {
            return;
        }

        _following = true;

        try
        {
            // Looked for every time and not only read: a link may stand in its place now, and is not followed.
            if (await HasMovedAsync(source).ConfigureAwait(true))
            {
                if (source == Selected)
                {
                    await LoadAsync(CancellationToken.None).ConfigureAwait(true);
                }

                return;
            }

            if (IsThere && await Task.Run(() => _files.StampOf(source.File.Path)).ConfigureAwait(true) != _stamp && source == Selected)
            {
                Reading = ReadAsync();
                await Reading.ConfigureAwait(true);
            }
        }
        finally
        {
            _following = false;
        }
    }

    partial void OnSelectedChanged(LogSourceItem? value)
    {
        Forget();
        Lines = [];
        Note = string.Empty;
        Reading = ReadAsync();
    }

    partial void OnSearchChanged(string value) => Show();

    partial void OnFilterChanged(LogFilter value) => Show();

    private void Choose(bool chosen, LogFilter value)
    {
        if (chosen)
        {
            Filter = value;
        }
    }

    private void Forget()
    {
        _read = [];
        _partial = false;
        _unfinished = false;
        _cleared = false;
        _stamp = null;
        _next = 0;
    }

    private async Task ReadAsync()
    {
        var generation = ++_generation;

        if (Selected is not { } source)
        {
            return;
        }

        if (!IsThere)
        {
            Explain();
            return;
        }

        var from = _next;
        var before = _read.Count > (_unfinished ? 1 : 0) ? _read[^(_unfinished ? 2 : 1)].Level : LogLineLevel.Normal;

        var (tail, added) = await Task.Run(async () =>
        {
            var read = await _files.ReadAsync(source.File.Path, from).ConfigureAwait(false);
            var lines = read?.Lines ?? [];
            var levels = LogLevelText.Of(lines, before);

            return (read, lines.Select((line, index) => new LogLineItem(line, levels[index])).ToArray());
        }).ConfigureAwait(true);

        if (generation != _generation)
        {
            return;
        }

        StatusMessage = tail is null ? Strings.Logs_ReadFailed : string.Empty;

        if (tail is null)
        {
            _stamp = null;
            return;
        }

        // What is there stays and the new lines follow it, unless some of it is not true any more.
        var again = from == 0 || tail.StartedAgain || tail.IsPartial;
        var replaced = again || _unfinished;

        if (again)
        {
            Forget();
            _partial = tail.IsPartial;
        }
        else if (_unfinished)
        {
            _read[^1].Entry?.LetGo(_read[^1]);
            _read.RemoveAt(_read.Count - 1);
        }

        if (source.Project is not null)
        {
            Group(added);
        }

        _stamp = tail.Stamp;
        _next = tail.End;
        _unfinished = tail.IsUnfinished;
        _read.AddRange(added);

        if (_read.Count > MostLines)
        {
            var first = _read.Count - MostLines;

            // Not from the middle of a stack trace, whose entry would be gone.
            while (first < _read.Count && _read[first].IsInTrace)
            {
                first++;
            }

            _read.RemoveRange(0, first);
            _partial = true;
            replaced = true;
        }

        // What is searched for may be in the stack trace of a line that is not shown.
        if (replaced || added.Length > MostAdded || (IsSearching && added.Any(line => line.IsInTrace)))
        {
            Show();
            return;
        }

        foreach (var line in added.Where(line => line.Entry is { } entry ? entry.IsOpen && IsShown(entry) : IsShown(line)))
        {
            Lines.Add(line);
        }

        Explain();
    }

    /// <summary>Puts each stack trace under the line it belongs to.</summary>
    private void Group(IReadOnlyList<LogLineItem> added)
    {
        var before = _read.LastOrDefault();

        foreach (var line in added)
        {
            if (before is not null && LogTraceText.IsPart(line.Text, before.IsInTrace))
            {
                (before.Entry ?? before).Take(line);
            }

            before = line;
        }
    }

    /// <summary>Shows the stack trace under a line, or hides it.</summary>
    [RelayCommand]
    private void ToggleTrace(LogLineItem? entry)
    {
        if (entry is not { HasTrace: true } || !Lines.Contains(entry))
        {
            return;
        }

        entry.IsOpen = !entry.IsOpen;
        var at = Lines.IndexOf(entry) + 1;

        while (at < Lines.Count && Lines[at].Entry == entry)
        {
            Lines.RemoveAt(at);
        }

        foreach (var line in TraceOf(entry))
        {
            Lines.Insert(at++, line);
        }
    }

    private bool IsSearching => Search.Trim().Length > 0;

    /// <summary>What is shown of a stack trace: all of an open one, and of a closed one what was searched for.</summary>
    private IEnumerable<LogLineItem> TraceOf(LogLineItem entry) =>
        entry.IsOpen ? entry.Trace : IsSearching ? entry.Trace.Where(IsShown) : [];

    private bool IsShown(LogLineItem line) =>
        (Filter switch
        {
            LogFilter.Errors => line.Level == LogLineLevel.Error,
            LogFilter.Problems => line.Level != LogLineLevel.Normal,
            _ => true,
        }) &&
        (Search.Trim() is not { Length: > 0 } term || line.Text.Contains(term, StringComparison.OrdinalIgnoreCase));

    private void Show()
    {
        var shown = new List<LogLineItem>();

        foreach (var line in _read.Where(line => !line.IsInTrace))
        {
            // Together with its stack trace, or what was found in one would stand there without its error.
            if (IsShown(line) || (IsSearching && line.Trace.Any(IsShown)))
            {
                shown.Add(line);
                shown.AddRange(TraceOf(line));
            }
        }

        Lines = [.. shown];
        Explain();
    }

    private void Explain()
    {
        CopyCommand.NotifyCanExecuteChanged();

        // Said first: whoever looks for an error here has to know that none is written.
        var off = Selected is { Log: { Off.Count: > 0 } log }
            ? Strings.Format(nameof(Strings.Logs_Off), string.Join(", ", log.Off.Select(name => $"\u200E{name}\u200E")), log.SetIn)
            : string.Empty;

        Note = off.Length > 0 ? off
            : Selected is { Log.IsThere: false } ? Strings.Logs_NotYet
            : _stamp is null ? string.Empty
            : _read.Count == 0 ? _cleared ? Strings.Logs_Nothing_New : Strings.Logs_Nothing_Written
            : Lines.Count == 0 ? Filter == LogFilter.All ? Strings.Logs_Nothing_Found : Strings.Logs_Nothing_Wrong
            : _partial ? Strings.Format(nameof(Strings.Logs_Partial), _read.Count)
            : string.Empty;
    }

    /// <summary>Lets the project write this log, in its own settings file.</summary>
    [RelayCommand(CanExecute = nameof(OffersSwitch))]
    private async Task TurnOnAsync()
    {
        if (_projectLogs is not { } own || Selected is not { Project: { } project, Log: { } log })
        {
            return;
        }

        var switched = await own.TurnOnAsync(project).ConfigureAwait(true);

        if (switched.IsSuccess)
        {
            await LoadAsync(CancellationToken.None).ConfigureAwait(true);
        }
        else
        {
            StatusMessage = $"{OperationText.Describe(switched, Strings.Logs_ReadFailed)} {Strings.Format(nameof(Strings.Logs_TurnOn_ByHand), string.Join(", ", log.Off.Select(name => $"\u200E{name}\u200E")), log.SetIn)}";
        }
    }

    private bool CanOpenFile => HasSelection && IsThere;

    [RelayCommand(CanExecute = nameof(CanOpenFile))]
    private void OpenFile() => Say(_dialogs.OpenTextFile(Path));

    [RelayCommand(CanExecute = nameof(CanOpenFile))]
    private void OpenFolder() => Say(_dialogs.OpenFolder(System.IO.Path.GetDirectoryName(Path)!));

    private void Say(bool opened) =>
        StatusMessage = opened ? string.Empty : Strings.Format(nameof(Strings.Common_FolderMissing), Path);

    private bool CanCopy => Lines.Count > 0;

    /// <summary>Copies the chosen lines, or everything shown when none is.</summary>
    [RelayCommand(CanExecute = nameof(CanCopy))]
    private void Copy(System.Collections.IList? chosen)
    {
        var picked = chosen is { Count: > 0 }
            ? chosen.OfType<LogLineItem>().ToHashSet(ReferenceEqualityComparer.Instance)
            : null;

        // In the order of the log, whatever order they were clicked in, and an error with the stack trace that is closed
        // under it. Of one that was searched in, that is all of it too, and once.
        var copied = Lines.Where(line => picked?.Contains(line) != false)
            .SelectMany(line => line is { IsOpen: false, HasTrace: true } ? line.Trace.Prepend(line) : [line])
            .Distinct();

        _dialogs.Copy(string.Join(Environment.NewLine, copied.Select(line => line.Text)));
    }

    /// <summary>Hides everything up to now, to see only what the next attempt writes.</summary>
    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void Clear()
    {
        _read = [];
        _partial = false;
        _unfinished = false;
        _cleared = true;
        Show();
    }
}
