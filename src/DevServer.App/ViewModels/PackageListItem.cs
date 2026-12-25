using CommunityToolkit.Mvvm.ComponentModel;
using DevServer.App.Presentation;
using DevServer.App.Resources;
using DevServer.Core.Domain;
using DevServer.Core.Modules.PackageManager;
using DevServer.Core.Modules.RepositoryManager;

namespace DevServer.App.ViewModels;

/// <summary>
/// One Package as the Packages screen shows it.
/// </summary>
/// <remarks>
/// <para>
/// The observable half of four slices meets here, and each fact has exactly one source so
/// that two answers can never disagree on screen:
/// </para>
/// <list type="bullet">
/// <item>identity, name, kind and description come from the catalog listing — `13` slice
/// 2.8's "show them in a package list";</item>
/// <item>state, installed versions and the resolved version come from
/// <see cref="IPackageOperations.StatusAsync"/> — slices 2.12 and 2.11;</item>
/// <item>whether an update can be taken, and the reason when it cannot, comes from
/// <see cref="IPackageOperations.AvailableUpdateAsync"/>;</item>
/// <item>the declared versions and their availability come from
/// <see cref="IRepositoryOperations.VersionsAsync"/> — slice 4.3.</item>
/// </list>
/// <para>
/// A presentation type rather than the module results bound directly (§7.2 rule 6), and
/// immutable: a reload builds new rows and replaces the collection, so no row ever has to
/// announce that it changed.
/// </para>
/// <para>
/// <b>Nothing on this row is a path or an exception.</b> The installation record — which
/// carries the versioned root — is deliberately never reached for; the state and the
/// version strings answer everything this screen asks, and `11` forbids surfacing machine
/// internals.
/// </para>
/// </remarks>
public sealed partial class PackageListItem : ObservableObject
{
    /// <summary>How far the work on this Package has got. Null while there is none.</summary>
    /// <remarks>
    /// On the row and not only on the screen, so that it stays beside its own Package when another
    /// one is chosen.
    /// </remarks>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProgress))]
    private PackageOperationProgress? progress;

    public bool HasProgress => Progress is not null;

    public PackageType Type { get; }

    /// <summary>Whether <see cref="StateText"/> says something the chip does not.</summary>
    public bool HasStateNote { get; }

