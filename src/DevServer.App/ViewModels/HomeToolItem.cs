using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using DevServer.App.Presentation;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.PackageManager;

namespace DevServer.App.ViewModels;

/// <summary>
/// One installed Package, as the overview shows it: what is on the machine, whether there
/// is something newer, and which of its versions the user's shell actually runs.
/// </summary>
/// <remarks>
/// <para>
/// Each fact has exactly one source, so no two lines on the row can disagree:
/// </para>
/// <list type="bullet">
/// <item>identity, name and kind come from the catalog index — the same projection the
/// services screen reads, so a Package is called one thing throughout;</item>
/// <item>the installed versions come from <see cref="IVersionManager.InstalledAsync"/>,
/// which is also where the installed root behind each of them comes from;</item>
/// <item>whether an update can be taken, and the reason when it cannot, comes from
/// <see cref="IPackageOperations.AvailableUpdateAsync"/> — never from comparing version
/// text here;</item>
/// <item>the version the shell resolves comes from
/// <see cref="IVersionManager.DefaultVersionAsync"/>, which reads the search path rather
/// than remembering what was set;</item>
/// <item>what shadows it comes from <see cref="IUserPathRegistry.Shadowing"/> — CR-32.</item>
/// </list>
/// <para>
/// <b>The two version answers are kept apart on purpose.</b> "Installed" and "what your
/// shell runs" are different questions with different answers, and the gap between them is
/// the bug the owner met in their own environment: a newer version installed successfully
/// while the shell went on answering with an older copy. A row that showed one number
/// would be the row that hid it.
/// </para>
/// </remarks>
public sealed partial class HomeToolItem : ObservableObject
{
    /// <summary>Builds one row from the four answers that describe an installed Package.</summary>
    /// <param name="summary">The catalog entry: identity, display name and kind.</param>
    /// <param name="installed">Every installed version, newest first, as recorded.</param>
    /// <param name="update">Whether a newer version can be taken, and why when it cannot.</param>
    /// <param name="resolvedVersion">The version the search path resolves, or null.</param>
    /// <param name="shadow">What answers this Package's commands first, or null.</param>
    public HomeToolItem(
        PackageSummary summary,
        IReadOnlyList<InstallationRecord> installed,
        UpdateAvailability update,
        string? resolvedVersion,
        ShadowedCommand? shadow)
    {
        ArgumentNullException.ThrowIfNull(summary);
        ArgumentNullException.ThrowIfNull(installed);
        ArgumentNullException.ThrowIfNull(update);

        PackageId = summary.PackageId;
        IconKey = summary.PackageId.Value;
        Name = summary.Name;
        TypeText = PackageText.Type(summary.Type);

        // Newest first, as the contract orders them. Nothing here re-orders: a second
        // ordering rule over version text is the one that puts 8.3.9 after 8.3.14.
        InstalledVersion = installed.Count > 0 ? installed[0].Version : string.Empty;

        UpdateText = PackageText.UpdateReason(update.Reason);
        UpdateVersion = update.SelectedVersion ?? string.Empty;
        HasUpdateVersion = update.SelectedVersion is not null;
        IsUpdateAvailable = update.IsUpdateAvailable;

        // Two states, not three: this row only exists for Packages that have something
        // installed, so NotInstalled cannot arise and is not offered.
        InstallState = IsUpdateAvailable
            ? PackageInstallState.UpdateAvailable
            : PackageInstallState.Installed;

        InstallStateText = PackageText.InstallState(InstallState);

        Versions =
        [
            .. installed.Select(record => new HomeVersionChoice
            {
                PackageId = summary.PackageId,
                Version = record.Version,
                IsResolved = string.Equals(record.Version, resolvedVersion, StringComparison.Ordinal),
            }),
        ];

        Apply(resolvedVersion, shadow);
    }

    /// <summary>The Package's stable identifier. Carried so the screen can act, never shown.</summary>
    public PackageId PackageId { get; }

    /// <summary>Which drawn mark stands for this Package.</summary>
    /// <remarks>
    /// The identifier rather than the name, for the reason
    /// <see cref="PackageListItem.IconKey"/> gives: a name is translated, and a mark that
    /// followed it would go blank in Arabic.
    /// </remarks>
    public string IconKey { get; }

    /// <summary>The display name, as the declaration gives it.</summary>
    public string Name { get; }

    /// <summary>What kind of thing this Package is — a role, never a product.</summary>
    public string TypeText { get; }

    /// <summary>The newest installed version.</summary>
    public string InstalledVersion { get; }

    /// <summary>Why an update is, or is not, available — already localized.</summary>
    /// <remarks>
    /// Always present, including when the answer is "no update". The reason that must never
    /// read as "up to date" is a newer version that exists and cannot be verified.
    /// </remarks>
    public string UpdateText { get; }

    /// <summary>The version an update would take. Empty when there is none to take.</summary>
    public string UpdateVersion { get; }

    /// <summary>Whether a version an update would take was named.</summary>
    public bool HasUpdateVersion { get; }

    /// <summary>True when there is a newer version this application can verify.</summary>
    public bool IsUpdateAvailable { get; }

    /// <summary>Whether this Package is merely installed, or has an update waiting.</summary>
    public PackageInstallState InstallState { get; }

    /// <summary>That same answer as a sentence, already localized.</summary>
    public string InstallStateText { get; }

    /// <summary>Every installed version, offered as the one the shell should run.</summary>
    public ObservableCollection<HomeVersionChoice> Versions { get; }

    /// <summary>
    /// The version the user's shell resolves. Empty when none does.
    /// </summary>
    /// <remarks>
    /// Empty is an answer and not a gap: an installed Package whose directory is on no
    /// search path is a real and common state, and the screen says so rather than showing
    /// the installed version twice.
    /// </remarks>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasResolvedVersion))]
    private string resolvedVersion = string.Empty;

    /// <summary>
    /// What the shell will run instead of this installation, already localized. Empty when
    /// nothing shadows it.
    /// </summary>
    /// <remarks>
    /// CR-32, on the screen the user opens first. Worded by
    /// <see cref="ShadowText"/> so the Packages screen and this one cannot describe the
    /// same condition differently.
    /// </remarks>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsShadowed))]
    private string shadowNotice = string.Empty;

    /// <summary>Whether any installed version is currently the shell's.</summary>
    public bool HasResolvedVersion => ResolvedVersion.Length > 0;

    /// <summary>Whether something earlier on the search path answers this tool's name first.</summary>
    public bool IsShadowed => ShadowNotice.Length > 0;

    /// <summary>Takes on a freshly read answer about which version the shell resolves.</summary>
    /// <remarks>
    /// Applied rather than assumed. The screen calls this after re-reading the search path,
    /// including after a change it asked for and the operating system did not make — what
    /// is shown is what the path says now.
    /// </remarks>
    public void Apply(string? resolvedVersion, ShadowedCommand? shadow)
    {
        ResolvedVersion = resolvedVersion ?? string.Empty;
        ShadowNotice = ShadowText.Describe(shadow);

        foreach (var choice in Versions)
        {
            choice.IsResolved = string.Equals(choice.Version, resolvedVersion, StringComparison.Ordinal);
        }
    }
}
