namespace DevServer.App.Presentation;

/// <summary>
/// The one thing a user wants to know about a Package at a glance: is it on this machine,
/// and is there something to do about it.
/// </summary>
/// <remarks>
/// <para>
/// <b>A presentation rollup, not a fifth lifecycle state.</b> <c>PackageState</c> is the
/// Package Manager's own vocabulary and stays exactly as it is; this is derived above it,
/// from two answers that were already on the row — whether anything is installed, and
/// whether an update is available — because scanning a list is a different question from
/// reading one entry. A user looking down a catalog is asking "which of these do I have,
/// and which need attention", and answering that with a lifecycle word makes them read
/// every row twice.
/// </para>
/// <para>
/// It lives here rather than in the Core deliberately. It carries no rule the modules do
/// not already own: it is the module's own answers, arranged for a list, and putting it
/// below the presentation boundary would create a second place where "is it installed"
/// is decided — the two would agree today and disagree the day one of them learned about
/// a state the other did not (Rule 1).
/// </para>
/// <para>
/// Three values and no fourth. "Installed but the update check failed" is deliberately
/// not one of them: the reason an update is or is not available is a sentence of its own
/// (<c>UpdateAvailabilityReason</c>) and it is shown in full beside the Package. A chip
/// that tried to carry it would be a chip with five states, which is a chip nobody reads.
/// </para>
/// </remarks>
public enum PackageInstallState
{
    /// <summary>No version of this Package is installed on this machine.</summary>
    NotInstalled = 0,

    /// <summary>A version is installed and this application knows of nothing newer to take.</summary>
    /// <remarks>
    /// It does <em>not</em> mean "there is nothing newer in the world". It means the
    /// Package Manager selected no newer version it can verify, and the four reasons that
    /// can happen are shown as their own sentence — one of which is a newer version that
    /// exists and has no published digest. Reading this value as a guarantee of currency
    /// is exactly the misreading <c>UpdateAvailability</c> carries a reason to prevent.
    /// </remarks>
    Installed = 1,

    /// <summary>A version is installed and a newer one can be taken.</summary>
    UpdateAvailable = 2,

    /// <summary>
    /// On the machine, installed by the user rather than by this application, which leaves it
    /// alone.
    /// </summary>
    Elsewhere = 3,
}
