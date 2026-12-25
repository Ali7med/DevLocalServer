using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevServer.App.Presentation;
using DevServer.App.Resources;
using DevServer.App.Services;
using DevServer.Core.Abstractions;
using DevServer.Core.Configuration;
using DevServer.Core.Domain;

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
    private readonly IApplicationSettingsService? _settings;
    private readonly MailCatcher? _mail;
    private readonly ProblemsWatch? _problems;
    private readonly IDialogService? _dialogs;
    private readonly SynchronizationContext? _screen = SynchronizationContext.Current;
    private readonly IDisposable _following;

    private readonly NavigationItem _mailItem = new(Strings.Nav_Mail, typeof(MailViewModel));

    private readonly NavigationItem _databases = new(Strings.Nav_Databases, typeof(DatabasesViewModel));

    private readonly NavigationItem _services = new(Strings.Nav_Services, typeof(ServicesViewModel));

    private readonly NavigationItem _problemsItem = new(Strings.Nav_Problems, typeof(LogsViewModel));

    private readonly NavigationItem _check = new(Strings.Nav_Check, typeof(DiagnosticsViewModel));

    private readonly NavigationItem _downloads = new(Strings.Nav_Downloads, typeof(DownloadsViewModel)) { IsAtFoot = true };

    /// <summary>What an ordinary user never needs (CR-24, CR-57): projects are given an environment by themselves.</summary>
    private readonly NavigationItem _environments = new(Strings.Nav_Environments, typeof(EnvironmentsViewModel));

    private bool _disposed;

    [ObservableProperty]
    private ObservableObject? currentViewModel;

    [ObservableProperty]
    private NavigationItem? selectedItem;

    public ShellViewModel(
        INavigationService navigation,
        UpdateViewModel update,
        LiveWork live,
        Leaving? leaving = null,
        IApplicationSettingsService? settings = null,
        MailCatcher? mail = null,
        ProblemsWatch? problems = null,
        IDialogService? dialogs = null)
    {
        _dialogs = dialogs;
        Leaving = leaving;
        _settings = settings;
        _mail = mail;
        _problems = problems;
        _live = live;
        Update = update;
        _navigation = navigation;

        // Made for this window, whose language is theirs.
        var open = _navigation.Current?.GetType();
        _navigation.Forget();
        _navigation.Navigated += OnNavigated;

        // How everything is comes first, then what the user has, then what it is made with. What is wrong has one place,
        // whichever of the three pages knows about it. At the foot is what nobody works in.
        NavigationItems =
        [
            new NavigationItem(Strings.Nav_Home, typeof(HomeViewModel)),
            new NavigationItem(Strings.Nav_Projects, typeof(ProjectsViewModel)),
            _databases,
            new NavigationItem(Strings.Nav_Packages, typeof(PackagesViewModel)) { Within = [typeof(PackageBrowserViewModel)] },
            _services,
            _problemsItem,
            _downloads,
            new NavigationItem(Strings.Nav_Settings, typeof(SettingsViewModel)) { IsAtFoot = true },
        ];

        _problemsItem.Tabs.Add(new NavigationItem(Strings.Nav_Errors, typeof(LogsViewModel)));
        _problemsItem.Tabs.Add(new NavigationItem(Strings.Nav_Dumps, typeof(DumpsViewModel)));
        _problemsItem.Tabs.Add(_check);

        ShowAdvanced();
        ShowPlaces();

        Title = Strings.App_Title;
        Subtitle = Strings.App_Subtitle;

        _following = live.Follow(ShowDownloads, _ =>
        {
            // What is installed is another set now, and what catches mail may be in it.
            LookingForMail = LookForMailAsync();
            return true;
        });

        if (_settings is not null)
        {
            _settings.Changed += OnSettingsChanged;
        }

        if (_problems is not null)
        {
            _problems.Changed += OnProblemsChanged;
            OnProblemsChanged(this, EventArgs.Empty);
        }

        LookingForMail = LookForMailAsync();

        if (open is not null && NavigationItems.Any(item => item.Holds(open)))
        {
            // The language was changed, and this window takes the place of the one that was there. The user is still where
            // they changed it.
            _navigation.NavigateTo(open);
        }
        else
        {
            // Selecting the first item performs the initial navigation through the same path
            // every later navigation takes — there is no separate "startup" route.
            SelectedItem = NavigationItems[0];
        }
    }

    public ObservableCollection<NavigationItem> NavigationItems { get; }

    /// <summary>Whether the page that is open is one of several under its entry.</summary>
    [ObservableProperty]
    private bool hasTabs;

    /// <summary>The look for the program that catches mail, while it goes on.</summary>
    internal Task LookingForMail { get; private set; } = Task.CompletedTask;

    [RelayCommand]
    private void ShowTab(NavigationItem? tab)
    {
        // To its own page, also from one that was opened from it.
        if (tab is not null && (!tab.IsCurrent || CurrentViewModel?.GetType() != tab.ViewModelType))
        {
            _navigation.NavigateTo(tab.IsCurrent ? tab.ViewModelType : tab.Last);
        }
    }

    private void ShowPlaces()
    {
        for (var place = 1; place <= NavigationItems.Count; place++)
        {
            NavigationItems[place - 1].Keys = Shortcut.KeysOfPlace(place);
        }
    }

    /// <summary>Puts the page for whoever wants more behind the services, or takes it away.</summary>
    private void ShowAdvanced() => Show(_environments, _settings?.Current.ShowAdvanced == true, after: _services);

    /// <summary>Puts an entry into the menu behind another one, or takes it out.</summary>
    private void Show(NavigationItem item, bool isShown, NavigationItem after)
    {
        if (isShown == NavigationItems.Contains(item))
        {
            return;
        }

        if (isShown)
        {
            NavigationItems.Insert(NavigationItems.IndexOf(after) + 1, item);
        }
        else
        {
            // Nobody can stay on a page that has no entry.
            if (SelectedItem == item)
            {
                SelectedItem = NavigationItems[0];
            }

            NavigationItems.Remove(item);
        }

        ShowPlaces();
    }

    private void OnSettingsChanged(object? sender, ApplicationSettings settings) => OnScreen(ShowAdvanced);

    private void OnProblemsChanged(object? sender, EventArgs e) => OnScreen(() =>
    {
        foreach (var item in new[] { _problemsItem, _check })
        {
            item.NewsHint = _problems?.Text ?? string.Empty;
            item.News = item.NewsHint.Length > 0 ? "!" : string.Empty;
            item.IsBadNews = true;
        }
    });

    /// <summary>The settings and the watcher speak from threads of their own.</summary>
    private void OnScreen(Action work)
    {
        if (_screen is { } screen && screen != SynchronizationContext.Current)
        {
            screen.Post(_ => work(), null);
        }
        else
        {
            work();
        }
    }

    /// <summary>Mail is in the menu only when there is something that catches it.</summary>
    private async Task LookForMailAsync()
    {
        if (_mail is null)
        {
            return;
        }

        bool isThere;

        try
        {
            isThere = await _mail.FindAsync().ConfigureAwait(true) is not null;
        }
        catch (Exception)
        {
            // What is in the menu stays. The page that reads the same says what is wrong.
            return;
        }

        if (!_disposed)
        {
            // After the databases: both are what the projects leave behind.
            Show(_mailItem, isThere, after: _databases);
        }
    }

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
            _navigation.NavigateTo(value.Last);
        }
    }

    /// <summary>Opens the entry at this place of the menu, counted from one. False when there is none.</summary>
    internal bool GoTo(int place)
    {
        if (place < 1 || place > NavigationItems.Count)
        {
            return false;
        }

        var item = NavigationItems[place - 1];

        // A page can be open inside another one, and choosing what is chosen already changes nothing.
        if (item == SelectedItem && CurrentViewModel?.GetType() is { } open &&
            (item.Tabs.FirstOrDefault(tab => tab.Holds(open)) ?? item) is { } outer && outer.ViewModelType != open)
        {
            _navigation.NavigateTo(outer.ViewModelType);
        }

        SelectedItem = item;
        return true;
    }

    /// <summary>One step back on the page that is open. Only the projects have pages inside their page.</summary>
    [RelayCommand]
    private void GoBack() => Run((CurrentViewModel as ProjectsViewModel)?.BackCommand);

    /// <summary>Opens the form for a new Project, whichever page is open.</summary>
    internal void NewProject() => Run(Projects()?.ShowNewCommand);

    /// <summary>Asks for a folder in Windows' own window. Closed without an answer, it leaves the page that is open as it is.</summary>
    internal void OpenFolder()
    {
        if (_dialogs?.PickFolder(Strings.Projects_Browse_Title) is { } folder)
        {
            OpenFolders([folder]);
        }
    }

    /// <summary>Opens folders as projects, whichever page is open. For those that are dropped on the window.</summary>
    internal void OpenFolders(IReadOnlyList<string> folders)
    {
        if (folders.Count > 0)
        {
            _ = Projects()?.OpenFoldersAsync(folders);
        }
    }

    /// <summary>Opens a project's own page, and starts it there when that is wanted. For the menu of the tray icon.</summary>
    internal void OpenProject(ProjectId project, bool start) => Projects()?.OpenWhenListed(project, start);

    /// <summary>Opens the page on which every server says how it is, and what can be done when it is not well.</summary>
    internal void ShowServers()
    {
        _navigation.NavigateTo(typeof(HomeViewModel));

        // It may have been open already, and what this is about has just happened.
        Run((CurrentViewModel as HomeViewModel)?.RefreshCommand);
    }

    /// <summary>As a button would: not while it is still at what it was asked for before.</summary>
    private static void Run(ICommand? command)
    {
        if (command?.CanExecute(null) == true)
        {
            command.Execute(null);
        }
    }

    private ProjectsViewModel? Projects()
    {
        if (CurrentViewModel is not ProjectsViewModel)
        {
            _navigation.NavigateTo(typeof(ProjectsViewModel));
        }

        return CurrentViewModel as ProjectsViewModel;
    }

    /// <summary>Shows what was navigated to, and points the rail at it when it has an entry.</summary>
    /// <remarks>
    /// Whoever asked named a page and not a place in the menu, so that a page can move from one entry to
    /// another and every button that leads to it still does. The entry that holds it is highlighted,
    /// because a rail pointing at Projects over the Packages screen is the shell disagreeing with itself
    /// about where the user is; and it remembers the page, to open it again when it is chosen.
    /// </remarks>
    private void OnNavigated(object? sender, ObservableObject viewModel)
    {
        CurrentViewModel = viewModel;
        _live.IsWatched = viewModel is DownloadsViewModel;

        if (viewModel is SettingsViewModel settings)
        {
            // The button in the menu and the card on the page are one offer.
            settings.Update = Update;
        }

        var page = viewModel.GetType();
        var destination = NavigationItems.FirstOrDefault(item => item.Holds(page));

        if (destination is not null)
        {
            destination.Last = page;

            foreach (var tab in destination.Tabs)
            {
                tab.IsCurrent = tab.Holds(page);
                tab.Last = tab.IsCurrent ? page : tab.Last;
            }

            HasTabs = destination.Tabs.Count > 1;
        }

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
    /// Says beside Downloads what is on its way and what ended since that page was last open (CR-87).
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

        if (_settings is not null)
        {
            _settings.Changed -= OnSettingsChanged;
        }

        if (_problems is not null)
        {
            _problems.Changed -= OnProblemsChanged;
        }

        _following.Dispose();
        Update.Dispose();
        _disposed = true;
    }
}