    /// <summary>Builds one row from the four answers that describe a Package.</summary>
    /// <param name="found">The catalog listing entry: identity, name, kind, description.</param>
    /// <param name="status">What is installed and which version resolves.</param>
    /// <param name="update">Whether a newer version can be taken, and why when it cannot.</param>
    /// <param name="versions">Every declared version with its availability.</param>
    public PackageListItem(
        PackageSearchResult found,
        PackageStatus status,
        UpdateAvailability update,
        VersionListing versions)
    {
        ArgumentNullException.ThrowIfNull(found);
        ArgumentNullException.ThrowIfNull(status);
        ArgumentNullException.ThrowIfNull(update);
        ArgumentNullException.ThrowIfNull(versions);

        PackageId = found.PackageId;
        IconKey = found.PackageId.Value;
        Name = found.Name;
        Description = PackageText.Description(found.DescriptionCode);
        Type = found.Type;
        TypeText = PackageText.Type(found.Type);

        // Said only when it is news: the chip already says installed or not.
        HasStateNote = status.State is not (PackageState.Available or PackageState.Installed or PackageState.Ready);

        stateText = PackageText.State(status.State);
        InstalledVersions = status.InstalledVersions;
        HasInstalledVersions = status.InstalledVersions.Count > 0;

        // The newest of them, which is what the list shows beside the name. The contract
        // orders them newest first, and re-ordering here would be a second ordering rule
        // over version text — the one that puts 8.3.9 after 8.3.14 and calls it newer.
        InstalledVersion = status.InstalledVersions.Count > 0
            ? status.InstalledVersions[0]
            : string.Empty;

        shownVersion = InstalledVersion;

        // "None" rather than an empty cell: a blank beside a label reads as a value that
        // failed to load, and nothing installed is an ordinary state of a Package (`03`).
        ResolvedVersion = status.ResolvedVersion ?? string.Empty;
        HasResolvedVersion = status.ResolvedVersion is not null;

        updateText = PackageText.UpdateReason(update.Reason);
        UpdateVersion = update.SelectedVersion ?? string.Empty;
        HasUpdateVersion = update.SelectedVersion is not null;
        UpdateFromVersion = update.InstalledVersion ?? string.Empty;
        HasUpdateFromVersion = update.InstalledVersion is not null;
        IsUpdateAvailable = update.IsUpdateAvailable;
        NextLineVersion = update.NextLineVersion ?? string.Empty;

        Versions = [.. versions.Versions.Select(version => new PackageVersionItem(version))];
        HasVersions = Versions.Count > 0;

        // The newest version this application knows of, taken from the head of the list
        // the Repository Manager already ordered. Nothing here sorts: CatalogIndexSource
        // orders once, with the version comparison rather than with string ordering, and
        // says in its own remarks why a second consumer doing it again is the defect that
        // offers a downgrade and calls it an update.
        LatestVersion = Versions.Count > 0 ? Versions[0].Version : string.Empty;
        HasLatestVersion = Versions.Count > 0;

        // The rollup the list is scanned by, derived from the two answers above and from
        // no rule of its own. Order matters: an update is only offered against something
        // installed, so "not installed" is decided first and cannot be masked by an update
        // check that answered oddly for a Package with nothing on the machine.
        installState = !HasInstalledVersions
            ? PackageInstallState.NotInstalled
            : IsUpdateAvailable
                ? PackageInstallState.UpdateAvailable
                : PackageInstallState.Installed;

        installStateText = PackageText.InstallState(installState);

        // The count of versions that can be had comes from the module rather than being
        // re-derived from the list above. The rule for "obtainable" lives in the Repository
        // Manager, and computing it a second time here would be a second rule — one that
        // would disagree with the first the day a new availability value was added.
        ObtainabilitySummary = Strings.Format(
            "Packages_Obtainable",
            found.ObtainableVersionCount,
            Versions.Count);
    }

    /// <summary>
    /// The Package's stable identifier.
    /// </summary>
    /// <remarks>
    /// Carried so the screen can ask further questions about this Package, never shown:
    /// <see cref="Core.Domain.PackageId"/> is what a declaration is keyed by, and the user
    /// is shown <see cref="Name"/>, which survives translation and renaming.
    /// </remarks>
    public PackageId PackageId { get; }

    /// <summary>
    /// Which drawn mark stands for this Package.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The identifier and not <see cref="Name"/>: a name is translated and can be reworded
    /// in a declaration, and a mark that followed it would go blank in Arabic and again the
    /// first time a display name was tidied up.
    /// </para>
    /// <para>
    /// Only the key travels; the mark itself is chosen in Resources/PackageIcons.xaml.
    /// Naming a tool is permitted at the presentation boundary and nowhere below it (Rule
    /// 3), so the drawing has to be chosen on this side of that line — the same arrangement
    /// <see cref="Presentation.PackageText"/> uses for wording. A Package whose identifier
    /// has no mark of its own is an ordinary case rather than a gap: the dictionary answers
    /// with a generic mark, so the row is never drawn with a hole where the others have a
    /// picture.
    /// </para>
    /// </remarks>
    public string IconKey { get; }

    /// <summary>The display name, as the declaration gives it.</summary>
    public string Name { get; }

    /// <summary>The catalog's description, already localized. Empty when there is none.</summary>
    public string Description { get; }

    /// <summary>Whether there is a description to show.</summary>
    public bool HasDescription => Description.Length > 0;

    /// <summary>What kind of thing this Package is, already localized.</summary>
    public string TypeText { get; }

