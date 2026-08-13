namespace DevServer.Core.Domain;

/// <summary>
/// The states a Project may be in (`04`, Project Status).
/// </summary>
/// <remarks>
/// <para>
/// Closed at `04`'s four — neither extended nor reduced. `04` gives the list without giving
/// the transitions between the members, so nothing here defines one: what moves a Project
/// from <see cref="Registered"/> to <see cref="Running"/> is starting it, which is slice
/// 3.8 and is blocked on CR-3.
/// </para>
/// <para>
/// <b>Three of the four are unreachable in this build, and that is stated rather than
/// hidden.</b> <see cref="Running"/>, <see cref="Stopped"/> and <see cref="Failed"/> all
/// describe what a Project's services are doing, and this build has no Service Manager —
/// whether a service is a child process this application owns or a registered Windows
/// service is <b>CR-3</b>, still open (`14` §6.3). Reporting <see cref="Stopped"/> because
/// nothing was observed would assert something nothing had looked at, which is the same
/// mistake `14` §21 corrected for the Environment's status; so this build reports
/// <see cref="Registered"/> and nothing else, and says so in the contract.
/// </para>
/// <para>
/// The alternative — leaving the three members out until they can be produced — would put
/// the enumeration out of step with a locked specification and would make adding them later
/// a change to every switch over it. They exist, they are documented as unreachable, and
/// the test suite asserts that this build cannot produce them.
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
    /// <summary>Known to the application, and not running.</summary>
    /// <remarks>
    /// The state every Project is in the moment it is registered or imported, and the only
    /// one this build can report. It says what is true — the application knows about this
    /// Project — and asserts nothing about services, which is exactly the distinction
    /// <see cref="Stopped"/> would blur.
    /// </remarks>
    Registered = 0,

    /// <summary>Its components are running. <b>Unreachable while CR-43 and CR-46 are open.</b></summary>
    Running = 1,

    /// <summary>
    /// It was running and has been stopped. <b>Unreachable while CR-43 and CR-46 are open.</b>
    /// </summary>
    /// <remarks>
    /// Distinct from <see cref="Registered"/> because they are reached differently: this
    /// one follows an observation, and a Project nobody has ever started is not "stopped".
    /// Collapsing them would make "we looked, and nothing is up" indistinguishable from
    /// "nobody looked", which is the distinction `14` §21 preserved for the Environment.
    /// </remarks>
    Stopped = 2,

    /// <summary>
    /// An operation on it did not complete. <b>Unreachable while CR-43 and CR-46 are open.</b>
    /// </summary>
    /// <remarks>
    /// `04` lists the state and does not say what enters it or what leaves it. Nothing here
    /// invents an answer: a Project this build cannot start is a Project this build cannot
    /// see fail.
    /// </remarks>
    Failed = 3,
}
