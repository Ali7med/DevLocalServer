using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevServer.App.Presentation;
using DevServer.App.Resources;
using DevServer.App.Services;
using DevServer.Core.Abstractions;
using DevServer.Core.Configuration;
using DevServer.Core.Domain;
using DevServer.Core.Modules.PackageManager;
using Microsoft.Extensions.Logging;

namespace DevServer.App.ViewModels;

/// <summary>How everything is, in one word.</summary>
public enum HomeState
{
    /// <summary>The machine has not answered yet.</summary>
    Unknown = 0,

    /// <summary>Something runs, and nothing is known to be wrong.</summary>
    Good,

    /// <summary>Something is wrong that the user can do something about.</summary>
    Attention,

    /// <summary>Nothing runs, and nothing is wrong with that.</summary>
    Resting,
}

/// <summary>One figure about the system, which leads to the page that says more.</summary>
public sealed record HomeFact(string Title, string Value, string Note, Type Page)
{
    /// <summary>What a screen reader says for it.</summary>
    public override string ToString() => string.Join(", ", new[] { Title, Value, Note }.Where(part => part.Length > 0));
}

/// <summary>
/// Home: how the system is, its servers with a button to start and stop each, and the projects.
/// </summary>
/// <remarks>
/// <para>
/// <b>It owns no answer.</b> The servers and the projects are the same parts the other pages use, so pressing Start here is
/// pressing Start there. What is only here is the sentence at the top, and it is made of what those two say.
/// </para>
/// <para>
/// <b>Nothing starts because this was opened</b> (CR-16).
/// </para>
/// </remarks>
public sealed partial class HomeViewModel : ObservableObject
{
    /// <summary>More than this and Home stops being a place to look over.</summary>
    internal const int MostProjects = 5;

    /// <summary>How many names stand under a figure before the rest is a number.</summary>
    private const int MostNames = 2;

    private readonly INavigationService _navigation;
    private readonly IInstalledServices _installed;
    private readonly IPackageOperations _packages;
    private readonly IDatabases _databases;
    private readonly IDatabaseBackups _backups;
    private readonly IKeptDiskUsage _usage;
    private readonly IApplicationSettingsService _settings;
    private readonly IDialogService _dialogs;
    private readonly IClock _clock;
    private readonly ILogger<HomeViewModel> _log;

    private CancellationTokenSource? _left;

    public HomeViewModel(
        ProjectsViewModel projects,
        LiveWork live,
        INavigationService navigation,
        IInstalledServices installed,
        IPackageOperations packages,
        IDatabases databases,
        IDatabaseBackups backups,
        IKeptDiskUsage usage,
        IApplicationSettingsService settings,
        IDialogService dialogs,
        IClock clock,
        ILogger<HomeViewModel> log)
    {
        ArgumentNullException.ThrowIfNull(projects);

        ProjectList = projects;
        Servers = projects.Running ?? throw new ArgumentException("The projects have no servers beside them.", nameof(projects));
        Live = live;
        _navigation = navigation;
        _installed = installed;
        _packages = packages;
        _databases = databases;
        _backups = backups;
        _usage = usage;
        _settings = settings;
        _dialogs = dialogs;
        _clock = clock;
        _log = log;
    }

    public string Title { get; } = Strings.Nav_Home;

    /// <summary>The Projects page itself, so that starting from here is starting from there.</summary>
    public ProjectsViewModel ProjectList { get; }

    public ServersViewModel Servers { get; }

    public LiveWork Live { get; }

    // ----- how everything is ----------------------------------------------------------

    [ObservableProperty]
    private HomeState state;

    [ObservableProperty]
    private string headline = Strings.Home_State_Looking;

    /// <summary>What <see cref="Headline"/> is about: names, or how many run.</summary>
    [ObservableProperty]
    private string headlineNote = string.Empty;

    /// <summary>Nothing is installed that could run and there is no project: the page is the ways to begin.</summary>
    [ObservableProperty]
    private bool isNew;

    [ObservableProperty]
    private bool hasServers;

    [ObservableProperty]
    private bool hasProjects;

