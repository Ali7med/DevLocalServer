using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevServer.App.Presentation;
using DevServer.App.Resources;
using DevServer.App.Services;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.ProjectManager;
using DevServer.Core.Modules.VersionManager;
using Microsoft.Extensions.Logging;

namespace DevServer.App.ViewModels;

/// <summary>
/// What the installed servers wrote about themselves, in one place (CR-63).
/// </summary>
/// <remarks>
/// It only reads. The files belong to the programs that write them, so nothing here empties or
/// deletes one: <see cref="ClearCommand"/> starts the view from now and leaves the file alone.
/// </remarks>
public sealed partial class LogsViewModel : ObservableObject
{
    private readonly ILogFiles _files;
    private readonly IPackageIndexSource _catalog;
    private readonly IVersionManager _versions;
    private readonly IProjectOperations _projects;
    private readonly IProjectProcesses _processes;
    private readonly IDialogService _dialogs;
    private readonly ILogger<LogsViewModel> _log;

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
        IPackageIndexSource catalog,
        IVersionManager versions,
        IProjectOperations projects,
        IProjectProcesses processes,
        IDialogService dialogs,
        ILogger<LogsViewModel> log)
    {
        _projects = projects;
        _processes = processes;
        _files = files;
        _catalog = catalog;
        _versions = versions;
        _dialogs = dialogs;
        _log = log;
    }

    public string Title { get; } = Strings.Logs_Title;

    public string Description { get; } = Strings.Logs_Description;

    public ObservableCollection<LogSourceItem> Sources { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection))]
    [NotifyPropertyChangedFor(nameof(Path))]
    [NotifyCanExecuteChangedFor(nameof(OpenFileCommand))]
    [NotifyCanExecuteChangedFor(nameof(OpenFolderCommand))]
    [NotifyCanExecuteChangedFor(nameof(ClearCommand))]
    private LogSourceItem? selected;

    public bool HasSelection => Selected is not null;

    public string Path => Selected?.File.Path ?? string.Empty;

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
            var found = new List<LogSourceItem>();
            var index = await _catalog.ReadAsync(cancellationToken).ConfigureAwait(true);

            foreach (var package in index.Value ?? [])
            {
                foreach (var record in await _versions.InstalledAsync(package.PackageId, cancellationToken).ConfigureAwait(true))
                {
                    found.AddRange((await _files.OfAsync(record, cancellationToken).ConfigureAwait(true))
                        .Select(file => new LogSourceItem($"{package.Name} {record.Version}", file)));
                }
            }

            // What runs with a Project has no log but this one (CR-78).
            foreach (var project in await _projects.ListAsync(cancellationToken).ConfigureAwait(true))
            {
                found.AddRange((await _processes.ListAsync(project.Id, cancellationToken).ConfigureAwait(true))
                    .Where(process => process is { IsOn: true, Command.Length: > 0 })
                    .Select(process => new LogSourceItem(
                        $"{project.Name}: {process.Name ?? ProcessText.Name(process.Id)}", _files.OfService(ServiceName.ForProject(project.Id, process.Id)))));
            }

            if (await _files.OwnAsync(cancellationToken).ConfigureAwait(true) is { } own)
            {
                found.Add(new LogSourceItem(Strings.App_Title, own));
            }

            var before = Selected;

            // Two installed versions of a database share their data, and the log in it.
            var sources = found.DistinctBy(source => source.File.Path, StringComparer.OrdinalIgnoreCase).ToArray();

            if (!sources.SequenceEqual(Sources))
            {
                Sources.Clear();

                foreach (var source in sources)
                {
                    Sources.Add(source);
                }

                Selected = Sources.FirstOrDefault(source => source.File.Path == before?.File.Path) ?? Sources.FirstOrDefault();
            }
            else
            {
                Reading = ReadAsync();
                await Reading.ConfigureAwait(true);
            }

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
            if (await Task.Run(() => _files.StampOf(source.File.Path)).ConfigureAwait(true) != _stamp && source == Selected)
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
            _read.RemoveAt(_read.Count - 1);
        }

        _stamp = tail.Stamp;
        _next = tail.End;
        _unfinished = tail.IsUnfinished;
        _read.AddRange(added);

        if (_read.Count > MostLines)
        {
            _read.RemoveRange(0, _read.Count - MostLines);
            _partial = true;
            replaced = true;
        }

        if (replaced || added.Length > MostAdded)
        {
            Show();
            return;
        }

        foreach (var line in added.Where(IsShown))
        {
            Lines.Add(line);
        }

        Explain();
    }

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
        Lines = [.. _read.Where(IsShown)];
        Explain();
    }

    private void Explain()
    {
        CopyCommand.NotifyCanExecuteChanged();

        Note = _stamp is null ? string.Empty
            : _read.Count == 0 ? _cleared ? Strings.Logs_Nothing_New : Strings.Logs_Nothing_Written
            : Lines.Count == 0 ? Filter == LogFilter.All ? Strings.Logs_Nothing_Found : Strings.Logs_Nothing_Wrong
            : _partial ? Strings.Format(nameof(Strings.Logs_Partial), _read.Count)
            : string.Empty;
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void OpenFile() => Say(_dialogs.OpenTextFile(Path));

    [RelayCommand(CanExecute = nameof(HasSelection))]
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

        // In the order of the log, whatever order they were clicked in.
        _dialogs.Copy(string.Join(Environment.NewLine, Lines.Where(line => picked?.Contains(line) != false).Select(line => line.Text)));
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
