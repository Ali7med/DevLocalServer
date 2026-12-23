using CommunityToolkit.Mvvm.ComponentModel;
using DevServer.App.Presentation;
using DevServer.App.Services;
using DevServer.Core.Domain;
using DevServer.Core.Modules.ProjectManager;

namespace DevServer.App.ViewModels;

/// <summary>One registered Project, as a row on the Projects screen.</summary>
/// <remarks>
/// A presentation type rather than <see cref="Project"/> bound directly (`14` §7.2 rule 6).
/// Observable, because the assigned Environment, verification and status are all read after
/// the row already exists and must not replace the selection when they arrive.
/// </remarks>
public sealed partial class ProjectListItem : ObservableObject
{
    public ProjectListItem(Project project)
    {
        ArgumentNullException.ThrowIfNull(project);

        Id = project.Id;
        Name = project.Name;
        Location = project.Location;
        Type = project.Type.Value;
        Origin = project.Origin;
    }

    public ProjectId Id { get; }

    public string Name { get; }

    /// <summary>Machine-readable, so left unmirrored (§7.2 rule 12) — see <c>PathText</c>.</summary>
    public string Location { get; }

    public string Type { get; }

    public ProjectOrigin Origin { get; }

    /// <summary>What it is doing, or what is being done to it right now.</summary>
    [ObservableProperty]
    private string status = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRunning))]
    private ServiceIndicator indicator;

    public bool IsRunning => Indicator is ServiceIndicator.Running;

    /// <summary>
    /// Why the last thing asked of this Project was not done. On the row, because the button that
    /// was pressed is here.
    /// </summary>
    [ObservableProperty]
    private string failure = string.Empty;

    /// <summary>What can be done about <see cref="Failure"/>, or null.</summary>
    [ObservableProperty]
    private FixItem? fix;

    /// <summary>What went well and is worth knowing, apart from <see cref="Failure"/>.</summary>
    [ObservableProperty]
    private string notice = string.Empty;

    /// <summary>Its folder has a file that describes another environment than the one it has (CR-69).</summary>
    [ObservableProperty]
    private bool canBuild;

    [ObservableProperty]
    private bool isBuilding;

    [ObservableProperty]
    private bool isSharing;

    [ObservableProperty]
    private string assignedEnvironmentName = string.Empty;

    [ObservableProperty]
    private bool hasAssignedEnvironment;

    [ObservableProperty]
    private bool isVerified;

    [ObservableProperty]
    private bool requirementsSatisfied;

    [ObservableProperty]
    private IReadOnlyList<string> unmetRequirements = [];

    /// <summary>Where the browser finds this Project, or null when nothing serves it (CR-53).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AddressText))]
    [NotifyPropertyChangedFor(nameof(HasAddress))]
    private Uri? address;

    /// <summary>Where others open it while it is shared, or null.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SharedText))]
    [NotifyPropertyChangedFor(nameof(IsShared))]
    private Uri? sharedAddress;

    public string SharedText => SharedAddress?.AbsoluteUri ?? string.Empty;

    public bool IsShared => SharedAddress is not null;

    public string AddressText => Address?.AbsoluteUri ?? string.Empty;

    public bool HasAddress => Address is not null;

    public void ApplyStatus(ProjectReport report)
    {
        ArgumentNullException.ThrowIfNull(report);

        Status = ProjectText.Status(report.Status);
        Indicator = report.Status switch
        {
            ProjectStatus.Running => ServiceIndicator.Running,
            ProjectStatus.Stopped => ServiceIndicator.Stopped,
            ProjectStatus.Failed => ServiceIndicator.Terminated,
            _ => ServiceIndicator.Unestablished,
        };
    }

    /// <summary>
    /// Says on the row what is being done until the result is disposed, which puts back what it said
    /// before. The state it ends in is read from the modules and never assumed.
    /// </summary>
    internal IDisposable Showing(string activity)
    {
        var before = (Status, Indicator);
        (Status, Indicator) = (activity, ServiceIndicator.Settling);
        return new Activity(() => (Status, Indicator) = before);
    }

    private sealed class Activity(Action end) : IDisposable
    {
        public void Dispose() => end();
    }

    /// <summary>Whether this row is already about <paramref name="project"/>, exactly as it is now.</summary>
    internal bool Shows(Project project) =>
        Id == project.Id && Name == project.Name && Location == project.Location && Type == project.Type.Value;

    /// <summary>The assigned Environment, for the list that offers another one.</summary>
    public EnvironmentId? AssignedEnvironmentId { get; private set; }

    public void ApplyAssignedEnvironment(EnvironmentId? id, string? name)
    {
        AssignedEnvironmentId = name is null ? null : id;
        HasAssignedEnvironment = name is not null;
        AssignedEnvironmentName = name ?? string.Empty;
    }

    /// <summary>What was found out earlier may no longer be so.</summary>
    internal void ForgetVerification()
    {
        IsVerified = false;
        RequirementsSatisfied = false;
        UnmetRequirements = [];
    }

    public void ApplyVerification(ProjectRequirementReport report)
    {
        ArgumentNullException.ThrowIfNull(report);

        IsVerified = true;
        RequirementsSatisfied = report.IsSatisfied;
        UnmetRequirements = [.. report.Unmet.Select(UnmetText.Describe)];
    }
}
