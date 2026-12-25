using CommunityToolkit.Mvvm.ComponentModel;
using DevServer.App.Presentation;
using DevServer.App.Resources;
using DevServer.App.Services;
using DevServer.Core.Abstractions;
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
        kindName = Type;
    }

    public ProjectId Id { get; }

    public string Name { get; }

    /// <summary>Machine-readable, so left unmirrored (§7.2 rule 12) — see <c>PathText</c>.</summary>
    public string Location { get; }

    public string Type { get; }

    /// <summary>Which mark stands for it.</summary>
    public string IconKey => Type;

    /// <summary>What people call <see cref="Type"/>.</summary>
    [ObservableProperty]
    private string kindName;

    public ProjectOrigin Origin { get; }

    /// <summary>How far the making of it is, or null when nobody is making it (CR-88).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsMaking))]
    [NotifyPropertyChangedFor(nameof(IsNotReady))]
    [NotifyPropertyChangedFor(nameof(IsReady))]
    [NotifyPropertyChangedFor(nameof(CanBeStarted))]
    private ProjectMakingItem? making;

    public bool IsMaking => Making is not null;

    /// <summary>Whether DevServer was closed before it was finished. It is there, and parts of it are not.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsReady))]
    [NotifyPropertyChangedFor(nameof(IsNotReady))]
    [NotifyPropertyChangedFor(nameof(CanBeStarted))]
    private bool isUnfinished;

    /// <summary>
    /// Whether DevServer was closed while it prepared it. Everything of the user's is there, so only starting it
    /// has to wait.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanBeStarted))]
    private bool isHalfPrepared;

    /// <summary>Whether all of it is there, so that it can be started, shared and changed.</summary>
    public bool IsReady => !IsMaking && !IsUnfinished;

    /// <summary>Whether somebody is starting or stopping it at this moment.</summary>
    [ObservableProperty]
    private bool isAtWork;

    /// <summary>Whether a button that starts it belongs here.</summary>
    public bool CanBeStarted => IsReady && !IsRunning && !IsHalfPrepared;

    /// <summary>What it is doing, or what is being done to it right now.</summary>
    [ObservableProperty]
    private string status = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRunning))]
    [NotifyPropertyChangedFor(nameof(CanBeStarted))]
    private ServiceIndicator indicator;

    public bool IsRunning => Indicator is ServiceIndicator.Running;

    /// <summary>
    /// Why the last thing asked of this Project was not done. On the row, because the button that
    /// was pressed is here.
    /// </summary>
    [ObservableProperty]
    private string failure = string.Empty;

    /// <summary>The command <see cref="Failure"/> is about, or empty. What it said is in its log.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLog))]
    private string failedProcess = string.Empty;

    public bool HasLog => FailedProcess.Length > 0;

    /// <summary>More about <see cref="Failure"/> when one of its servers did not start, or null.</summary>
    [ObservableProperty]
    private ServerFailureItem? explanation;

    /// <summary>What can be done about <see cref="Failure"/>, or null.</summary>
    [ObservableProperty]
    private FixItem? fix;

    /// <summary>What went well and is worth knowing, apart from <see cref="Failure"/>.</summary>
    [ObservableProperty]
    private string notice = string.Empty;

    /// <summary>What its first page came to, in one line, or empty.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSite))]
    [NotifyPropertyChangedFor(nameof(SiteWarning))]
    private string siteText = string.Empty;

    public bool HasSite => SiteText.Length > 0;

    /// <summary>Whether something is wrong with it that the user can do something about.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SiteWarning))]
    private bool isSiteWrong;

    /// <summary><see cref="SiteText"/> for a list, where only what is wrong is worth a line.</summary>
    public string SiteWarning => IsSiteWrong ? SiteText : string.Empty;

    [ObservableProperty]
    private bool isCheckingSite;

    /// <summary>What the button beside it does, or empty.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSiteRemedy))]
    private string siteRemedy = string.Empty;

    public bool HasSiteRemedy => SiteRemedy.Length > 0;

    internal SiteFinding? Site { get; private set; }

    /// <summary>Says what came of its first page. Nothing of a Project that does not run: it is about one that did.</summary>
    internal void ShowSite(SiteResult? result)
    {
        result = IsRunning && IsReady ? result : null;
        Site = result?.Finding;
        IsCheckingSite = result is { IsChecking: true };
        IsSiteWrong = Site is { IsProblem: true };
        SiteRemedy = Presentation.SiteText.ButtonOf(Site?.Remedy) ?? string.Empty;
        SiteText = result switch
        {
            { IsChecking: true } => Strings.SiteCheck_Checking,
            { HasFailed: true } => Strings.SiteCheck_NotDone,
            { Finding: { } finding } => Presentation.SiteText.Describe(finding),
            _ => string.Empty,
        };
    }

    /// <summary>
    /// DevServer can bring what it lacks: its folder has a file that describes another environment than the one it
    /// has (CR-69), or something its kind needs is missing.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNotReady))]
    private bool canBuild;

    /// <summary>What is known of what it lacks, or null when nobody looked.</summary>
    internal ProjectReadiness? Readiness { get; private set; }

    /// <summary>Whether <see cref="Readiness"/> is of now, or being found out.</summary>
    internal bool IsLookedAt { get; set; }

    /// <summary>Which look at it is the last one. An earlier one that ends later says nothing any more.</summary>
    internal int LastLook { get; set; }

    /// <summary>What it lacks on this computer, one line for each thing.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNeeds))]
    [NotifyPropertyChangedFor(nameof(IsNotReady))]
    private IReadOnlyList<string> needs = [];

    public bool HasNeeds => Needs.Count > 0;

    /// <summary>Whether it has to be said that it does not run yet on this computer.</summary>
    public bool IsNotReady => IsReady && (CanBuild || HasNeeds);

    /// <summary>What the button that brings it says.</summary>
    [ObservableProperty]
    private string buildText = Strings.Projects_Prepare;

    internal void ApplyReadiness(ProjectReadiness? readiness, bool isDescribed)
    {
        Readiness = readiness;
        CanBuild = isDescribed || readiness is { CanPrepare: true };
        BuildText = isDescribed ? Strings.Projects_Blueprint_Build : Strings.Projects_Prepare;

        // Replaced only for a reason: a screen reader would begin the list again.
        IReadOnlyList<string> needs = [.. (readiness?.Needs ?? []).Select(ReadinessText.Describe)];
        Needs = needs.SequenceEqual(Needs) ? Needs : needs;
    }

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
        Indicator = IndicatorOf(report);
    }

    private static ServiceIndicator IndicatorOf(ProjectReport report) => report.Status switch
    {
        ProjectStatus.Running => ServiceIndicator.Running,
        ProjectStatus.Stopped => ServiceIndicator.Stopped,
        ProjectStatus.Failed => ServiceIndicator.Terminated,
        _ => ServiceIndicator.Unestablished,
    };

    /// <summary>Said after its state, which only knows that nothing of it runs.</summary>
    internal void ApplyUnfinished(bool isLeft)
    {
        IsUnfinished = isLeft;

        if (isLeft)
        {
            (Status, Indicator) = (Strings.Projects_Unfinished_Status, ServiceIndicator.NotRegistered);
        }
    }

    /// <summary>Whether a report says something else than this row does.</summary>
    internal bool IsNews(ProjectReport report) => IndicatorOf(report) != Indicator;

    /// <summary>Says what is being done with it, whichever page began that. True when that changes what can be done here.</summary>
    internal bool Show(ProjectJob? job, DateTimeOffset now, bool takesLong)
    {
        var before = (IsReady, IsAtWork, Making?.CanStop);

        if (job is { IsMaking: true })
        {
            if (Making?.JobId != job.Id)
            {
                Making = new ProjectMakingItem(job, takesLong);
            }

            IsUnfinished = IsHalfPrepared = IsAtWork = false;
            Making!.Show(job, now);
            (Status, Indicator) = (Making.Status, ServiceIndicator.Settling);
        }
        else
        {
            Making = null;
            IsAtWork = job is not null;

            // The page that began it says so itself, and knows what the row said before.
            if (job is not null && _showing == 0)
            {
                (Status, Indicator) = (
                    job.Kind switch
                    {
                        ProjectJobKind.Stop => Strings.Services_Stopping,
                        ProjectJobKind.Restart => Strings.Services_Restarting,
                        _ => Strings.Services_Starting,
                    },
                    ServiceIndicator.Settling);
            }
        }

        return before != (IsReady, IsAtWork, Making?.CanStop);
    }

    /// <summary>How many activities of this page are shown on it.</summary>
    private int _showing;

    /// <summary>
    /// Says on the row what is being done until the result is disposed, which puts back what it said
    /// before. The state it ends in is read from the modules and never assumed.
    /// </summary>
    internal IDisposable Showing(string activity)
    {
        var before = (Status, Indicator);
        _showing++;
        (Status, Indicator) = (activity, ServiceIndicator.Settling);
        return new Activity(() =>
        {
            _showing--;
            (Status, Indicator) = before;
        });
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
