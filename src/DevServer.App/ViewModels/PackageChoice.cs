using CommunityToolkit.Mvvm.ComponentModel;
using DevServer.Core.Domain;

namespace DevServer.App.ViewModels;

/// <summary>
/// One Package in the chooser that decides which of them the catalog shows.
/// </summary>
/// <remarks>
/// <para>
/// Observable, unlike <see cref="PackageListItem"/>: the user ticks these, so each one
/// changes in place rather than being replaced by a reload.
/// </para>
/// <para>
/// A separate type rather than a flag on the list row, because the two answer different
/// questions and have different lifetimes — the row describes what a Package <em>is</em> and
/// is rebuilt from the modules, and this describes what the user wants to look at.
/// </para>
/// </remarks>
public sealed partial class PackageChoice : ObservableObject
{
    /// <summary>The Package this choice is about. Carried, never shown.</summary>
    public required PackageId PackageId { get; init; }

    /// <summary>The display name, as the declaration gives it.</summary>
    public required string Name { get; init; }

    /// <summary>Whether the user wants this Package in the list.</summary>
    [ObservableProperty]
    private bool isChosen;

    /// <summary>
    /// Whether this choice is fixed because the Package is installed.
    /// </summary>
    /// <remarks>
    /// An installed Package is shown whether or not it was chosen, so offering to hide it
    /// would be offering something the list will not honour. The control is disabled rather
    /// than absent, so the user can see that the decision was made and why.
    /// </remarks>
    public required bool IsLocked { get; init; }
}
