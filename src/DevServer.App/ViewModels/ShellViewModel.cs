using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using DevServer.App.Resources;
using DevServer.App.Services;

namespace DevServer.App.ViewModels;

/// <summary>
/// The shell: which destinations exist, and which one is showing.
/// </summary>
/// <remarks>
/// Holds no application state of its own. It converts a selection in the rail into a
/// navigation request, and reflects whatever the navigation service reports as current.
/// </remarks>
public sealed partial class ShellViewModel : ObservableObject, IDisposable
{
    private readonly INavigationService _navigation;
    private readonly LiveWork _live;
    private readonly NavigationItem _downloads = new(Strings.Nav_Downloads, typeof(DownloadsViewModel));
    private readonly IDisposable _following;
    private bool _disposed;

    [ObservableProperty]
    private ObservableObject? currentViewModel;

    [ObservableProperty]
    private NavigationItem? selectedItem;

    public ShellViewModel(INavigationService navigation, UpdateViewModel update, LiveWork live, Leaving? leaving = null)
    {
        Leaving = leaving;
        _live = live;
        Update = update;
        _navigation = navigation;
        _navigation.Navigated += OnNavigated;

        NavigationItems =
        [
            new NavigationItem(Strings.Nav_Home, typeof(HomeViewModel)),
            new NavigationItem(Strings.Nav_Packages, typeof(PackagesViewModel)),

            // After Packages, because a service belongs to something installed and reading
            // the rail in order is how a user finds out. Navigating here starts nothing —
            // CR-16 — so its position costs no more than the read it performs.
            new NavigationItem(Strings.Nav_Services, typeof(ServicesViewModel)),

            // A database is inside a service, and is what the user means by "my data" (CR-66).
            new NavigationItem(Strings.Nav_Databases, typeof(DatabasesViewModel)),

            // Environments before Projects: a Project's Environment picker reads what is
            // already defined, so a user who follows the rail top to bottom has something
            // to assign before the screen that asks them to.
            new NavigationItem(Strings.Nav_Environments, typeof(EnvironmentsViewModel)),
            new NavigationItem(Strings.Nav_Projects, typeof(ProjectsViewModel)),

            // Beside Projects: it is what their own code says (CR-72).
            new NavigationItem(Strings.Nav_Dumps, typeof(DumpsViewModel)),

            // After Projects: diagnostics reads across Packages, Services and Projects
            // together (`07`'s five categories), so a user following the rail top to
            // bottom has met everything a finding could name before reaching the screen
            // that reports on all of it at once.
            new NavigationItem(Strings.Nav_Diagnostics, typeof(DiagnosticsViewModel)),

            // Beside Diagnostics: that says what is wrong, and this is where the reason is.
            new NavigationItem(Strings.Nav_Logs, typeof(LogsViewModel)),
            _downloads,
            new NavigationItem(Strings.Nav_Settings, typeof(SettingsViewModel)),
        ];

        Title = Strings.App_Title;
        Subtitle = Strings.App_Subtitle;

        _following = live.Follow(ShowDownloads);

        // Selecting the first item performs the initial navigation through the same path
        // every later navigation takes — there is no separate "startup" route.
        SelectedItem = NavigationItems[0];
    }

    public ObservableCollection<NavigationItem> NavigationItems { get; }

    /// <summary>The offer of a newer DevServer, hidden while there is none.</summary>
    public UpdateViewModel Update { get; }

    /// <summary>Whether DevServer closes as soon as its work is done, and what it says about that.</summary>
    public Leaving? Leaving { get; }

    public string Title { get; }

    public string Subtitle { get; }

    /// <summary>Guards the rail against navigating in answer to its own selection moving.</summary>
    /// <remarks>
    /// True only while <see cref="OnNavigated"/> is bringing the rail into agreement with a
    /// navigation that came from somewhere else — the overview's quick actions. Without it,
    /// reflecting the destination would raise a second navigation to the destination
    /// already reached, and the container would build a second view model for the screen
    /// the user is already looking at.
    /// </remarks>
    private bool _reflecting;

    partial void OnSelectedItemChanged(NavigationItem? value)
    {
        if (value is not null && !_reflecting)
        {
            _navigation.NavigateTo(value.ViewModelType);
        }
    }

    /// <summary>Shows what was navigated to, and points the rail at it when it has an entry.</summary>
    /// <remarks>
    /// A destination the rail does not carry — the catalog, reached from the Packages
    /// screen — leaves the selection where it was, which is true: it is the same
    /// destination looked at whole. A destination the rail does carry moves the highlight,
    /// because a rail pointing at Home over the Packages screen is the shell disagreeing
    /// with itself about where the user is.
    /// </remarks>
    private void OnNavigated(object? sender, ObservableObject viewModel)
    {
        CurrentViewModel = viewModel;
        _live.IsWatched = viewModel is DownloadsViewModel;

        var destination = NavigationItems
            .FirstOrDefault(item => item.ViewModelType == viewModel?.GetType());

        if (destination is null || destination == SelectedItem)
        {
            return;
        }

        _reflecting = true;

        try
        {
            SelectedItem = destination;
        }
        finally
        {
            _reflecting = false;
        }
    }

    /// <summary>
    /// Says beside Downloads what is on its way, and what ended since that page was last open (CR-87).
    /// </summary>
    private void ShowDownloads()
    {
        var percent = _live.Percent is { } known ? $"{known}%" : null;

        _downloads.IsPaused = _live.IsPaused;
        _downloads.Running = _live.Running == 0 ? string.Empty : percent ?? _live.Running.ToString(CultureInfo.CurrentCulture);
        _downloads.RunningHint = _live.Running == 0 ? string.Empty
            : Strings.Format(_live.IsPaused ? nameof(Strings.Nav_Downloads_Paused) : nameof(Strings.Nav_Downloads_Running), _live.Running)
                + (percent is null ? string.Empty : $" ({percent})");

        _downloads.IsBadNews = _live.Failed > 0;
        _downloads.News = _live.Finished == 0 ? string.Empty : _live.Finished.ToString(CultureInfo.CurrentCulture);
        _downloads.NewsHint = _live.Finished == 0 ? string.Empty
            : _live.Failed > 0 ? Strings.Format(nameof(Strings.Nav_Downloads_Failed), _live.Finished, _live.Failed)
            : Strings.Format(nameof(Strings.Nav_Downloads_Finished), _live.Finished);
    }

    /// <summary>
    /// Unsubscribes from the navigation service.
    /// </summary>
    /// <remarks>
    /// The navigation service outlives the shell — the shell is rebuilt whenever the
    /// language changes. Without this, every rebuild would leave a dead shell subscribed
    /// and still reacting to navigation.
    /// </remarks>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _navigation.Navigated -= OnNavigated;
        _following.Dispose();
        Update.Dispose();
        _disposed = true;
    }
}
