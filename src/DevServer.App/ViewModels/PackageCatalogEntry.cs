using CommunityToolkit.Mvvm.ComponentModel;
using DevServer.App.Presentation;
using DevServer.Core.Domain;
using DevServer.Core.Modules.PackageManager;
using DevServer.Core.Modules.RepositoryManager;

namespace DevServer.App.ViewModels;

/// <summary>
/// One declared Package as the browse page shows it: what it is, whether it is on this
/// machine, and whether the user wants it in the catalog list.
/// </summary>
/// <remarks>
/// <para>
/// Observable, unlike <see cref="PackageListItem"/>, for the one field the user changes in
/// place: <see cref="IsChosen"/>. Everything else is fixed by the read that built the entry
/// and is replaced by the next one.
/// </para>
/// <para>
/// A type of its own rather than <see cref="PackageListItem"/> reused, because the two rows
/// answer different questions from different reads. This page asks two questions per
/// Package — what is installed, and whether an update can be taken — and never asks for the
/// declared version list, because it shows no versions and offers no operation; the list row
/// asks four because it is what an installation is pointed at. Sharing one row would make
/// browsing cost the questions the operations need.
/// </para>
/// <para>
/// <b>The category is not stored here as a category.</b> It is
/// <see cref="PackageSearchResult.Type"/> — the kind the declaration states — carried
/// through so the page can group by it, with the wording resolved once by
/// <see cref="PackageText"/>. Nothing in this file knows which Package is which kind, and a
/// field a screen assigned would be a second classification the catalog never agreed to.
/// </para>
/// </remarks>
public sealed partial class PackageCatalogEntry : ObservableObject
{
    /// <summary>Builds one entry from the catalog listing and the two answers about it.</summary>
    /// <param name="found">The catalog listing entry: identity, name, kind, description.</param>
    /// <param name="status">What is installed on this machine.</param>
    /// <param name="update">Whether a newer version can be taken.</param>
    /// <param name="chosen">Whether the user wants this Package in the catalog list.</param>
    public PackageCatalogEntry(
        PackageSearchResult found,
        PackageStatus status,
        UpdateAvailability update,
        bool chosen)
    {
        ArgumentNullException.ThrowIfNull(found);
        ArgumentNullException.ThrowIfNull(status);
        ArgumentNullException.ThrowIfNull(update);

        PackageId = found.PackageId;
        Name = found.Name;
        Type = found.Type;
        CategoryText = PackageText.Type(found.Type);
        Description = PackageText.Description(found.DescriptionCode);

        IsInstalled = status.InstalledVersions.Count > 0;

        // The same rollup the list screen shows, derived the same way and in the same order:
        // "not installed" is decided first, so an update check that answered oddly for a
        // Package with nothing on the machine cannot mask it.
        installState = !IsInstalled
            ? PackageInstallState.NotInstalled
            : update.IsUpdateAvailable
                ? PackageInstallState.UpdateAvailable
                : PackageInstallState.Installed;

        installStateText = PackageText.InstallState(installState);

        // The backing field rather than the property: the entry is being built, so there is
        // nothing bound to it yet, and raising a change notification from a constructor is
        // how a half-built object comes to be read.
        isChosen = chosen;

        // Ticked and locked together: an installed Package is shown by the list whether or
        // not it was chosen, so an enabled box against one would offer to hide something
        // that will go on appearing.
        IsLocked = IsInstalled;
    }

    /// <summary>What is being done with it now, whichever page began that (CR-87). Null while nothing is.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProgress))]
    private PackageOperationProgress? progress;

    public bool HasProgress => Progress is not null;

    /// <summary>The Package's stable identifier. Carried, never shown.</summary>
    public PackageId PackageId { get; }

    /// <summary>The display name, as the declaration gives it.</summary>
    public string Name { get; }

    /// <summary>The kind the declaration states — what the page groups by.</summary>
    public PackageType Type { get; }

    /// <summary>That kind as a sentence, already localized.</summary>
    /// <remarks>
    /// Repeated on the entry as well as on the group heading, because an entry read on its
    /// own — by a screen reader moving row to row, or by a user who has scrolled the heading
    /// away — otherwise carries no kind at all.
    /// </remarks>
    public string CategoryText { get; }

    /// <summary>The catalog's description, already localized. Empty when there is none.</summary>
    public string Description { get; }

    /// <summary>Whether there is a description to show.</summary>
    public bool HasDescription => Description.Length > 0;

    /// <summary>Whether any version of this Package is on this machine.</summary>
    public bool IsInstalled { get; }

    /// <summary>Whether it is installed, and whether there is an update to take.</summary>
    [ObservableProperty]
    private PackageInstallState installState;

    /// <summary>That same answer as a sentence, already localized.</summary>
    [ObservableProperty]
    private string installStateText;

    /// <summary>
    /// Says that this Package is on the machine already, though not through this application.
    /// </summary>
    /// <remarks>
    /// <see cref="IsInstalled"/> stays false: the box may still be cleared, because hiding a
    /// Package this application does not manage strands nothing.
    /// </remarks>
    internal void ShowCopyElsewhere()
    {
        if (IsInstalled)
        {
            return;
        }

        InstallState = PackageInstallState.Elsewhere;
        InstallStateText = PackageText.InstallState(InstallState);
    }

    /// <summary>Whether the user wants this Package in the catalog list.</summary>
    [ObservableProperty]
    private bool isChosen;

    /// <summary>
    /// Whether the choice is fixed because the Package is installed.
    /// </summary>
    /// <remarks>
    /// Disabled rather than absent, so the user can see that the decision was made for them
    /// and why — a row that quietly lost its checkbox reads as a rendering fault.
    /// </remarks>
    public bool IsLocked { get; }
}
