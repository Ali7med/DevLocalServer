using CommunityToolkit.Mvvm.ComponentModel;
using DevServer.App.Presentation;
using DevServer.App.Resources;
using DevServer.Core.Abstractions;

namespace DevServer.App.ViewModels;

/// <summary>One command that runs with the selected Project (CR-78).</summary>
public sealed partial class ProjectProcessItem : ObservableObject
{
    private readonly Action<ProjectProcessItem, bool> _switched;

    public ProjectProcessItem(ProjectProcess process, bool projectRuns, Action<ProjectProcessItem, bool> switched)
    {
        ArgumentNullException.ThrowIfNull(process);

        Id = process.Id;
        Name = process.Name ?? ProcessText.Name(process.Id);
        Command = process.Command;
        IsOwn = process.IsOwn;
        IsApp = process.IsApp;
        IsRunning = process.IsRunning;
        IsEnded = process is { IsOn: true, IsRunning: false, Command.Length: > 0 } && projectRuns;
        Reason = IsEnded ? process.Reason ?? string.Empty : string.Empty;
        State = process.IsRunning ? Strings.Projects_Processes_Running
            : !process.IsOn ? Strings.Projects_Processes_Off
            : IsEnded ? Strings.Projects_Processes_Ended
            : process.Command.Length == 0 ? string.Empty
            : Strings.Projects_Processes_Waiting;

        // The fields and not the properties: nobody has touched anything yet.
        isOn = process.IsOn;
        text = process.Command;
        _switched = switched;
    }

    public string Id { get; }

    public string Name { get; }

    public string Command { get; }

    public bool IsOwn { get; }

    /// <summary>Whether it is what answers at the Project's address. It cannot be switched off: without it there is no page.</summary>
    public bool IsApp { get; }

    public bool CanSwitch => !IsApp;

    public bool HasCommand => Command.Length > 0;

    public bool IsRunning { get; }

    /// <summary>Whether it should run and does not.</summary>
    public bool IsEnded { get; }

    public string State { get; }

    /// <summary>What it said last, or empty.</summary>
    public string Reason { get; }

    public bool HasReason => Reason.Length > 0;

    [ObservableProperty]
    private bool isOn;

    /// <summary>Whether its command is being changed.</summary>
    [ObservableProperty]
    private bool isEditing;

    [ObservableProperty]
    private string text;

    partial void OnIsOnChanged(bool value) => _switched(this, value);
}
