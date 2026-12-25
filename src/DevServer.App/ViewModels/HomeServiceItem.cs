using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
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

    /// <summary>Which Projects are given this version, already worded. Empty where that says nothing.</summary>
    [ObservableProperty]
    private string usedBy = string.Empty;

    /// <summary>The pages that show what is inside it, while it runs.</summary>
    public ObservableCollection<HomeServiceTool> Tools { get; } = [];

    /// <summary>Whether a newer one of the same release line is installed beside it.</summary>
    internal bool IsOlder { get; set; }

    /// <summary>What its button says beside the version: whom it is for, or that it is for nobody.</summary>
    [ObservableProperty]
    private string restingNote = string.Empty;

    /// <summary>What its button does, in full, for the pointer and for a screen reader.</summary>
    [ObservableProperty]
    private string startText = string.Empty;

    /// <summary>Whether it has more to say than that it can be started.</summary>
    internal bool IsActive =>
        IsRunning || TerminatedUnexpectedly || Indicator is ServiceIndicator.Settling || Failure.Length > 0;

    /// <summary>Whether something is wrong with it, which the strip under the projects says in full.</summary>
    public bool IsTroubled => TerminatedUnexpectedly || RequirementNotRunning || Failure.Length > 0;

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);

        if (e.PropertyName is nameof(Indicator) or nameof(Failure))
        {
            base.OnPropertyChanged(new PropertyChangedEventArgs(nameof(IsTroubled)));
        }
    }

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

    private void ShowUses()
    {
        var names = _projects.Count > MostNames
            ? Strings.Format(nameof(Strings.Home_Services_NamesMore), string.Join(", ", _projects.Take(MostNames)), _projects.Count - MostNames)
            : string.Join(", ", _projects);

        UsedBy = names.Length > 0 ? Strings.Format(nameof(Strings.Home_Services_UsedBy), names) : string.Empty;

        // A button has room for one name. Whoever wants the others points at it.
        RestingNote = _projects.Count switch
        {
            0 when IsOlder => Strings.Home_Services_Older,
            0 => _isAnyProject ? Strings.Home_Services_Unused : string.Empty,
            1 => _projects[0],
            _ => Strings.Format(nameof(Strings.Home_Services_NamesMore), _projects[0], _projects.Count - 1),
        };

        StartText = string.Join(
            Environment.NewLine,
            new[] { Strings.Format(nameof(Strings.Home_Services_Start), PackageName, Version), PortText, UsedBy }.Where(line => line.Length > 0));
    }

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
