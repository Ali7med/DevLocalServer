using CommunityToolkit.Mvvm.ComponentModel;
using DevServer.App.Presentation;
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

    [ObservableProperty]
    private string status = string.Empty;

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

    public string AddressText => Address?.AbsoluteUri ?? string.Empty;

    public bool HasAddress => Address is not null;

    public void ApplyStatus(ProjectReport report) => Status = ProjectText.Status(report.Status);

    public void ApplyAssignedEnvironment(string? name)
    {
        HasAssignedEnvironment = name is not null;
        AssignedEnvironmentName = name ?? string.Empty;
    }

    public void ApplyVerification(ProjectRequirementReport report)
    {
        ArgumentNullException.ThrowIfNull(report);

        IsVerified = true;
        RequirementsSatisfied = report.IsSatisfied;
        UnmetRequirements = [.. report.Unmet.Select(UnmetText.Describe)];
    }
}