    /// <summary>Told again after everything that can change it, and only from what is already known.</summary>
    internal void ShowState()
    {
        ShowProjects();
        HasServers = Servers.Services.Count > 0;
        IsNew = ProjectList.IsEmpty && Servers is { HasLoaded: true, NothingControllable: true };

        if (!Servers.HasLoaded && Servers.Services.Count == 0 && Servers.StatusMessage.Length == 0)
        {
            // What was said before stays while it is read again.
            return;
        }

        var wrong = Servers.Services.Where(server => server.IsTroubled).Select(server => (Name: server.Label, Reason: ReasonOf(server)))
            .Concat(ProjectList.Projects.Where(project => project.IsSiteWrong || project.Failure.Length > 0)
                .Select(project => (project.Name, Reason: project.Failure.Length > 0 ? project.Failure : project.SiteWarning)))
            .ToArray();
        var servers = Servers.Services.Count(server => server.IsRunning);
        var projects = ProjectList.Projects.Count(project => project.IsRunning);

        (State, Headline, HeadlineNote) =
            wrong.Length > 0 ? (HomeState.Attention, Strings.Home_State_Attention, wrong is [{ Reason.Length: > 0 } only]
                ? Because(only.Name, only.Reason)
                : Named([.. wrong.Select(one => one.Name)], MostNames + 1))
            : Servers.StatusMessage.Length > 0 ? (HomeState.Attention, Strings.Home_State_Attention, Servers.StatusMessage)
            : servers > 0 ? (HomeState.Good, Strings.Home_State_Good, Strings.Format(
                nameof(Strings.Home_State_Good_Note), servers, Servers.Services.Count, projects, ProjectList.Projects.Count))
            : IsNew ? (HomeState.Resting, Strings.Home_State_New, Strings.Home_State_New_Note)
            : (HomeState.Resting, Strings.Home_State_Resting, Servers.HasLastSet
                ? Strings.Format(nameof(Strings.Home_State_Resting_Last), Named(Servers.LastNames, MostNames + 1))
                : Strings.Home_State_Resting_Note);
    }

    private static string ReasonOf(HomeServiceItem server) =>
        server.Failure.Length > 0 ? server.Failure
        : server.TerminatedUnexpectedly ? Strings.Home_Services_Terminated
        : server.RequirementNotRunning ? Strings.Home_Services_RequirementNotRunning
        : string.Empty;

    /// <summary>What a server said when it failed begins with its name already.</summary>
    private static string Because(string name, string reason) =>
        reason.Contains(name.Trim('\u200E'), StringComparison.Ordinal) ? reason : $"{name}: {reason}";

    private static string Named(IReadOnlyList<string> names, int most) => names.Count > most
        ? Strings.Format(nameof(Strings.Home_Services_NamesMore), string.Join(", ", names.Take(most)), names.Count - most)
        : string.Join(", ", names);

    // ----- the projects ---------------------------------------------------------------

    /// <summary>
    /// The running ones first. The order is worked out when the page opens and stays: a row that moved when its Start was
    /// pressed would leave another one under the pointer.
    /// </summary>
    public ObservableCollection<ProjectListItem> Projects { get; } = [];

    /// <summary>The way to the rest, with how many there are.</summary>
    [ObservableProperty]
    private string allProjectsText = Strings.Home_Projects_All;

    private void ShowProjects()
    {
        var all = ProjectList.Projects;

        if (Projects.Any(shown => !all.Contains(shown)) || Projects.Count < Math.Min(all.Count, MostProjects) ||
            all.Any(project => project.IsMaking && !Projects.Contains(project)))
        {
            Projects.Clear();

            foreach (var project in all.OrderByDescending(project => project.IsMaking).ThenByDescending(project => project.IsRunning).Take(MostProjects))
            {
                Projects.Add(project);
            }

            // Only these: finding out what one lacks costs something.
            ProjectList.Sees([.. Projects]);
        }

        HasProjects = Projects.Count > 0;
        AllProjectsText = all.Count > Projects.Count
            ? Strings.Format(nameof(Strings.Home_Projects_AllCount), all.Count)
            : Strings.Home_Projects_All;
    }

