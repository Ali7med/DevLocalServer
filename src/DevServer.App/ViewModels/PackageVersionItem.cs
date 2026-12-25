using DevServer.App.Presentation;
using DevServer.App.Resources;
using DevServer.Core.Modules.RepositoryManager;

namespace DevServer.App.ViewModels;

/// <summary>
/// One declared version of a Package, shaped for display.
/// </summary>
/// <remarks>
/// <para>
/// The visible half of `13` slice 4.3 — the versions a Package declares, each with whether
/// it can actually be obtained. Listing versions without that answer would present a
/// catalog entry as something the user can install, which for every shipped Package today
/// is untrue: the integrity index carries placeholders rather than published digests.
/// </para>
/// <para>
/// A presentation type rather than <see cref="AvailableVersion"/> bound directly, per
/// 14-SOLUTION_ARCHITECTURE.md §7.2 rule 6. Immutable and without change notification
/// because nothing here changes after it is built: a reload replaces the whole list, which
/// is one collection change instead of a notification per row.
/// </para>
/// </remarks>
public sealed class PackageVersionItem
{
    /// <summary>Builds the row for one declared version.</summary>
    /// <param name="version">The version as the Repository Manager reported it.</param>
    public PackageVersionItem(AvailableVersion version)
    {
        ArgumentNullException.ThrowIfNull(version);

        Version = version.Version;
        AvailabilityText = version.Ended
            ? Strings.Format(nameof(Strings.Packages_Version_Ended), PackageText.Availability(version.Availability))
            : PackageText.Availability(version.Availability);
        InLocalCache = version.InLocalCache;

        // The module's own reading of "can be had", not a second one: `Cached` is
        // obtainable without the network and `Obtainable` is obtainable with it. Any other
        // value is a reason the version cannot be taken, and each of those reasons has its
        // own sentence rather than being folded into a bare false.
        IsObtainable = version.Availability
            is VersionAvailability.Obtainable
            or VersionAvailability.Cached;
    }

    /// <summary>
    /// The version number, exactly as declared.
    /// </summary>
    /// <remarks>
    /// Machine-readable and never culture-formatted (§7.2 rule 12). The view renders it
    /// with the style that pins direction left-to-right, because a version number reordered
    /// by bidirectional text in an Arabic shell is unreadable.
    /// </remarks>
    public string Version { get; }

    /// <summary>Whether this version can be obtained, and when not, why — already localized.</summary>
    public string AvailabilityText { get; }

    /// <summary>True when this version can be retrieved and verified.</summary>
    /// <remarks>
    /// Exposed so the view can distinguish the two visually without re-deriving the rule.
    /// <b>It is presentation state, not permission.</b> The Install command can be pointed
    /// at a version this reports false for, deliberately: refusing here would tell the user
    /// only that this application will not install it, while letting the operation reach
    /// retrieval tells them why — that nothing has published a digest for that artifact — and
    /// that is the answer they can act on (`14` §12.5).
    /// </remarks>
    public bool IsObtainable { get; }

    /// <summary>
    /// True when the artifact is already on this machine.
    /// </summary>
    /// <remarks>
    /// Presence, not validity. A cached artifact is still verified when it is retrieved
    /// (`14` §12.6), so this is shown as a fact about where it would come from and never as
    /// a weaker guarantee.
    /// </remarks>
    public bool InLocalCache { get; }

    /// <summary>What a screen reader says of the row.</summary>
    public override string ToString() => $"{Version}, {AvailabilityText}";
}
