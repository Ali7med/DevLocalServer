using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevServer.App.Presentation;
using DevServer.App.Resources;
using DevServer.App.Services;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Results;
using Microsoft.Extensions.Logging;

namespace DevServer.App.ViewModels;

/// <summary>The commands that run with the selected Project (CR-78, CR-79).</summary>
public sealed partial class ProjectProcessesViewModel : ObservableObject
{
    private readonly IProjectProcesses _processes;
    private readonly ILogFiles _logs;
    private readonly IDialogService _dialogs;
    private readonly ILogger<ProjectProcessesViewModel> _log;

    private ProjectId? _project;
    private bool _projectRuns;
    private int _generation;
    private int? _port;

    public ProjectProcessesViewModel(
        IProjectProcesses processes, ILogFiles logs, IDialogService dialogs, ILogger<ProjectProcessesViewModel> log)
    {
        _processes = processes;
        _logs = logs;
        _dialogs = dialogs;
        _log = log;
    }

    public ObservableCollection<ProjectProcessItem> Items { get; } = [];

    /// <summary>Whether the list is open: when something runs with the Project it is worth seeing.</summary>
    [ObservableProperty]
    private bool isOpen;

    /// <summary>The port of the Project's own program, or empty when it has none.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PortChanged))]
    private string port = string.Empty;

    [ObservableProperty]
    private bool hasPort;

    public bool PortChanged => HasPort && Port.Trim() != Text(_port);

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddCommand))]
    private string newName = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddCommand))]
    private string newCommand = string.Empty;

    [ObservableProperty]
    private string message = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    [NotifyCanExecuteChangedFor(nameof(AddCommand))]
    private bool isBusy;

    public bool IsIdle => !IsBusy;

    /// <summary>What was asked for last, while it goes on.</summary>
    internal Task Working { get; private set; } = Task.CompletedTask;

    /// <summary>Shows what runs with this Project, or nothing.</summary>
    public async Task ShowAsync(ProjectId? project, bool runs)
    {
        var generation = ++_generation;
        IReadOnlyList<ProjectProcess> listed = [];
        int? found = null;

        try
        {
            if (project is { } id)
            {
                listed = await _processes.ListAsync(id).ConfigureAwait(true);
                found = await _processes.PortAsync(id).ConfigureAwait(true);
            }
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "What runs with {Project} could not be read", project?.Value);
        }

        if (generation != _generation)
        {
            return;
        }

        if (project != _project)
        {
            Message = NewName = NewCommand = string.Empty;
            IsOpen = listed.Any(process => process.IsOn);
        }

        _project = project;
        _projectRuns = runs;
        _port = found;
        HasPort = found is not null && listed.Any(process => process.IsApp);
        Port = Text(found);
        OnPropertyChanged(nameof(PortChanged));
        Items.Clear();

        foreach (var process in listed)
        {
            Items.Add(new ProjectProcessItem(process, runs, (item, on) => Working = DoAsync(id => _processes.SwitchAsync(id, item.Id, on))));
        }
    }

    private bool CanAdd => IsIdle && NewName.Trim().Length > 0 && NewCommand.Trim().Length > 0;

    [RelayCommand(CanExecute = nameof(CanAdd))]
    private async Task AddAsync()
    {
        if (await DoAsync(id => _processes.SaveAsync(id, null, NewName, NewCommand)).ConfigureAwait(true))
        {
            NewName = NewCommand = string.Empty;
        }
    }

    [RelayCommand]
    private static void Edit(ProjectProcessItem? item)
    {
        if (item is not null)
        {
            item.IsEditing = !item.IsEditing;
            item.Text = item.Command;
        }
    }

    [RelayCommand]
    private Task SaveAsync(ProjectProcessItem? item) =>
        item is null ? Task.CompletedTask : DoAsync(id => _processes.SaveAsync(id, item.Id, item.Name, item.Text));

    [RelayCommand]
    private Task RemoveAsync(ProjectProcessItem? item) =>
        item is null ? Task.CompletedTask : DoAsync(id => _processes.RemoveAsync(id, item.Id));

    [RelayCommand]
    private Task SavePortAsync() => DoAsync(id => _processes.UsePortAsync(
        id, int.TryParse(Port.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var wanted) ? wanted : 0));

    [RelayCommand]
    private void OpenLog(ProjectProcessItem? item)
    {
        if (item is not null && _project is { } project && !_dialogs.OpenTextFile(_logs.OfService(ServiceName.ForProject(project, item.Id)).Path))
        {
            Message = Strings.Logs_ReadFailed;
        }
    }

    private async Task<bool> DoAsync(Func<ProjectId, Task<OperationResult>> work)
    {
        if (_project is not { } project || IsBusy)
        {
            return false;
        }

        IsBusy = true;
        Message = string.Empty;
        var done = false;

        try
        {
            var result = await work(project).ConfigureAwait(true);
            done = result.IsSuccess;
            Message = done ? string.Empty : OperationText.Describe(result, Strings.Projects_Processes_Failed);
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "A command of {Project} could not be changed", project.Value);
            Message = Strings.Projects_Processes_Failed;
        }
        finally
        {
            IsBusy = false;
        }

        // Read again whatever happened, so that the list shows what is true.
        await ShowAsync(project, _projectRuns).ConfigureAwait(true);
        return done;
    }

    private static string Text(int? port) => port?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
}
