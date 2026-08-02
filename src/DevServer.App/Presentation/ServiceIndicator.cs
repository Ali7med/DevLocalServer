namespace DevServer.App.Presentation;

/// <summary>
/// What a status light beside a service is allowed to mean.
/// </summary>
/// <remarks>
/// <para>
/// <b>A light that cannot be wrong.</b> `11` forbids meaning carried by colour alone, and
/// this enumeration is the other half of that rule: the set of things a dot may say is
/// closed, every member has a word printed beside it, and there is no member for "probably
/// fine". A green light over a service this application never managed to question would be
/// the screen asserting something it does not know — which is the one failure a dashboard
/// makes worse than no dashboard at all.
/// </para>
/// <para>
/// A presentation rollup over <see cref="Core.Domain.ServiceRunState"/> and
/// <see cref="Core.Modules.ServiceManager.ServiceReport.TerminatedUnexpectedly"/>, in the
/// position <see cref="PackageInstallState"/> already occupies: it carries no rule the
/// Service Manager does not already own, and putting it below the presentation boundary
/// would make "is it running" a question two layers answered separately.
/// </para>
/// <para>
/// <see cref="Unestablished"/> is the default member on purpose. Whatever maps a report
/// onto this enumeration has a last arm, and the honest content of that arm is "this
/// application has not established what this is doing" — so a state added to
/// <see cref="Core.Domain.ServiceRunState"/> and forgotten here reads as unknown rather
/// than borrowing the meaning of whichever member happened to be nearest.
/// </para>
/// </remarks>
public enum ServiceIndicator
{
    /// <summary>The machine was asked and did not answer, or answered with nothing usable.</summary>
    /// <remarks>
    /// Drawn as an outline rather than a fill, so it is distinguishable from every other
    /// member without reading its colour — the shape carries it for anyone the colour does
    /// not.
    /// </remarks>
    Unestablished = 0,

    /// <summary>Windows holds no entry under the derived name.</summary>
    /// <remarks>
    /// Not a fault and not a running service: it is a Package whose service was never
    /// registered, which is what an installation does (CR-3(a)). Distinct from
    /// <see cref="Stopped"/> because the two lead somewhere different — one is started,
    /// the other is installed.
    /// </remarks>
    NotRegistered = 1,

    /// <summary>Registered, and the machine says it is not running.</summary>
    /// <remarks>
    /// Neutral, deliberately. Most services are stopped most of the time and colouring
    /// that as a fault would make an ordinary machine look broken.
    /// </remarks>
    Stopped = 2,

    /// <summary>A start or a stop has been asked for and has not finished.</summary>
    Settling = 3,

    /// <summary>The machine says it is running, right now.</summary>
    Running = 4,

    /// <summary>This application started it and it is no longer running.</summary>
    /// <remarks>
    /// CR-34 consequence 4. The one member that reports a disagreement rather than a
    /// state: the Service Control Manager knows a service is stopped and does not know
    /// anybody expected otherwise, so this is the only thing on the row that has to be
    /// louder than what the machine said.
    /// </remarks>
    Terminated = 5,

    /// <summary>Running, and something it needs is not.</summary>
    /// <remarks>
    /// <para>
    /// CR-40 consequence 1. The machine is right that this service is running, and a green
    /// light would still be a lie: the server is up and every request it hands to the
    /// runtime it requires will fail, because nobody started that one. Two services have to
    /// be started rather than one, and this is where the screen says so.
    /// </para>
    /// <para>
    /// Ranked above <see cref="Running"/> by whatever maps a report onto this enumeration,
    /// for the reason <see cref="Terminated"/> outranks everything: the state is not in
    /// dispute, the conclusion a user would draw from it is. Appended rather than inserted
    /// so the members that were here keep their values.
    /// </para>
    /// </remarks>
    Impaired = 6,
}
