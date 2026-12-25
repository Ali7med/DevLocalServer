using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using DevServer.App.Presentation;
using DevServer.App.Resources;
using DevServer.App.Services;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.RepositoryManager;

namespace DevServer.App.ViewModels;

/// <summary>
/// The Packages of the catalog, which of them are listed and which is chosen (CR-75), and what of them the user has
/// already from another source.
/// </summary>
/// <remarks>What is installed is asked of the modules by the page, which hands over the rows.</remarks>
public sealed partial class PackageList : ObservableObject
{
    private readonly IApplicationSettingsService _settings;
    private readonly CopiesElsewhere _copies;

    /// <param name="settings">Which Packages the user wants to see in the list.</param>
    /// <param name="copies">What the user has already, from another source.</param>
    public PackageList(IApplicationSettingsService settings, CopiesElsewhere copies)
    {
        _settings = settings;
        _copies = copies;
    }

    /// <summary>The Packages the catalog offers, in the order it offers them.</summary>
    /// <remarks>
    /// Replaced wholesale by a completed read rather than added to as answers arrive: a
    /// half-filled list is indistinguishable from a short one, and the collection is bound,
    /// so every change to it has to happen on the user-interface thread.
    /// </remarks>
    public ObservableCollection<PackageListItem> Packages { get; } = [];

    /// <summary>
    /// The last complete set of rows, before the visibility preference was applied.
    /// </summary>
    /// <remarks>
    /// Held so a change to the preference re-filters what is already in hand. Reloading
    /// instead would ask the modules four questions per Package to answer one about display.
    /// </remarks>
    private IReadOnlyList<PackageListItem> _all = [];

    /// <summary>
    /// Everything that is installed, whatever is typed in the search. <see cref="Packages"/> is only
    /// what the list shows, and is never the answer to what this computer has.
    /// </summary>
    public IEnumerable<PackageListItem> Installed => _all.Where(row => row.HasInstalledVersions);

    /// <summary>Every row, listed or not.</summary>
    public IReadOnlyList<PackageListItem> All => _all;

    /// <summary>The Package whose detail is showing.</summary>
    [ObservableProperty]
    private PackageListItem? selected;

    /// <summary>Which of the Packages are listed.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsAll))]
    [NotifyPropertyChangedFor(nameof(ShowsInstalled))]
    [NotifyPropertyChangedFor(nameof(ShowsUpdates))]
    private PackageFilter filter;

    public bool ShowsAll
    {
        get => Filter == PackageFilter.All;
        set => Choose(value, PackageFilter.All);
    }

    public bool ShowsInstalled
    {
        get => Filter == PackageFilter.Installed;
        set => Choose(value, PackageFilter.Installed);
    }

    public bool ShowsUpdates
    {
        get => Filter == PackageFilter.Updates;
        set => Choose(value, PackageFilter.Updates);
    }

    /// <summary>With how many there are, so that nobody has to look to know there are none.</summary>
    [ObservableProperty]
    private string updatesFilterText = Strings.Packages_Filter_Updates;

    /// <summary>Whether there is a catalog and nothing in it is what was asked for.</summary>
    [ObservableProperty]
    private bool nothingMatches;

    [ObservableProperty]
    private bool hasCatalog;

    private void Choose(bool chosen, PackageFilter value)
    {
        if (chosen)
        {
            Filter = value;
        }
    }

    /// <summary>What is typed in the search. The list follows it while it is typed.</summary>
    /// <remarks>See <see cref="IsListed"/> for what matches.</remarks>
    [ObservableProperty]
    private string searchTerm = string.Empty;

    partial void OnFilterChanged(PackageFilter value) => ShowRows();

    partial void OnSearchTermChanged(string value) => ShowRows();

    /// <summary>
    /// Whether a row is listed now. What is typed looks through everything, also what the user chose not
    /// to see in the list, and through the descriptions: one server is found by who looks for another it stands in for.
    /// </summary>
    private bool IsListed(PackageListItem row)
    {
        var term = SearchTerm.Trim();

        var asked = term.Length == 0
            ? CatalogVisibility.IsVisible(_settings.Current.VisiblePackages, row.PackageId, row.HasInstalledVersions)
            : new SearchRequest { Term = term }.Accepts(row.PackageId, row.Name) ||
                row.Description.Contains(term, StringComparison.CurrentCultureIgnoreCase);

        return asked && Filter switch
        {
            PackageFilter.Installed => row.HasInstalledVersions,
            PackageFilter.Updates => row.IsUpdateAvailable,
            _ => true,
        };
    }

