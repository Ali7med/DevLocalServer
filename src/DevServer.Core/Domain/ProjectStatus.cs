namespace DevServer.Core.Domain;

/// <summary>
/// The states a Project may be in (`04`, Project Status).
/// </summary>
/// <remarks>
/// <para>
/// Closed at `04`'s four — neither extended nor reduced. `04` gives the list without giving
/// the transitions between the members, so nothing here defines one: what moves a Project
/// from <see cref="Registered"/> to <see cref="Running"/> is starting it, and what reports it
/// is an observation of the services its Environment supplies.
/// </para>
/// <para>
/// <b>Three of the four are reachable, and the fourth is not.</b> CR-43 and CR-46 were
/// answered on 2026-08-13 and built the same day: a Category A capability contract resolves a
/// Project's startable services without granting the Project Manager an edge, and a start runs
/// them in declared-dependency order, containing a failure to the failing service's dependency
/// closure. <see cref="Running"/> and <see cref="Stopped"/> follow from that — the Project
/// Manager asks the Service Manager what is up and reports what it was told.
/// <see cref="Failed"/> does not, and this text used to say all three were out of reach for a
/// reason that has since been answered.
/// </para>
/// <para>
/// <b>Reported from an observation, never from a memory.</b> Nothing is written down when a
/// start succeeds. A stored status is wrong the moment anything else touches the machine, and
/// on Windows something else always can — which is the same conclusion `14` §21 reached for the
/// Environment's status.
/// </para>
/// <para>
/// The alternative — leaving <see cref="Failed"/> out until it can be produced — would put
/// the enumeration out of step with a locked specification and would make adding it later a
/// change to every switch over it. It exists, it is documented as unreachable, and the test
/// suite asserts that this build cannot produce it.
/// </para>
/// <para>
/// Members are numbered explicitly, for the reason
/// <see cref="Abstractions.ApprovalEffectKind"/> gives: the presentation layer resolves
/// wording from the member's name, and an unnumbered member added later takes the value of
/// the one before it.
/// </para>
/// </remarks>
public enum ProjectStatus
{
    /// <summary>Known to the application, with nothing to run or nothing yet to look at.</summary>
    /// <remarks>
    /// The state every Project is in the moment it is registered or imported, and the state it
    /// stays in until it has an Environment whose supplied Packages declare a service. It says
    /// what is true — the application knows about this Project — and asserts nothing about
    /// services, which is exactly the distinction <see cref="Stopped"/> would blur.
    /// </remarks>
    Registered = 0,

    /// <summary>Every service its Environment supplies that declares one is running.</summary>
    /// <remarks>
    /// Every one, not most: a Project whose database is up and whose web server is not is not
    /// running, and reporting it as running would be this application telling the user their
    /// application is available when it is not.
    /// </remarks>
    Running = 1,

    /// <summary>It was looked at, and at least one of its services is not running.</summary>
    /// <remarks>
    /// Distinct from <see cref="Registered"/> because they are reached differently: this
    /// one follows an observation, and a Project nobody has ever started is not "stopped".
    /// Collapsing them would make "we looked, and nothing is up" indistinguishable from
    /// "nobody looked", which is the distinction `14` §21 preserved for the Environment.
    /// </remarks>
    Stopped = 2,

    /// <summary>
    /// An operation on it did not complete. <b>Unreachable in this build, and not because
    /// anything is undecided.</b>
    /// </summary>
    /// <remarks>
    /// `04` lists the state and does not say what enters it or what leaves it. A start that
    /// half-succeeded is reported as it happens — <c>OperationResult.Partial</c>, naming what
    /// started and what did not — and nothing keeps that answer afterwards, so a later
    /// <c>StatusAsync</c> has no record to read it from. Producing it from an observation
    /// instead would mean calling "not running" a failure, which would tell a user something
    /// broke when they had simply not started it.
    /// </remarks>
    Failed = 3,
}
