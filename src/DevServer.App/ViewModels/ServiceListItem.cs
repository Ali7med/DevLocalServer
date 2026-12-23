using CommunityToolkit.Mvvm.ComponentModel;
using DevServer.App.Presentation;
using DevServer.App.Resources;
using DevServer.Core.Domain;
using DevServer.Core.Modules.ServiceManager;

namespace DevServer.App.ViewModels;

/// <summary>
/// One controllable service, as a row on the services screen.
/// </summary>
/// <remarks>
/// <para>
/// A presentation type rather than a <see cref="ServiceReport"/> bound directly
/// (`14` §7.2 rule 6). Every word here is already resolved, so the view binds text and the
/// report keeps carrying codes.
/// </para>
/// <para>
/// Observable rather than replaced wholesale, unlike most of this layer's row types. A
/// service changes state while the screen is open — that is the point of the screen — and
/// replacing the row on every refresh would take the selection with it, so the user would
/// lose their place every time they pressed start.
/// </para>
/// <para>
/// <b>It holds the subject as well as the words.</b> Starting and stopping need the
/// installation record and the configuration values the service was declared with, and
/// carrying them on the row is what lets the commands act on the selection without the
/// screen re-deriving what the selection <em>was</em> from what it is now showing.
/// </para>
/// </remarks>
public sealed partial class ServiceListItem : ObservableObject
{
    public ServiceListItem(ServiceSubject subject, string packageName)
    {
        Subject = subject;
        PackageName = packageName;
        Version = subject.Installation.Version;
        ServiceName = DevServer.Core.Domain.ServiceName
            .Derive(subject.Installation.PackageId, subject.Installation.Version).Value;
    }

    /// <summary>The folder it publishes, for a web server. Empty for anything else.</summary>
    public string RootFolder => Subject.ConfigurationValues.GetValueOrDefault(PackagesViewModel.RootFolderName) ?? string.Empty;

    public bool HasRootFolder => RootFolder.Length > 0;

    /// <summary>What a command acts on: the installed version and its configuration.</summary>
    public ServiceSubject Subject { get; }

    /// <summary>The Package's display name, already resolved.</summary>
    public string PackageName { get; }

    /// <summary>The installed version. Machine-readable and left alone (§7.2 rule 12).</summary>
    public string Version { get; }

    /// <summary>
    /// The derived name Windows holds it under.
    /// </summary>
    /// <remarks>
    /// Shown rather than hidden, because it is the string a developer types into the
    /// Services applet when they want to see the entry for themselves — which is the
    /// property CR-34 consequence 2 derives the name to give them.
    /// </remarks>
    public string ServiceName { get; }

    [ObservableProperty]
    private string state = string.Empty;

    [ObservableProperty]
    private string startType = string.Empty;

    /// <summary>Whether the machine says it is running right now.</summary>
    [ObservableProperty]
    private bool isRunning;

    /// <summary>Whether Windows holds an entry for it at all.</summary>
    [ObservableProperty]
    private bool isRegistered;

    /// <summary>
    /// Whether it was started here and has since stopped on its own.
    /// </summary>
    /// <remarks>
    /// A flag of its own so the view can mark the row, rather than a sentence buried among
    /// the notices. CR-34 consequence 4: a screen saying "running" over a service that died
    /// silently is worse than one that never started, and the correction has to be as
    /// visible as the claim it replaces.
    /// </remarks>
    [ObservableProperty]
    private bool terminatedUnexpectedly;

    /// <summary>
    /// Whether it is running while a service its Package requires is not.
    /// </summary>
    /// <remarks>
    /// CR-40 consequence 1, and a flag rather than a notice buried in the detail pane for
    /// the reason <see cref="TerminatedUnexpectedly"/> is one: the row already says
    /// "running", which is true and is the part that misleads. A user who reads only the
    /// list would take it for a working site and meet the tool's own error instead of this
    /// application's. The sentence is still in <see cref="Notices"/> as well — this is what
    /// lets the list say it without the row being selected.
    /// </remarks>
    [ObservableProperty]
    private bool requirementNotRunning;

    /// <summary>What this application knows about who asked for the start. Empty when nobody did.</summary>
    [ObservableProperty]
    private string startedBy = string.Empty;

    /// <summary>What was reported about it, one sentence each.</summary>
    [ObservableProperty]
    private IReadOnlyList<string> notices = [];

    /// <summary>Whether anything is worth reading below the state.</summary>
    public bool HasNotices => Notices.Count > 0;

    /// <summary>Takes on everything a fresh report says.</summary>
    /// <remarks>
    /// Applied to the existing row rather than producing a new one, so a refresh that runs
    /// while the user is looking at a row does not move the selection out from under them.
    /// </remarks>
    public void Apply(ServiceReport report)
    {
        ArgumentNullException.ThrowIfNull(report);

        State = ServiceText.State(report.State);
        StartType = ServiceText.StartType(report.StartType);
        IsRunning = report.IsRunning;
        IsRegistered = report.IsRegistered;
        TerminatedUnexpectedly = report.TerminatedUnexpectedly;
        RequirementNotRunning = report.RequirementNotRunning;
        StartedBy = Describe(report);

        Notices = [.. report.Problems
            .Select(problem => problem.Code)
            .Distinct(StringComparer.Ordinal)
            .Select(code => ProblemText.Describe(report.Problems.First(p => p.Code == code)))];

        OnPropertyChanged(nameof(HasNotices));
    }

    /// <summary>
    /// Who asked for the start, in a sentence, or nothing.
    /// </summary>
    /// <remarks>
    /// CR-16 records who asked; this is where that record becomes visible. A developer who
    /// finds a server running wants to know whether they started it, whether a Project did,
    /// or whether Windows did at boot — and the third is the case where this says nothing,
    /// which is itself the answer.
    /// </remarks>
    private static string Describe(ServiceReport report)
    {
        if (report.StartedBy is not { } requester || report.StartedAt is not { } at)
        {
            return string.Empty;
        }

        return requester.Kind == ServiceRequesterKind.Project
            ? Strings.Format("Services_StartedBy_Project", requester.Reference)
            : Strings.Format("Services_StartedBy_Person", at.ToLocalTime().ToString("t", null));
    }
}
