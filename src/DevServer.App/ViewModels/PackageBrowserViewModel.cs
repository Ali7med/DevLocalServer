using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevServer.App.Presentation;
using DevServer.App.Resources;
using DevServer.App.Services;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.PackageManager;
using DevServer.Core.Modules.RepositoryManager;
using DevServer.Core.Results;
using Microsoft.Extensions.Logging;

namespace DevServer.App.ViewModels;

/// <summary>
/// Every Package this application declares, under the kind that declares it — and the one
/// preference that decides which of them the Packages list shows.
/// </summary>
/// <remarks>
/// <para>
/// The Packages screen answers "what do I have and what can I do about it". It cannot answer
/// "what is there", because what it shows is already filtered by the user's own preference
/// and its chooser is a flat list of names. This page is the unfiltered view: the whole
/// catalog, grouped, with the preference editable from the same place the whole catalog is
/// visible.
/// </para>
/// <para>
/// <b>The grouping introduces nothing.</b> A Package's category is the
/// <see cref="PackageType"/> its declaration states — Rule 3's classification by role rather
/// than by product — read through the Repository Manager's search result and worded once by
/// <see cref="PackageText"/>. There is no category field, no per-tool table, and no place in
/// this file where one Package is treated differently from another.
/// </para>
/// <para>
/// <b>The visibility rule is not restated here either.</b> "Empty means everything",
/// "anything installed is always shown", and "everything ticked is stored as empty" all live
/// in <see cref="CatalogVisibility"/>, which the Packages screen reads too. A second copy
/// would not fail — it would quietly disagree, and the user would meet the disagreement as a
/// Package that vanished from one screen and not the other.
/// </para>
/// <para>
/// Two questions per Package rather than four. This page shows no versions and offers no
/// operation, so it never asks for the declared version list; the read still costs no
/// network traffic, because search and status are answered from the shipped catalog and the
/// local record (`14` §12.2).
/// </para>
/// <para>
/// Nothing here blocks the user-interface thread, the read is cancellable, and no visual
/// value appears in this file — the view resolves all of them from the design system.
/// </para>
/// </remarks>
public sealed partial class PackageBrowserViewModel : ObservableObject, ITabPage
{
    private readonly IRepositoryOperations _repositories;
    private readonly IPackageOperations _packages;
    private readonly CopiesElsewhere _copies;

    /// <summary>
    /// Application Configuration, for the preference this page shares with the list screen.
    /// </summary>
    private readonly IApplicationSettingsService _settings;

    /// <summary>
    /// The way back to the list this page was opened from.
    /// </summary>
    /// <remarks>
    /// A destination rather than a window, so this page never learns that a window exists
    /// (§7.2 rule 2). The shell decides which view renders it, and the return trip goes
    /// through the same service the arrival did rather than through a remembered caller —
    /// a page that closed itself would have to know who opened it.
    /// </remarks>
    private readonly INavigationService _navigation;
    private readonly LiveWork _live;
    private readonly ILogger<PackageBrowserViewModel> _log;
    private IDisposable? _following;

    /// <summary>Whether the catalog is being read right now.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(LoadCommand))]
    [NotifyCanExecuteChangedFor(nameof(ApplyChoicesCommand))]
    private bool isLoading;

    /// <summary>Whether a read has completed, whatever it found.</summary>
    /// <remarks>
    /// Raised only after the groups hold the result, so no state on this page ever describes
    /// a catalog that is not there yet.
    /// </remarks>
    [ObservableProperty]
    private bool hasLoaded;

    /// <summary>Whether the catalog was read and declares nothing.</summary>
    /// <remarks>
    /// A state of its own. "Nothing is declared" and "nothing could be read" leave the same
    /// empty page and mean opposite things.
    /// </remarks>
    [ObservableProperty]
    private bool isEmpty;

    /// <summary>Whether anything was reported while the catalog was read.</summary>
    [ObservableProperty]
    private bool hasNotices;

    /// <summary>
    /// What to say when the catalog could not be read at all. Empty when there is nothing
    /// to say.
    /// </summary>
    /// <remarks>
    /// Reserved for the case no module reported: an exception, which §17.2 treats as a
    /// defect. It is a fixed sentence with no detail in it, because the detail is a stack
    /// trace and a path and `11` forbids putting either in front of a user.
    /// </remarks>
    [ObservableProperty]
    private string statusMessage = string.Empty;

