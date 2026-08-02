using DevServer.Core.Domain;
using DevServer.Core.Results;

namespace DevServer.Core.Modules.ServiceManager;

/// <summary>
/// The Service Manager's published contract (`14` §6.3, §6.13).
/// </summary>
/// <remarks>
/// <para>
/// <b>A leaf.</b> `02` draws no edge out of this module and §6.11 draws none either — its
/// permitted edge set is empty, and everything it needs about a Package arrives as an
/// argument. That is not a restriction it works around: an installation record and the
/// configuration values that go with it are what a caller already holds, and reaching for
/// the Version Manager to look them up would create the first edge out of a module the
/// architecture keeps edge-free on purpose.
/// </para>
/// <para>
/// <b>A service here is a registered Windows service</b> (CR-3), not a child process. It
/// may start at boot if the user set it to, and it goes on running after this application
/// closes — which is why CR-4 revision 2 leaves it alone at exit and why nothing in this
/// contract is called at shutdown.
/// </para>
/// <para>
/// <b>Nothing starts implicitly</b> (CR-16). There is no method here that a Project being
/// opened, selected or registered could reach; every start is asked for, and every start
/// records <em>who asked</em> — see <see cref="ServiceStartRequest.RequestedBy"/>. That
/// record is what makes "stop only what this started" a property of this module rather than
/// a convention observed by its callers (CR-4).
/// </para>
/// <para>
/// <b>The host is watched, not trusted to be alive</b> (CR-34 consequence 4).
/// <see cref="ServiceReport.TerminatedUnexpectedly"/> is answered by comparing what this
/// application asked for against what the machine says now — because a screen reporting
/// "running" over a service that died silently is worse than one that never started.
/// </para>
/// <para>
/// <b>It does not register or deregister.</b> Those are acts of an installation and a
/// removal (CR-3(a), CR-3(b)), performed through the elevated helper by the operation that
/// owns them. A Service Manager that registered would be a module reaching into the middle
/// of the Package Manager's Rule 6 pipeline, without its approval and without its restore
/// point.
/// </para>
/// </remarks>
public interface IServiceOperations
{
    /// <summary>What one installed version's service is doing, right now.</summary>
    /// <remarks>
    /// <para>
    /// Read from the machine on every call rather than from anything held here. The Service
    /// Control Manager is the authority on whether a service is running, and a cached answer
    /// is exactly how a screen comes to say "running" about something that stopped.
    /// </para>
    /// <para>
    /// <b>It cannot answer <see cref="ServiceReport.RequirementNotRunning"/></b>, which is
    /// always false here. That condition is a relationship between two installations
    /// (CR-40 consequence 1) and one subject does not carry the other — so a caller showing
    /// a list re-reads the list, rather than refreshing the one row it just acted on.
    /// </para>
    /// </remarks>
    Task<ServiceReport> StatusAsync(ServiceSubject subject, CancellationToken cancellationToken = default);

    /// <summary>The same question asked of several installed versions.</summary>
    /// <remarks>
    /// <para>
    /// A member of its own rather than a loop at the caller, so a screen listing every
    /// installed Package makes one call and the order of the answers matches the order of the
    /// question. Reports in the order the subjects were given, one per subject including the
    /// ones that declare no service — an absent row would read as a Package that failed to
    /// report rather than one that has nothing to report.
    /// </para>
    /// <para>
    /// <b>It answers one thing the single-subject overload cannot</b>, and this is the
    /// reason a caller should prefer it. CR-40 consequence 1: two services now have to be
    /// started rather than one, so a service that is running while a service its declaration
    /// requires is not carries
    /// <see cref="Results.ProblemCodes.ServiceRequirementNotRunning"/>. That fact is about
    /// two installations at once and cannot be established from either of them alone — so a
    /// caller that controls one service and then re-reads only that one is holding a row
    /// that has forgotten the notice. Re-read the list.
    /// </para>
    /// </remarks>
    Task<IReadOnlyList<ServiceReport>> StatusAsync(
        IReadOnlyList<ServiceSubject> subjects,
        CancellationToken cancellationToken = default);

