using DevServer.Core.Domain;

namespace DevServer.App.Presentation;

/// <summary>
/// The one rule that decides which Packages the catalog list shows, and how that choice is
/// stored.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="Core.Configuration.ApplicationSettings.VisiblePackages"/> is a preference two
/// screens now read and both may write — the Packages list, and the page that browses the
/// whole catalog by category. The rule has three parts that are easy to state and easy to
/// state differently: an empty preference means <em>everything</em>, anything installed is
/// shown whether or not it was chosen, and a preference that names every declared Package is
/// stored as empty rather than as a list of all of them.
/// </para>
/// <para>
/// It lives here, once, because each of those parts fails silently when a second screen
/// re-derives it. A second reading of "empty means everything" that started every box clear
/// would tell the user nothing is shown while the list beside it shows all of them; a second
/// writer that stored the full list would freeze the catalog as it stands today and hide the
/// next Package added to it; and a second filter that forgot the installed exception would
/// let a display preference strand software on the machine with no way to update or remove
/// it. None of the three raises anything — they simply disagree.
/// </para>
/// <para>
/// Presentation rather than a ViewModel: it decides nothing about a screen and holds no
/// state, so a ViewModel that asks it is asking a boundary the way it asks
/// <see cref="PackageText"/>, and neither screen becomes the other's dependency.
/// </para>
/// </remarks>
internal static class CatalogVisibility
{
    /// <summary>Whether a Package belongs in the catalog list at all.</summary>
    /// <param name="chosen">The stored preference. Empty means every Package.</param>
    /// <param name="packageId">The Package being judged.</param>
    /// <param name="isInstalled">Whether any version of it is on this machine.</param>
    public static bool IsVisible(IReadOnlyList<string> chosen, PackageId packageId, bool isInstalled) =>
        chosen.Count == 0 || isInstalled || Names(chosen, packageId);

    /// <summary>Whether the box against a Package starts ticked.</summary>
    /// <remarks>
    /// Not the same question as <see cref="IsVisible"/>, and the difference is the installed
    /// exception: an installed Package is shown because it is installed, not because it was
    /// chosen, so a chooser that ticked it for that reason would store a choice the user
    /// never made the next time Apply was pressed.
    /// </remarks>
    public static bool IsChosen(IReadOnlyList<string> chosen, PackageId packageId) =>
        chosen.Count == 0 || Names(chosen, packageId);

    /// <summary>
    /// What to store for a set of ticked Packages, given how many the catalog declares.
    /// </summary>
    /// <remarks>
    /// Everything ticked is stored as "no preference" rather than as a list of all of them.
    /// The two look identical today and behave differently tomorrow: a stored list would
    /// hide the next Package added to the catalog behind a preference set before it existed.
    /// </remarks>
    public static IReadOnlyList<string> Store(IReadOnlyList<string> ticked, int declaredCount) =>
        ticked.Count == declaredCount ? [] : ticked;

    private static bool Names(IReadOnlyList<string> chosen, PackageId packageId) =>
        chosen.Contains(packageId.Value, StringComparer.Ordinal);
}