    /// <summary>What saving the preference came to, already localized. Empty until it is saved.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasChoicesMessage))]
    private string choicesMessage = string.Empty;

    /// <summary>
    /// Whether <see cref="ChoicesMessage"/> reports a refusal rather than a save.
    /// </summary>
    /// <remarks>
    /// Kept apart from the sentence so the view can colour it without parsing it, and so the
    /// meaning survives for a user who cannot distinguish the two colours — the sentence
    /// says which it is in words as well (`11`).
    /// </remarks>
    [ObservableProperty]
    private bool choicesFailed;

    /// <summary>Creates the page over the two module contracts it asks and the preference it edits.</summary>
    /// <param name="repositories">
    /// The Repository Manager: every declared Package with the kind it declares. Reached
    /// rather than the catalog directly, because §7.2 rule 2 forbids a ViewModel from
    /// reaching the catalog and `06` gives listing to this module.
    /// </param>
    /// <param name="packages">
    /// The Package Manager: whether each Package is on this machine, and whether an update
    /// can be taken — the two answers the install state is derived from.
    /// </param>
    /// <param name="settings">
    /// Application Configuration, holding which Packages the catalog list shows.
    /// </param>
    /// <param name="navigation">The way back to the list this page was opened from.</param>
    /// <param name="live">What is running now.</param>
    /// <param name="log">
    /// Where a defect goes. The user is told the catalog could not be read; what actually
    /// happened is written here, which is the split `11` requires.
    /// </param>
    public PackageBrowserViewModel(
        IRepositoryOperations repositories,
        IPackageOperations packages,
        CopiesElsewhere copies,
        IApplicationSettingsService settings,
        INavigationService navigation,
        LiveWork live,
        ILogger<PackageBrowserViewModel> log)
    {
        _live = live;
        _repositories = repositories;
        _packages = packages;
        _copies = copies;
        _settings = settings;
        _navigation = navigation;
        _log = log;

        Title = Strings.Browse_Title;
        Description = Strings.Browse_Description;
    }

    /// <summary>The page's heading.</summary>
    public string Title { get; }

    /// <summary>What the page is for, in one sentence.</summary>
    public string Description { get; }

    /// <summary>
    /// Every category that has a Package in it, in the order `03` enumerates the kinds.
    /// </summary>
    /// <remarks>
    /// Replaced wholesale by a completed read rather than added to as answers arrive: a
    /// half-filled catalog is indistinguishable from a short one, and the collection is
    /// bound, so every change to it has to happen on the user-interface thread.
    /// </remarks>
    public ObservableCollection<PackageCategoryGroup> Categories { get; } = [];

    /// <summary>Conditions reported while the catalog was read, already localized.</summary>
    /// <remarks>
    /// Shown beside the categories rather than instead of them. A repository that could not
    /// answer is the reason a Package the user knows exists may be missing from this page,
    /// and the rest of the catalog is still worth showing (`06`).
    /// </remarks>
    public ObservableCollection<string> Notices { get; } = [];

    /// <summary>Why the preference could not be saved, one sentence each. Empty on success.</summary>
    public ObservableCollection<string> ChoicesReasons { get; } = [];

    /// <summary>Whether there is anything to say about the last save.</summary>
    public bool HasChoicesMessage => ChoicesMessage.Length > 0;

    /// <summary>
    /// Every entry the last read produced, flat.
    /// </summary>
    /// <remarks>
    /// Held beside the groups because the two answer different questions: the groups are how
    /// the page is read, and this is what a save is computed from — and
    /// <see cref="CatalogVisibility.Store"/> needs the count of everything declared, not of
    /// everything in one category.
    /// </remarks>
    private IReadOnlyList<PackageCatalogEntry> _entries = [];

    /// <summary>While the page is on the screen (CR-87).</summary>
    public void Attach()
    {
        _left = false;
        _following ??= _live.Follow(ShowProgress, packages =>
        {
            // Not while the user is choosing: what was ticked and not saved would be gone.
            if (!IsIdle || _entries.Any(entry => entry.IsChosen != CatalogVisibility.IsChosen(_settings.Current.VisiblePackages, entry.PackageId)))
            {
                return false;
            }

            _ = LoadCommand.ExecuteAsync(null);
            return true;
        });
    }