    /// <summary>Starts the service, and waits for the evidence its declaration names.</summary>
    /// <remarks>
    /// Returns when the tool is serving, when the declared bound has passed, or when the
    /// start was refused — and the three are distinguishable in the report. A start that
    /// returned as soon as the Service Control Manager accepted it would report Running about
    /// a database that has not finished opening its files.
    /// </remarks>
    Task<ServiceReport> StartAsync(ServiceStartRequest request, CancellationToken cancellationToken = default);

    /// <summary>Stops the service, bounded.</summary>
    /// <remarks>
    /// A service that has not stopped within the bound is reported and left alone; it is
    /// never terminated to force the issue, because an abruptly killed database server is the
    /// partially written state Rule 13 exists to prevent (`14` §15.4).
    /// </remarks>
    Task<ServiceReport> StopAsync(ServiceSubject subject, CancellationToken cancellationToken = default);

    /// <summary>Stops the service and starts it again.</summary>
    /// <remarks>
    /// One member rather than two calls at the caller, because the two halves have to be
    /// ordered and the failure between them has to be reported: a restart whose stop failed
    /// must not go on to start something that never stopped, and a caller writing the
    /// sequence itself is a caller that will eventually get that wrong.
    /// </remarks>
    Task<ServiceReport> RestartAsync(ServiceStartRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// Every service this application started during this session, and who asked for each.
    /// </summary>
    /// <remarks>
    /// <para>
    /// CR-4's fact, established at the start rather than reconstructed at the end. What makes
    /// "stop only what this started" checkable is that this list exists and is the only thing
    /// that answers the question.
    /// </para>
    /// <para>
    /// <b>Shutdown does not read it, and that is CR-4 revision 2.</b> A registered service
    /// outlives the application: Windows owns its lifetime and its start type belongs to the
    /// user, so stopping it because a window closed would overrule a choice the operating
    /// system records as theirs. The list is for telling the user what they have running, and
    /// for a Project that wants to stop what it started.
    /// </para>
    /// </remarks>
    IReadOnlyList<StartedService> StartedInThisSession();
}

/// <summary>
/// Which installed version's service is being asked about.
/// </summary>
/// <remarks>
/// The installation record and the configuration values arrive together because the
/// declaration substitutes one into the other: a service's command line names
/// <c>{root}</c> from the record and <c>{port}</c> from the configuration, and a subject
/// carrying only one of them would describe a service nobody could start.
/// </remarks>
public sealed record ServiceSubject
{
    /// <summary>The installed version. Supplies identity, version and installed root.</summary>
    public required InstallationRecord Installation { get; init; }

    /// <summary>
    /// That installation's configuration, as the Configuration Manager holds it.
    /// </summary>
    /// <remarks>
    /// Passed in rather than read here, for the reason every other projection in this
    /// solution is handed its values: a module that read package configuration would be a
    /// module with an edge, and this one is a leaf.
    /// </remarks>
    public IReadOnlyDictionary<string, string> ConfigurationValues { get; init; } =
        new Dictionary<string, string>(StringComparer.Ordinal);
}

/// <summary>A request to start a service, and the record of who asked.</summary>
public sealed record ServiceStartRequest
{
    public required ServiceSubject Subject { get; init; }

    /// <summary>
    /// Who asked. Required, and required for a reason.
    /// </summary>
    /// <remarks>
    /// There is no default. CR-16 says a service starts because somebody asked it to, and a
    /// requester that could be left out would be a start with no answer to "who" — which is
    /// the fact CR-4 needs and the fact a user needs when they find something running they
    /// did not expect.
    /// </remarks>
    public required ServiceRequester RequestedBy { get; init; }
}

/// <summary>Who asked for a service to start.</summary>
/// <remarks>
/// Two kinds and no more. A start is either something a person did on the services screen or
/// something a Project asked for on their behalf, and both are the user's intent expressed
/// once — there is no third case in which this application starts something for reasons of
/// its own, because CR-16 removed it.
/// </remarks>
public sealed record ServiceRequester
{
    public required ServiceRequesterKind Kind { get; init; }

    /// <summary>The Project that asked, when one did. Empty otherwise.</summary>
    public string Reference { get; init; } = string.Empty;

    /// <summary>A person, on the services screen.</summary>
    public static ServiceRequester Person { get; } = new() { Kind = ServiceRequesterKind.Person };