    /// <summary>The Package's current lifecycle state, already localized.</summary>
    /// <remarks>
    /// `13` slice 2.12 and `12`'s "status reporting" acceptance item. Until this row
    /// existed, the state was reachable only from a test.
    /// </remarks>
    [ObservableProperty]
    private string stateText;

    /// <summary>Every installed version, newest first. Empty when nothing is installed.</summary>
    /// <remarks>
    /// Version strings, invariant and left-to-right. The enumeration itself is the Version
    /// Manager's answer, reached through the Package Manager's published contract — the one
    /// edge `02` draws between them, rather than a second call this screen makes on its own.
    /// </remarks>
    public IReadOnlyList<string> InstalledVersions { get; }

    /// <summary>Whether any version of this Package is installed.</summary>
    public bool HasInstalledVersions { get; }

    /// <summary>
    /// The newest installed version. Empty when nothing is installed.
    /// </summary>
    /// <remarks>
    /// What the list shows so that "is this on my machine" is answered without opening the
    /// row. Distinct from <see cref="ResolvedVersion"/>, which is the version a consumer
    /// resolves to and may be none even with something installed, and from
    /// <see cref="UpdateFromVersion"/>, which is the Package Manager's answer to a
    /// different question — the version an update would move away from.
    /// </remarks>
    public string InstalledVersion { get; }

    /// <summary>The version that resolves for a consumer. Empty when none does.</summary>
    /// <remarks>
    /// The visible half of `13` slice 2.11. Changing it is not part of this screen: a
    /// selection that a Project resolves against is that Project's setting, and offering it
    /// here would be a second place the choice is made.
    /// </remarks>
    public string ResolvedVersion { get; }

    /// <summary>Whether a version resolves at all.</summary>
    public bool HasResolvedVersion { get; }

    /// <summary>Why an update is, or is not, available — already localized.</summary>
    /// <remarks>
    /// Always present, including when the answer is "no update". The four causes of "no
    /// update" are four different things to tell a user, and the one that must never read
    /// as "up to date" is a newer version that exists and cannot be verified.
    /// </remarks>
    [ObservableProperty]
    private string updateText;

    /// <summary>The version an update would take. Empty when there is none to take.</summary>
    public string UpdateVersion { get; }

    /// <summary>Whether a version an update would take was named.</summary>
    public bool HasUpdateVersion { get; }

    /// <summary>
    /// The version an update would move <em>from</em>. Empty when nothing is installed.
    /// </summary>
    /// <remarks>
    /// The Package Manager's own answer rather than the first entry of
    /// <see cref="InstalledVersions"/>. The two would agree today and are two rules, and the
    /// day they disagreed an update would be planned from an installation the module never
    /// intended — while the screen showed the version the module did intend, beside it.
    /// </remarks>
    public string UpdateFromVersion { get; }

    /// <summary>Whether a version an update would move from was named.</summary>
    public bool HasUpdateFromVersion { get; }

    /// <summary>True when there is a newer version this application can verify.</summary>
    public bool IsUpdateAvailable { get; }

    /// <summary>A newer release line that is installed beside this one and never over it, or empty (CR-75).</summary>
    public string NextLineVersion { get; }

    /// <summary>
    /// The one version worth reading in a list: what is installed, with where an update leads, or what
    /// could be installed.
    /// </summary>
    public string RowVersion =>
        !HasInstalledVersions ? LatestVersion
        : IsUpdateAvailable ? $"{UpdateFromVersion} \u2192 {UpdateVersion}"
        : InstalledVersion;

    public bool HasNextLine => NextLineVersion.Length > 0;

    /// <summary>What that means for what the user has.</summary>
    public string NextLineText => HasNextLine
        ? Strings.Format(
            Type == PackageType.DatabaseServer ? nameof(Strings.Packages_NextLine_Database) : nameof(Strings.Packages_NextLine), Name, NextLineVersion)
        : string.Empty;