    [RelayCommand]
    private void OpenProjects() => _navigation.NavigateTo(typeof(ProjectsViewModel));

    // Under the names the Projects page has for them, because the ways to begin are the same cards.

    [RelayCommand]
    private void ShowNew() => OnProjectsPage(page => page.ShowNewCommand.Execute(null));

    [RelayCommand]
    private void ShowImport() => OnProjectsPage(page => page.ShowImportCommand.Execute(null));

    /// <summary>Asks for the folder first. Closed without an answer, it leaves the user here.</summary>
    [RelayCommand]
    private void OpenFolder()
    {
        if (_dialogs.PickFolder(Strings.Projects_Browse_Title) is { } folder)
        {
            OnProjectsPage(page => _ = page.OpenFoldersAsync([folder]));
        }
    }

    private void OnProjectsPage(Action<ProjectsViewModel> work)
    {
        OpenProjects();

        if (_navigation.Current is ProjectsViewModel page)
        {
            work(page);
        }
    }

    // ----- figures --------------------------------------------------------------------

    /// <summary>What there is to know besides, each leading to its page. Only what applies to this computer.</summary>
    public ObservableCollection<HomeFact> Facts { get; } = [];

    [ObservableProperty]
    private bool hasFacts;

    [RelayCommand]
    private void OpenFact(HomeFact? fact)
    {
        if (fact is not null)
        {
            _navigation.NavigateTo(fact.Page);
        }
    }

    /// <summary>The reading of the figures, while it goes on.</summary>
    internal Task ReadingFacts { get; private set; } = Task.CompletedTask;

    private async Task ReadFactsAsync(CancellationToken cancellationToken)
    {
        try
        {
            var installed = await _installed.ListAsync(cancellationToken).ConfigureAwait(true);
            var facts = new List<HomeFact>();

            if (installed.Count > 0)
            {
                facts.Add(await UpdatesAsync(installed, cancellationToken).ConfigureAwait(true));
            }

            if ((await _databases.ServersAsync(cancellationToken).ConfigureAwait(true)).Count > 0)
            {
                facts.Add(await BackupAsync(cancellationToken).ConfigureAwait(true));
            }

            // Before the size is known, which can take a while the first time.
            var isMeasured = Storage(_usage.Last) is not null;
            ShowFacts([.. facts, .. Storage(_usage.Last) is { } known ? new[] { known } : []]);

            if (installed.Count > 0 && await _usage.RefreshAsync(cancellationToken).ConfigureAwait(true) is { } usage && Storage(usage) is { } storage)
            {
                ShowFacts([.. facts, storage]);
            }
            else if (!isMeasured)
            {
                ShowFacts(facts);
            }
        }
        catch (OperationCanceledException)
        {
            // The page was left, or is read again.
        }
        catch (Exception ex)
        {
            // They are besides. What the page is for does not depend on them, and each has a page that says what is wrong.
            _log.LogWarning(ex, "The figures on Home could not be read");
        }
    }

    private void ShowFacts(IReadOnlyList<HomeFact> facts)
    {
        // Only what changed: a card that is made again under the pointer blinks.
        for (var index = 0; index < facts.Count; index++)
        {
            if (index >= Facts.Count)
            {
                Facts.Add(facts[index]);
            }
            else if (Facts[index] != facts[index])
            {
                Facts[index] = facts[index];
            }
        }

        while (Facts.Count > facts.Count)
        {
            Facts.RemoveAt(Facts.Count - 1);
        }

        HasFacts = Facts.Count > 0;
    }

    private async Task<HomeFact> UpdatesAsync(IReadOnlyList<InstalledService> installed, CancellationToken cancellationToken)
    {
        var names = new List<string>();

        foreach (var entry in installed.Where(entry => entry.Package is not null).DistinctBy(entry => entry.Record.PackageId))
        {
            if ((await _packages.AvailableUpdateAsync(entry.Record.PackageId, cancellationToken).ConfigureAwait(true)).IsUpdateAvailable)
            {
                names.Add(entry.Name);
            }
        }

        return new HomeFact(
            Strings.Home_Fact_Updates,
            names.Count == 0 ? Strings.Home_Fact_Updates_None : Strings.Format(nameof(Strings.Home_Fact_Updates_Some), names.Count),
            names.Count == 0 ? Strings.Format(nameof(Strings.Home_Fact_Installed), installed.Count) : Named(names, MostNames),
            typeof(PackagesViewModel));
    }

