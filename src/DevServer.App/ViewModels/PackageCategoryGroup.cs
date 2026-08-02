using DevServer.App.Presentation;
using DevServer.App.Resources;
using DevServer.Core.Domain;

namespace DevServer.App.ViewModels;

/// <summary>
/// One category on the browse page: a kind of Package, and every declared Package of it.
/// </summary>
/// <remarks>
/// <para>
/// The category <em>is</em> <see cref="PackageType"/>. There is no category field anywhere
/// in this application and this type does not introduce one — it holds the declared kind and
/// the entries that carry it, so a Package appears under a heading because the catalog says
/// what it is, never because a screen decided where to put it (Rule 3).
/// </para>
/// <para>
/// Built rather than bound through a <c>CollectionViewSource</c> grouping. Grouping in the
/// view would key on whatever the row exposes, which is a localized sentence — so the order
/// of the headings would follow the alphabet of the active language and change when the user
/// switches it. The order here is the enum's own, which is the order `03` enumerates the
/// kinds in, and it is the same in both languages.
/// </para>
/// <para>
/// Immutable, and rebuilt whole by each read: a category with no Packages in it is not
/// created at all, so an empty heading can never be on screen.
/// </para>
/// </remarks>
public sealed class PackageCategoryGroup
{
    /// <summary>Groups the entries of one kind under its heading.</summary>
    /// <param name="type">The declared kind every entry in <paramref name="entries"/> has.</param>
    /// <param name="entries">The Packages of that kind, in the order the catalog listed them.</param>
    public PackageCategoryGroup(PackageType type, IReadOnlyList<PackageCatalogEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);

        Type = type;
        Title = PackageText.Type(type);
        Entries = entries;

        // Stated rather than left to be counted by eye. A category the user has collapsed or
        // scrolled past still says how much is under it, which is what makes the page usable
        // as the catalog grows — the reason it exists at all.
        CountText = Strings.Format("Browse_Category_Count", entries.Count);
    }

    /// <summary>The kind this group is of.</summary>
    public PackageType Type { get; }

    /// <summary>That kind as a heading, already localized.</summary>
    public string Title { get; }

    /// <summary>How many Packages are in this category, already localized.</summary>
    public string CountText { get; }

    /// <summary>The Packages of this kind. Never empty — an empty group is not created.</summary>
    public IReadOnlyList<PackageCatalogEntry> Entries { get; }
}