    /// <summary>Every declared version with its availability, newest first.</summary>
    public IReadOnlyList<PackageVersionItem> Versions { get; }

    /// <summary>Whether the catalog declares any version of this Package.</summary>
    public bool HasVersions { get; }

    /// <summary>
    /// The newest version this application knows of. Empty when the catalog declares none.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Newest as the shipped catalog declares it, which is not the same as newest in
    /// the world.</b> This application consults its own content and the local cache and
    /// costs no network traffic to answer (`14` §12.2); nothing here asks a vendor what
    /// they have released today. So a catalog that has not been updated will answer with
    /// a version that is genuinely the newest it knows and genuinely out of date, and the
    /// screen labels it as the newest <em>available</em> rather than the newest released.
    /// </para>
    /// <para>
    /// Taken from the head of the ordered list rather than computed. Two places ordering
    /// versions is two chances for one of them to use string ordering, which puts
    /// <c>8.3.9</c> after <c>8.3.14</c> and would present a downgrade as the latest.
    /// </para>
    /// </remarks>
    public string LatestVersion { get; }

    /// <summary>Whether a newest version could be named at all.</summary>
    public bool HasLatestVersion { get; }

    /// <summary>
    /// Whether the Package is installed, and whether there is an update to take.
    /// </summary>
    /// <remarks>
    /// The rollup the list is scanned by. It introduces no rule: it is
    /// <see cref="HasInstalledVersions"/> and <see cref="IsUpdateAvailable"/> arranged for
    /// a glance, and every nuance it flattens — which version, and why an update is or is
    /// not offered — is shown in full beside it.
    /// </remarks>
    [ObservableProperty]
    private PackageInstallState installState;

    /// <summary>That same answer as a sentence, already localized.</summary>
    [ObservableProperty]
    private string installStateText;

    /// <summary>How many declared versions can be obtained, of how many — already localized.</summary>
    /// <remarks>
    /// Stated plainly even when the answer is zero. A list that looked installable and
    /// refused at the last step would be worse than one that says up front how much of the
    /// catalog this build can actually retrieve.
    /// </remarks>
    public string ObtainabilitySummary { get; }

    /// <summary>
    /// The version the row shows: the newest installed one, or that of a copy the user
    /// installed themselves.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasShownVersion))]
    private string shownVersion;

    /// <summary>Whether there is a version to show at all.</summary>
    public bool HasShownVersion => ShownVersion.Length > 0;

    /// <summary>Where a copy the user installed themselves is, and what that means here.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasElsewhereNote))]
    private string elsewhereNote = string.Empty;

    /// <summary>Whether such a copy was found.</summary>
    public bool HasElsewhereNote => ElsewhereNote.Length > 0;

    /// <summary>
    /// Says that this Package is on the machine already, though not through this application.
    /// </summary>
    /// <remarks>
    /// Changes only what the row says. <see cref="HasInstalledVersions"/> stays false, because
    /// it is what lets an update, a repair or a removal be offered, and none of them may touch
    /// files this application did not create (CR-45).
    /// </remarks>
    internal void ShowCopyElsewhere(DiscoveredInstallation copy)
    {
        ArgumentNullException.ThrowIfNull(copy);

        if (HasInstalledVersions)
        {
            return;
        }

        InstallState = PackageInstallState.Elsewhere;
        InstallStateText = PackageText.InstallState(InstallState);
        ShownVersion = copy.Version ?? Strings.Packages_Elsewhere_VersionUnknown;
        StateText = Strings.Packages_Elsewhere_State;
        UpdateText = Strings.Packages_Elsewhere_Update;
        ElsewhereNote = Strings.Format(nameof(Strings.Packages_Elsewhere_Note), copy.Root);
    }

    /// <summary>What a screen reader says of the row.</summary>
    public override string ToString() => $"{Name}, {InstallStateText}";
}
