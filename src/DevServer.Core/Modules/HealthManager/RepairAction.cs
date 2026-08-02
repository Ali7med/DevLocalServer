namespace DevServer.Core.Modules.HealthManager;

/// <summary>
/// A repair this build can actually perform.
/// </summary>
/// <remarks>
/// <para>
/// Closed, and deliberately short. `07` says the application <em>may</em> provide repairs
/// for supported problems — not that every finding has one. A finding with no action is
/// the ordinary case, and saying so is more useful than offering a button that cannot
/// keep its promise.
/// </para>
/// <para>
/// What is absent is the point. A port conflict has no action here: the process holding
/// the port belongs to someone else, and ending it would be this application reaching
/// outside the components related to the reported issue — which `07` forbids, and which
/// CR-13's user-scoped boundary would not even permit for most of the processes that
/// actually cause the conflict. The finding is reported and the developer decides.
/// </para>
/// </remarks>
public enum RepairAction
{
    /// <summary>
    /// Run the Package's declared repair operation against the affected installation.
    /// </summary>
    /// <remarks>
    /// Restores what the declaration says should be present. Scoped to one installed
    /// version, so an unrelated version of the same Package is untouched (`03`).
    /// </remarks>
    RepairInstallation = 1,

    /// <summary>
    /// Replace a Package's unreadable configuration with the declared defaults.
    /// </summary>
    /// <remarks>
    /// Destructive in the way that matters: the developer's edits are what is lost. It is
    /// therefore never applied without approval naming that effect, which is the whole
    /// reason the repair chain begins with an approval rather than ending in one.
    /// </remarks>
    ResetPackageConfiguration = 2,
}
