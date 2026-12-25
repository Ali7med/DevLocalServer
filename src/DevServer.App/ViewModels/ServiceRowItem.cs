using CommunityToolkit.Mvvm.ComponentModel;
using DevServer.App.Presentation;
using DevServer.App.Resources;
using DevServer.App.Services;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.ServiceManager;
using DevServer.Core.Results;
using Microsoft.Extensions.Logging;

namespace DevServer.App.ViewModels;

/// <summary>One installed service, as the overview and the services page both show it.</summary>
/// <remarks>
/// Shared so that the two pages cannot say different things about one service. Everything here
/// comes from an applied report, never from what this application last asked for.
/// </remarks>
public abstract partial class ServiceRowItem : ObservableObject
{
    private const string PortName = "port";

    protected ServiceRowItem(ServiceSubject subject, string packageName)
    {
        ArgumentNullException.ThrowIfNull(subject);

        Subject = subject;
        PackageName = packageName;
        IconKey = subject.Installation.PackageId.Value;
        Version = subject.Installation.Version;
        ServiceName = DevServer.Core.Domain.ServiceName
            .Derive(subject.Installation.PackageId, subject.Installation.Version).Value;

        PortText = IsOutside ? Strings.Services_Outside
            : subject.ConfigurationValues.GetValueOrDefault(PortName) is { Length: > 0 } port
            ? Strings.Format(nameof(Strings.Services_Port), port)
            : string.Empty;
    }

    public ServiceSubject Subject { get; }

    /// <summary>Whether somebody else installed it and Windows runs it, so that Windows asks before it is started or stopped (CR-107).</summary>
    public bool IsOutside => Subject.Installation.Outside is not null;

    public string PackageName { get; }

    /// <summary>The Package's identifier, which picks its mark. A name is translated and this is not.</summary>
    public string IconKey { get; }

    public string Version { get; }

    /// <summary>Which one it is, in one line. The name first in both languages, or an Arabic line would turn the two around.</summary>
    public string Label => $"\u200E{PackageName} {Version}\u200E";

    /// <summary>The name it is registered under.</summary>
    public string ServiceName { get; }

