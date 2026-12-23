using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevServer.App.Presentation;
using DevServer.App.Resources;
using DevServer.Core.Abstractions;
using DevServer.Core.Modules.ServiceManager;

namespace DevServer.App.ViewModels;

/// <summary>One service on the overview, with a detail that opens on request.</summary>
public sealed partial class HomeServiceItem(ServiceSubject subject, string packageName) : ServiceRowItem(subject, packageName)
{
    /// <summary>How many Projects are named before the rest is a number.</summary>
    private const int MostNames = 3;

    private ServiceReport? _seen;
    private IReadOnlyList<string> _projects = [];
    private bool _isAnyProject;

    [ObservableProperty]
    private bool isInfoOpen;

    /// <summary>Which Projects are given this version, already worded. Empty where that says nothing.</summary>
    [ObservableProperty]
    private string usedBy = string.Empty;

    /// <summary>The pages that show what is inside it, while it runs.</summary>
    public ObservableCollection<HomeServiceTool> Tools { get; } = [];

    /// <summary>
    /// Whether it was pressed since the page was opened. Such a row stays where it is, because the
    /// next press is often on the same one.
    /// </summary>
    internal bool WasPressed { get; set; }

    /// <summary>Whether it belongs among what is going on, and not among what is merely installed.</summary>
    internal bool IsActive =>
        IsRunning || TerminatedUnexpectedly || Indicator is ServiceIndicator.Settling || Failure.Length > 0 || WasPressed;

    [RelayCommand]
    private void ToggleInfo() => IsInfoOpen = !IsInfoOpen;

    /// <summary>Whether the machine says something else than it did when this row was drawn.</summary>
    internal bool IsNews(ServiceReport report) =>
        _seen is null || _seen.State != report.State || _seen.TerminatedUnexpectedly != report.TerminatedUnexpectedly ||
        _seen.RequirementNotRunning != report.RequirementNotRunning || _seen.IsRegistered != report.IsRegistered;

    /// <summary>Takes a report, and remembers it for <see cref="IsNews"/>.</summary>
    internal void Take(ServiceReport report)
    {
        _seen = report;
        Apply(report);
    }

    /// <param name="projects">The Projects that are given this version.</param>
    /// <param name="isAnyProject">Whether there is a Project at all. Without one nothing is worth saying.</param>
    internal void Uses(IReadOnlyList<string> projects, bool isAnyProject)
    {
        _projects = projects;
        _isAnyProject = isAnyProject;
        ShowUses();
    }

    /// <summary>Words it again, because "nobody uses it" is only said of a version that rests.</summary>
    internal void ShowUses() => UsedBy =
        _projects.Count > MostNames
            ? Strings.Format(nameof(Strings.Home_Services_UsedByMore), string.Join(", ", _projects.Take(MostNames)), _projects.Count - MostNames)
            : _projects.Count > 0
                ? Strings.Format(nameof(Strings.Home_Services_UsedBy), string.Join(", ", _projects))
                : _isAnyProject && !IsActive ? Strings.Home_Services_Unused : string.Empty;

    internal void Offer(IReadOnlyList<WebTool> tools)
    {
        Tools.Clear();

        foreach (var tool in tools)
        {
            Tools.Add(new HomeServiceTool(this, tool));
        }
    }
}

/// <summary>A page that shows what is inside a service.</summary>
public sealed class HomeServiceTool(HomeServiceItem service, WebTool tool)
{
    public HomeServiceItem Service { get; } = service;

    public WebTool Tool { get; } = tool;

    public string Text { get; } = Strings.Format(nameof(Strings.Services_OpenTool), tool.Name);
}