    /// <summary>A Project being started.</summary>
    public static ServiceRequester ForProject(ProjectId projectId) =>
        new() { Kind = ServiceRequesterKind.Project, Reference = projectId.Value };
}

/// <summary>The closed set of things that can ask for a start.</summary>
public enum ServiceRequesterKind
{
    /// <summary>Somebody pressed start.</summary>
    Person = 0,

    /// <summary>A Project was started and this is one of its components.</summary>
    Project = 1,
}

/// <summary>One service this application started, and the circumstances.</summary>
public sealed record StartedService
{
    public required ServiceName Name { get; init; }

    public required PackageId PackageId { get; init; }

    public required string Version { get; init; }

    public required ServiceRequester RequestedBy { get; init; }

    /// <summary>When the start was asked for, from the injected clock (Rule 12).</summary>
    public required DateTimeOffset At { get; init; }
}

/// <summary>What one installed version's service is, and what it is doing.</summary>
/// <remarks>
/// One shape for every answer this module gives, including the negative ones. A Package that
/// declares no service reports <see cref="IsDeclared"/> false rather than being absent from a
/// list, because "there is nothing to control here" is an answer a screen has to render and
/// a missing row is not.
/// </remarks>
public sealed record ServiceReport
{
    public required PackageId PackageId { get; init; }

    public required string Version { get; init; }

    /// <summary>The derived name (CR-34 consequence 2), whether or not anything holds it.</summary>
    /// <remarks>
    /// Reported even when nothing is registered, because it is the string a user searches the
    /// Services applet for when they want to see whether an entry was stranded — which is the
    /// property the derivation exists to give them.
    /// </remarks>
    public required ServiceName Name { get; init; }

    /// <summary>Whether the Package declares a controllable service at all.</summary>
    public required bool IsDeclared { get; init; }

    /// <summary>Whether the machine holds an entry under <see cref="Name"/>.</summary>
    public required bool IsRegistered { get; init; }

    public required ServiceRunState State { get; init; }

    /// <summary>What the Services applet shows. Empty when the Package declares no service.</summary>
    public string DisplayName { get; init; } = string.Empty;

    /// <summary>How Windows will start it, as the machine reports it — never as declared.</summary>
    /// <remarks>
    /// The declared start type is a proposal made at installation; what is on the machine is
    /// what the user has since chosen (CR-4 revision 2). Reporting the declaration would tell
    /// a user who disabled a service that it is set to start at boot.
    /// </remarks>
    public ServiceStartType? StartType { get; init; }

    /// <summary>Who asked for the start, when this session started it.</summary>
    public ServiceRequester? StartedBy { get; init; }

    /// <summary>When that start was asked for.</summary>
    public DateTimeOffset? StartedAt { get; init; }

    /// <summary>
    /// True when this application started it and it is no longer running.
    /// </summary>
    /// <remarks>
    /// The one thing in this report that cannot be read off the machine: the Service Control
    /// Manager knows a service is stopped and does not know that anybody expected otherwise.
    /// It stays true until the service is started or stopped again — a state that cleared
    /// itself on the next refresh would be a crash the user saw once and could not go back to.
    /// </remarks>
    public bool TerminatedUnexpectedly { get; init; }

    /// <summary>
    /// True when this service is running and a service its Package requires is not.
    /// </summary>
    /// <remarks>
    /// <para>
    /// CR-40 consequence 1. The declaration says one Package requires another
    /// (<c>17</c> §3.3); the machine says this one is running and the other one's service is
    /// not. Neither half means anything alone, and together they mean the user has started
    /// half of what they need — so the row that says "Running" is exactly the row that has
    /// to carry it, because that word is the part that is misleading.
    /// </para>
    /// <para>
    /// <b>Only the batch overload sets it.</b> The fact is about two installations and a
    /// report for one subject has no standing to describe the other; see
    /// <see cref="IServiceOperations.StatusAsync(IReadOnlyList{ServiceSubject}, CancellationToken)"/>.
    /// </para>
    /// </remarks>
    public bool RequirementNotRunning { get; init; }

    /// <summary>Conditions encountered while answering, or while acting.</summary>
    public IReadOnlyList<Problem> Problems { get; init; } = [];

    /// <summary>True when the machine says it is running.</summary>
    public bool IsRunning => State == ServiceRunState.Running;

    /// <summary>True when it is registered and something can be asked of it.</summary>
    public bool IsControllable => IsDeclared && IsRegistered && State != ServiceRunState.Unknown;
}