    /// <summary>The port it listens on, or empty when it has none.</summary>
    public string PortText { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRunning))]
    [NotifyPropertyChangedFor(nameof(TerminatedUnexpectedly))]
    [NotifyPropertyChangedFor(nameof(RequirementNotRunning))]
    private ServiceIndicator indicator;

    /// <summary>The machine's own word for the state, or what is being done to it right now.</summary>
    [ObservableProperty]
    private string state = string.Empty;

    [ObservableProperty]
    private string startType = string.Empty;

    [ObservableProperty]
    private string startedBy = string.Empty;

    [ObservableProperty]
    private bool isRegistered;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNotices))]
    private IReadOnlyList<string> notices = [];

    /// <summary>
    /// Why the last start or stop did not do what was asked. On the row and not at the top of the
    /// page, because the button that was pressed is here.
    /// </summary>
    [ObservableProperty]
    private string failure = string.Empty;

    /// <summary>What can be done about <see cref="Failure"/>, or null.</summary>
    [ObservableProperty]
    private FixItem? fix;

    /// <summary>More about <see cref="Failure"/> when that is that it did not start, or null.</summary>
    [ObservableProperty]
    private ServerFailureItem? explanation;

    /// <summary>What the last control reported, for whoever looks for a fix.</summary>
    internal IReadOnlyList<Problem> LastProblems { get; private set; } = [];

    /// <summary>Whether a start failed, and nobody has looked yet for what the server said about it.</summary>
    private bool _isStartUnexplained;

    public bool HasNotices => Notices.Count > 0;

    /// <summary>Whether the machine says it is running, whatever it may be missing.</summary>
    public bool IsRunning => Indicator is ServiceIndicator.Running or ServiceIndicator.Impaired;

    public bool TerminatedUnexpectedly => Indicator is ServiceIndicator.Terminated;

    public bool RequirementNotRunning => Indicator is ServiceIndicator.Impaired;

    public void Apply(ServiceReport report)
    {
        ArgumentNullException.ThrowIfNull(report);

        Indicator = Indicate(report);
        State = ServiceText.State(report.State);
        StartType = ServiceText.StartType(report.StartType);
        StartedBy = Describe(report);
        IsRegistered = report.IsRegistered;

        // One line per kind of problem: the same sentence twice says nothing more.
        Notices = [.. report.Problems.DistinctBy(problem => problem.Code).Select(ProblemText.Describe)];

        // It runs again, or was stopped: why it had ended is no longer about it.
        if (_isEndExplained && !report.TerminatedUnexpectedly)
        {
            _isEndExplained = false;
            (Failure, Explanation, LastProblems) = (string.Empty, null, []);
        }
    }

    /// <summary>Whether what is said is why it ended by itself, and not the answer to something the user pressed.</summary>
    private bool _isEndExplained;

    /// <summary>
    /// Starts or stops this service, saying so on the row while it happens and afterwards when it
    /// did not work. A report is read again later and no longer holds the reason, so it is kept.
    /// </summary>
    internal async Task ControlAsync(string activity, bool shouldRun, Func<Task<ServiceReport>> control, ILogger log)
    {
        Failure = string.Empty;
        Fix = null;
        Explanation = null;
        LastProblems = [];
        Indicator = ServiceIndicator.Settling;
        State = activity;

        try
        {
            var report = await control().ConfigureAwait(true);
            Apply(report);

            var error = report.Problems.FirstOrDefault(problem => problem.Severity >= ProblemSeverity.Error);

            if (error is not null || report.IsRunning != shouldRun)
            {
                Failure = (error ?? report.Problems.FirstOrDefault()) is { } reason
                    ? ProblemText.Describe(reason)
                    : Strings.Services_ControlFailed;
                LastProblems = report.Problems;
                _isStartUnexplained = shouldRun;
            }
        }
        catch (OperationCanceledException)
        {
            // Stopped by the user. The caller reads every state again, and that says where it got to.
        }
        catch (Exception ex)
        {
            log.LogError(ex, "A service control did not complete for {Service}", ServiceName);
            Failure = Strings.Services_ControlFailed;
        }
    }

    /// <summary>
    /// Looks for a fix: for a control that failed, or for a service that runs without what it needs.
    /// </summary>
    internal async Task OfferAsync(IFixes fixes)
    {
        ArgumentNullException.ThrowIfNull(fixes);

        // Once for each attempt: a page asks again and again, and what the server said does not change.
        if (_isStartUnexplained && Failure.Length > 0)
        {
            _isStartUnexplained = false;
            var attempt = LastProblems;

            if (await ServerFailureItem.ForAsync(fixes, attempt, Subject).ConfigureAwait(true) is { } known && ReferenceEquals(attempt, LastProblems))
            {
                Explanation = known;
                Failure = known.Text;
            }
        }

        // One that ran and then ended is explained in the same way, though nobody pressed anything.
        if (TerminatedUnexpectedly && Failure.Length == 0 && !_isEndExplained)
        {
            _isEndExplained = true;
            Problem[] ended = [Problem.Error(ProblemCodes.ServiceTerminatedUnexpectedly, ServiceName)];

            if (await ServerFailureItem.ForAsync(fixes, ended, Subject, hasRun: true).ConfigureAwait(true) is { } known && TerminatedUnexpectedly && Failure.Length == 0)
            {
                (LastProblems, Explanation, Failure) = (ended, known, known.Text);
            }
        }

        IReadOnlyList<Problem> problems = Failure.Length > 0 ? LastProblems
            : RequirementNotRunning ? [Problem.Warning(ProblemCodes.ServiceRequirementNotRunning, ServiceName)]
            : [];

        Fix = problems.Count > 0
            ? await fixes.ForAsync(problems, new ProblemContext { Service = Subject }).ConfigureAwait(true)
            : null;
    }

    /// <summary>Applies the fix, and says here when it did not work.</summary>
    /// <returns>Whether it is done, so that what failed can be tried again.</returns>
    internal async Task<bool> ApplyFixAsync(IFixes fixes, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(fixes);

        if (Fix is not { } chosen)
        {
            return false;
        }

        var before = (Indicator, State);
        Failure = string.Empty;
        Explanation = null;
        (Indicator, State) = (ServiceIndicator.Settling, chosen.Doing);

        var reason = await fixes.ApplyAsync(chosen, activity => State = activity, cancellationToken).ConfigureAwait(true);
        (Indicator, State) = before;
        Failure = reason ?? string.Empty;

        return reason is null;
    }


    /// <summary>The colour of a row: what the machine said, corrected by what this application knows.</summary>
    /// <remarks>
    /// Two corrections. A service that died after being started here is "stopped" to the machine,
    /// which does not know anybody expected otherwise (CR-34). One that runs without something it
    /// requires is "running" and will still fail every request (CR-40).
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
                _ => ServiceIndicator.Unestablished,
            };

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

    /// <summary>What a screen reader says of the row.</summary>
    public override string ToString() => $"{PackageName} {Version}";
}