    public void Detach()
    {
        _left = true;
        _following?.Dispose();
        _following = null;

        // It starts programs, and nobody is there to see what they answer.
        _lookingElsewhere?.Cancel();
    }

    /// <summary>Whether the page has been left.</summary>
    private bool _left;

    private void ShowProgress()
    {
        foreach (var entry in _entries)
        {
            entry.Progress = _live.Of(entry.PackageId);
        }
    }

    /// <summary>Whether the page is free to start something.</summary>
    private bool IsIdle => !IsLoading;

    /// <summary>
    /// Reads the whole catalog and groups it by the kind each Package declares.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Unfiltered on purpose. This is the one place the user can see a Package they have
    /// hidden, so applying the visibility preference to the page that edits it would make a
    /// hidden Package unreachable from the only control that could bring it back.
    /// </para>
    /// <para>
    /// Nothing here blocks the user-interface thread: every contract asked is already
    /// asynchronous, so there is no <c>Task.Run</c> wrapping a synchronous call (`13` §11.2
    /// rule 5), and the awaits continue on the captured context so the bound collections are
    /// only ever changed on the thread that owns them (rule 6).
    /// </para>
    /// <para>
    /// Cancellation is honoured throughout and is not a failure: a read abandoned because
    /// the user left leaves the previous page in place and says nothing.
    /// </para>
    /// </remarks>
    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(IsIdle))]
    private async Task LoadAsync(CancellationToken cancellationToken)
    {
        IsLoading = true;
        HasLoaded = false;
        IsEmpty = false;
        StatusMessage = string.Empty;

        try
        {
            await ReadAsync(cancellationToken).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            // Not a failure and not something to report. What is on screen is still the last
            // catalog this application actually established.
        }
        catch (Exception exception)
        {
            // Every condition a module can report arrives as a Problem, so anything arriving
            // as an exception is a defect (§17.2) — and a defect in a read must not take the
            // window down with it. What happened goes to the log in full; the user is told
            // the catalog could not be read, with no path and no exception text in it.
            _log.LogError(exception, "The package catalog could not be read");

            Categories.Clear();
            Notices.Clear();
            HasNotices = false;
            _entries = [];
            StatusMessage = Strings.Browse_LoadFailed;
        }
        finally
        {
            IsLoading = false;
        }
    }

    /// <summary>Returns to the list this page was opened from.</summary>
    /// <remarks>
    /// Explicit rather than implied by a change taking effect: a page that closed itself when
    /// the preference was saved would take the catalog away from a user who was part-way
    /// through choosing what to see in it.
    /// </remarks>
    [RelayCommand]
    private void GoBack() => _navigation.NavigateTo(typeof(PackagesViewModel));

    /// <summary>
    /// Saves which Packages the catalog list shows.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The same computation the Packages screen performs, through the same
    /// <see cref="CatalogVisibility.Store"/>: a locked entry counts as chosen because the
    /// list shows it regardless, and a preference naming every declared Package is stored as
    /// no preference so the next Package added to the catalog is not hidden by a choice made
    /// before it existed.
    /// </para>
    /// <para>
    /// This page does not re-filter itself afterwards. It shows the whole catalog by design,
    /// and the list screen re-reads the preference when it is next shown — so what changed is
    /// visible where the change applies, rather than by rows disappearing out of the page the
    /// user is still working in.
    /// </para>
    /// </remarks>
    [RelayCommand(CanExecute = nameof(IsIdle))]
    private async Task ApplyChoicesAsync()
    {
        var ticked = _entries
            .Where(entry => entry.IsChosen || entry.IsLocked)
            .Select(entry => entry.PackageId.Value)
            .ToArray();

        var saved = await _settings
            .UpdateAsync(current => current with
            {
                VisiblePackages = CatalogVisibility.Store(ticked, _entries.Count),
            })
            .ConfigureAwait(true);

        ChoicesReasons.Clear();

        if (saved.IsSuccess)
        {
            ChoicesFailed = false;
            ChoicesMessage = Strings.Browse_Saved;
            return;
        }

        ChoicesFailed = true;
        ChoicesMessage = Strings.Browse_SaveFailed;

        foreach (var text in Describe(saved.Problems))
        {
            ChoicesReasons.Add(text);
        }
    }

    /// <summary>Asks the two questions each entry is built from, then publishes the answers.</summary>
    private async Task ReadAsync(CancellationToken cancellationToken)
    {
        // An empty term matches everything, which is the whole point of this page.
        var outcome = await _repositories
            .SearchAsync(new SearchRequest(), cancellationToken)
            .ConfigureAwait(true);

        var chosen = _settings.Current.VisiblePackages;
        var entries = new List<PackageCatalogEntry>(outcome.Found.Count);

        // Seeded from the search and added to per Package, because a repository that could
        // not be consulted is reported by whichever question met it — dropping the ones the
        // update check reported would leave a Package showing "not installed" with no sign
        // that the answer was reached with a repository missing (`06`).
        var problems = new List<Problem>(outcome.Problems);

        foreach (var found in outcome.Found)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var status = await _packages
                .StatusAsync(found.PackageId, cancellationToken)
                .ConfigureAwait(true);

            var update = await _packages
                .AvailableUpdateAsync(found.PackageId, cancellationToken)
                .ConfigureAwait(true);

            problems.AddRange(update.Problems);

            entries.Add(new PackageCatalogEntry(
                found,
                status,
                update,
                CatalogVisibility.IsChosen(chosen, found.PackageId)));
        }

        Publish(entries, problems);

        LookElsewhere(entries);
    }

    /// <summary>The search for copies the user installed themselves, while it runs.</summary>
    internal Task LookingElsewhere { get; private set; } = Task.CompletedTask;

    private CancellationTokenSource? _lookingElsewhere;

    /// <summary>
    /// Asks, for every Package this application did not install, whether the machine already
    /// has it. After the page is on screen, for the reason <see cref="PackagesViewModel"/> gives.
    /// </summary>
    private void LookElsewhere(IReadOnlyList<PackageCatalogEntry> entries)
    {
        _lookingElsewhere?.Cancel();

        if (_left)
        {
            return;
        }

        var search = new CancellationTokenSource();
        _lookingElsewhere = search;

        LookingElsewhere = Task.WhenAll(entries
            .Where(entry => !entry.IsInstalled)
            .Select(async entry =>
            {
                var copy = await _copies.FindAsync(entry.PackageId, search.Token).ConfigureAwait(true);

                if (copy is not null && !search.IsCancellationRequested)
                {
                    entry.ShowCopyElsewhere();
                }
            }));
    }

    /// <summary>Puts a completed read in front of the user, and nothing before that.</summary>
    /// <remarks>
    /// One method because the order matters: the collections are filled first, then the
    /// states that describe them are raised. Raising <see cref="HasLoaded"/> earlier would
    /// let a binding read "loaded" while the page still held the previous catalog.
    /// </remarks>
    private void Publish(IReadOnlyList<PackageCatalogEntry> entries, IReadOnlyList<Problem> problems)
    {
        _entries = entries;
        ShowProgress();

        Categories.Clear();

        // Ordered by the enum's own values rather than by the headings, which are localized:
        // ordering by text would rearrange the page when the user switches language, and the
        // enum order is the order `03` enumerates the kinds in.
        foreach (var group in entries
            .GroupBy(entry => entry.Type)
            .OrderBy(group => (int)group.Key))
        {
            Categories.Add(new PackageCategoryGroup(group.Key, [.. group]));
        }

        Notices.Clear();

        foreach (var text in Describe(problems))
        {
            Notices.Add(text);
        }

        HasNotices = Notices.Count > 0;

        // Empty only when the read succeeded, found nothing, and had nothing to report.
        // "Nothing is declared" and "nothing was found because the only enabled repository
        // is unreachable" look identical to a user and mean opposite things (`14` §12.1).
        IsEmpty = Categories.Count == 0 && !HasNotices;
        HasLoaded = true;
    }

    /// <summary>Turns the reported conditions into distinct sentences.</summary>
    /// <remarks>
    /// Rendered through <see cref="ProblemText"/>, which resolves the stable code and never
    /// touches <see cref="Problem.Detail"/> — the detail is developer context holding paths
    /// and exception text, and `11` forbids surfacing it. Deduplicated by code, because one
    /// unreachable repository reported once per Package would read as one failure per
    /// Package.
    /// </remarks>
    private static IEnumerable<string> Describe(IReadOnlyList<Problem> problems)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var problem in problems)
        {
            if (seen.Add(problem.Code))
            {
                yield return ProblemText.Describe(problem);
            }
        }
    }
}