    /// <summary>
    /// Brings the list to what is asked for. Rows that stay are left alone, so that the chosen one keeps
    /// what the user is typing in its settings.
    /// </summary>
    private void ShowRows()
    {
        var wanted = _all.Where(IsListed).ToList();

        for (var index = Packages.Count - 1; index >= 0; index--)
        {
            if (!wanted.Contains(Packages[index]))
            {
                Packages.RemoveAt(index);
            }
        }

        for (var index = 0; index < wanted.Count; index++)
        {
            if (index >= Packages.Count || !ReferenceEquals(Packages[index], wanted[index]))
            {
                Packages.Insert(index, wanted[index]);
            }
        }

        HasCatalog = _all.Count > 0;
        NothingMatches = HasCatalog && Packages.Count == 0;

        if (Selected is null || !Packages.Contains(Selected))
        {
            Selected = Packages.FirstOrDefault();
        }
    }

    /// <summary>Puts the rows of a new read in the place of the old ones.</summary>
    /// <param name="previous">The Package to choose again: its row is another object now.</param>
    public void Replace(IReadOnlyList<PackageListItem> rows, PackageId? previous)
    {
        ArgumentNullException.ThrowIfNull(rows);

        // Kept whole, so the chooser can offer every Package the catalog declares even while
        // the list shows a subset. Filtering the source would make a Package unreachable the
        // moment it was hidden, including from the control that hides it.
        _all = rows;

        var updates = rows.Count(row => row.IsUpdateAvailable);
        UpdatesFilterText = updates == 0
            ? Strings.Packages_Filter_Updates
            : Strings.Format(nameof(Strings.Packages_Filter_UpdatesCount), updates);

        // The same Package is a new row after a read, and is chosen again before the list is filled:
        // choosing the first one in between would read its details for nothing.
        var chosen = rows.FirstOrDefault(row => row.PackageId == previous && IsListed(row));
        Packages.Clear();

        if (chosen is not null)
        {
            Packages.Add(chosen);
            Selected = chosen;
        }

        ShowRows();
    }

    /// <summary>Empties the list after a read that failed.</summary>
    public void Clear()
    {
        Packages.Clear();
        Selected = null;
    }

    /// <summary>
    /// Whether the page has been left. That stops the search for copies: it starts programs, and nobody is there
    /// to see what they answer.
    /// </summary>
    public bool IsLeft
    {
        get;
        set
        {
            field = value;

            if (value)
            {
                _lookingElsewhere?.Cancel();
            }
        }
    }

    /// <summary>The search for copies the user installed themselves, while it runs.</summary>
    internal Task LookingElsewhere { get; private set; } = Task.CompletedTask;

    private CancellationTokenSource? _lookingElsewhere;

    /// <summary>
    /// Asks, for every Package this application did not install, whether the machine already
    /// has it.
    /// </summary>
    /// <remarks>
    /// After the list is on screen and never before it. Confirming a version starts the tool
    /// that was found, and one that is slow to answer must not hold back the whole list or keep
    /// the buttons disabled. A newer read replaces a search still running, whose rows are gone.
    /// What was looked for before is remembered, also from another page.
    /// </remarks>
    public void LookElsewhere()
    {
        _lookingElsewhere?.Cancel();

        if (IsLeft)
        {
            return;
        }

        var search = new CancellationTokenSource();
        _lookingElsewhere = search;

        LookingElsewhere = Task.WhenAll(_all
            .Where(row => !row.HasInstalledVersions)
            .Select(async row =>
            {
                var copy = await _copies.FindAsync(row.PackageId, search.Token).ConfigureAwait(true);

                if (copy is not null && !search.IsCancellationRequested)
                {
                    row.ShowCopyElsewhere(copy);
                }
            }));
    }
}
