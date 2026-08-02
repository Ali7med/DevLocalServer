using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevServer.App.Presentation;
using DevServer.App.Resources;
using DevServer.Core.Domain;
using DevServer.Core.Modules.ServiceManager;

namespace DevServer.App.ViewModels;

/// <summary>
/// One controllable service, as a line on the overview.
/// </summary>
/// <remarks>
/// <para>
/// A second row type rather than <see cref="ServiceListItem"/> reused, and the difference
/// is what the two screens are for. The services screen shows one selected service in
/// full, below the list; the overview has no detail pane, so the row carries its own
/// disclosure and the light that lets a user scan ten of them without reading any.
/// </para>
/// <para>
/// <b>The light is a value, not a colour.</b> <see cref="Indicator"/> is a
/// <see cref="ServiceIndicator"/> and the view decides what it looks like — a ViewModel
/// naming a brush would have crossed into the View layer (`14` §7.2 rule 2), and a light
/// whose meaning lived in a XAML trigger would be a rule nothing could test.
/// </para>
/// <para>
/// Observable rather than replaced wholesale, for the reason <see cref="ServiceListItem"/>
/// gives: a service changes state while the screen is open, and a row replaced on every
/// refresh would close whatever the user had just opened.
/// </para>
/// </remarks>
public sealed partial class HomeServiceItem : ObservableObject
{
    public HomeServiceItem(ServiceSubject subject, string packageName)
    {
        ArgumentNullException.ThrowIfNull(subject);

        Subject = subject;
        PackageName = packageName;
        Version = subject.Installation.Version;
        ServiceName = DevServer.Core.Domain.ServiceName
            .Derive(subject.Installation.PackageId, subject.Installation.Version).Value;
    }

    /// <summary>What a stop acts on: the installed version and its configuration.</summary>
    public ServiceSubject Subject { get; }

    /// <summary>The Package's display name, already resolved by the catalog.</summary>
    public string PackageName { get; }

    /// <summary>The installed version. Machine-readable and left alone (§7.2 rule 12).</summary>
    public string Version { get; }

    /// <summary>The derived name Windows holds it under (CR-34 consequence 2).</summary>
    public string ServiceName { get; }

    /// <summary>
    /// What the light beside this row is allowed to say.
    /// </summary>
    /// <remarks>
    /// Set only from an applied report. It starts at
    /// <see cref="ServiceIndicator.Unestablished"/> so a row that somehow reached the
    /// screen before the machine answered says exactly that, rather than showing the
    /// colour of whichever member happened to be zero.
    /// </remarks>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRunning))]
    private ServiceIndicator indicator;

    /// <summary>What the machine says it is doing, in words.</summary>
    /// <remarks>
    /// Printed beside the light and never replaced by it. `11` forbids meaning carried by
    /// colour alone, and this is the carrier — the light only makes it findable at a
    /// glance.
    /// </remarks>
    [ObservableProperty]
    private string state = string.Empty;

    /// <summary>When Windows will start it, in the user's terms.</summary>
    [ObservableProperty]
    private string startType = string.Empty;

    /// <summary>What this application knows about who asked for the start. Empty when nobody did.</summary>
    [ObservableProperty]
    private string startedBy = string.Empty;

    /// <summary>What was reported about it, one sentence each.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNotices))]
    private IReadOnlyList<string> notices = [];

    /// <summary>Whether the row's own detail is showing.</summary>
    /// <remarks>
    /// Per row rather than per screen, so opening one does not close another — the
    /// question a user asks here is "why is that one like that", and answering it should
    /// not cost them the row they were comparing it against.
    /// </remarks>
    [ObservableProperty]
    private bool isInfoOpen;

    /// <summary>Whether anything was reported about it.</summary>
    public bool HasNotices => Notices.Count > 0;

    /// <summary>Whether the machine says it is running right now.</summary>
    /// <remarks>
    /// <para>
    /// Derived from <see cref="Indicator"/> rather than kept beside it, so the light and
    /// the answer to "is there anything to stop" cannot disagree.
    /// </para>
    /// <para>
    /// <see cref="ServiceIndicator.Impaired"/> counts, and leaving it out would have been
    /// the quiet defect in adding it: a service running without something it requires is
    /// still running, and a "stop everything" that skipped it would leave a server holding
    /// its port while the screen reported nothing left to stop.
    /// </para>
    /// </remarks>
    public bool IsRunning => Indicator is ServiceIndicator.Running or ServiceIndicator.Impaired;

    /// <summary>Opens or closes this row's detail.</summary>
    /// <remarks>
    /// A command rather than a handler in the view, so the affordance is bindable and the
    /// view goes on deciding nothing (§7.2 rule 1).
    /// </remarks>
    [RelayCommand]
    private void ToggleInfo() => IsInfoOpen = !IsInfoOpen;

    /// <summary>Takes on everything a fresh report says.</summary>
    public void Apply(ServiceReport report)
    {
        ArgumentNullException.ThrowIfNull(report);

        Indicator = Indicate(report);
        State = ServiceText.State(report.State);
        StartType = ServiceText.StartType(report.StartType);
        StartedBy = Describe(report);

        Notices = [.. report.Problems
            .Select(problem => problem.Code)
            .Distinct(StringComparer.Ordinal)
            .Select(code => ProblemText.Describe(report.Problems.First(p => p.Code == code)))];
    }

    /// <summary>Which light this report earns.</summary>
    /// <remarks>
    /// <para>
    /// An unexpected termination outranks everything, because it is the one thing on this
    /// row the machine cannot tell the user: the Service Control Manager reports Stopped
    /// and does not know that this application started it and expected otherwise
    /// (CR-34 consequence 4).
    /// </para>
    /// <para>
    /// An unmet requirement outranks <see cref="ServiceIndicator.Running"/> for the same
    /// reason and one step down (CR-40 consequence 1): the machine is right that the
    /// service is running, and a green dot beside it would have this screen say a site is
    /// working while every dynamic request on it fails. What is corrected is the
    /// conclusion, not the state, so the word beside the light still reads "running".
    /// </para>
    /// <para>
    /// <b>The last arm is "unknown", not "stopped".</b> Every member of
    /// <see cref="ServiceRunState"/> is named here, so the only thing that can reach the
    /// last arm is a member added later — and a light that quietly called it stopped would
    /// be this screen asserting a state nobody established.
    /// </para>
    /// </remarks>
    private static ServiceIndicator Indicate(ServiceReport report) =>
        report.TerminatedUnexpectedly
            ? ServiceIndicator.Terminated
            : report.State switch
            {
                ServiceRunState.Running when report.RequirementNotRunning => ServiceIndicator.Impaired,
                ServiceRunState.Running => ServiceIndicator.Running,
                ServiceRunState.Starting or ServiceRunState.Stopping => ServiceIndicator.Settling,
                ServiceRunState.Stopped => ServiceIndicator.Stopped,
                ServiceRunState.NotRegistered => ServiceIndicator.NotRegistered,
                ServiceRunState.Unknown => ServiceIndicator.Unestablished,
                _ => ServiceIndicator.Unestablished,
            };

    /// <summary>Who asked for the start, in a sentence, or nothing.</summary>
    /// <remarks>
    /// The same answer <see cref="ServiceListItem"/> gives, because it is the same fact:
    /// CR-16 records who asked, and a developer who finds a server running wants to know
    /// whether it was them, a Project, or Windows at boot — the third being the case where
    /// this says nothing, which is itself the answer.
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