    private async Task<HomeFact> BackupAsync(CancellationToken cancellationToken)
    {
        var last = (await _backups.ListAsync(cancellationToken).ConfigureAwait(true)).MaxBy(backup => backup.TakenAt);

        return new HomeFact(
            Strings.Home_Fact_Backup,
            last is null ? Strings.Home_Fact_Backup_None : DatabaseItem.When(last.TakenAt, _clock.UtcNow),
            _settings.Current.BackupSchedule switch
            {
                BackupSchedule.Daily => Strings.Databases_Schedule_Daily,
                BackupSchedule.Weekly => Strings.Databases_Schedule_Weekly,
                _ => Strings.Home_Fact_Backup_Off,
            },
            typeof(DatabasesViewModel));
    }

    private static HomeFact? Storage(DiskUsage? usage) => usage is { Packages.Value: var packages and > 0 }
        ? new HomeFact(
            Strings.Home_Fact_Storage,
            SizeText.Of(packages + usage.Artifacts.Value),
            Strings.Format(nameof(Strings.Home_Fact_Storage_Note), SizeText.Of(usage.Artifacts.Value)),
            typeof(SettingsViewModel))
        : null;

    // ----- while it is on the screen --------------------------------------------------

    public void Attach()
    {
        _left = new CancellationTokenSource();
        ProjectList.Sees([]);
        ProjectList.PropertyChanged += OnProjectsChanged;
        Servers.Arranged += OnArranged;
        ProjectList.Attach();
        Servers.Attach();
        Refresh();
    }

    public void Detach()
    {
        ProjectList.PropertyChanged -= OnProjectsChanged;
        Servers.Arranged -= OnArranged;
        ProjectList.Detach();
        Servers.Detach();

        // Measuring walks every file of what is installed, and nobody is there to see the answer.
        _left?.Cancel();
        _left?.Dispose();
        _left = null;
    }

    /// <summary>Reads everything again.</summary>
    [RelayCommand]
    internal void Refresh()
    {
        ProjectList.Refresh();
        ReadFacts();
    }

    private void ReadFacts()
    {
        if (_left is { } left && ReadingFacts.IsCompleted)
        {
            ReadingFacts = ReadFactsAsync(left.Token);
        }
    }

    /// <summary>Asks the machine again, and draws only what changed.</summary>
    internal async Task LookAgainAsync()
    {
        await ProjectList.LookAgainAsync().ConfigureAwait(true);
        await Servers.LookAgainAsync().ConfigureAwait(true);
        ShowState();
    }

    private void OnArranged(object? sender, EventArgs e) => ShowState();

    private void OnProjectsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ProjectsViewModel.Mode) && ProjectList.Mode is not ProjectsMode.List)
        {
            GoOnThere();
        }
        else if (e.PropertyName is nameof(ProjectsViewModel.IsBusy) or nameof(ProjectsViewModel.IsLoading) or nameof(ProjectsViewModel.IsEmpty))
        {
            ShowState();
        }
    }

    /// <summary>A card was pressed, or what was asked for goes on on a project's own page. Only the Projects page has those.</summary>
    private void GoOnThere()
    {
        var project = ProjectList.Selected?.Id;
        OnProjectsPage(page =>
        {
            if (project is { } wanted)
            {
                page.OpenWhenListed(wanted);
            }
        });
    }

    // ----- the language, for whoever is here for the first time -----------------------

    public bool IsEnglish => ProjectList.IsEnglish;

    public bool IsArabic => ProjectList.IsArabic;

    public IAsyncRelayCommand<AppLanguage> SetLanguageCommand => ProjectList.SetLanguageCommand;
}
