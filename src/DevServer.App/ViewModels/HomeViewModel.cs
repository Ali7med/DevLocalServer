using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevServer.App.Presentation;
using DevServer.App.Resources;
using DevServer.App.Services;
using DevServer.App.Startup;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.PackageManager;
using DevServer.Core.Modules.ServiceManager;
using DevServer.Core.Modules.VersionManager;
using DevServer.Core.Results;
using Microsoft.Extensions.Logging;

namespace DevServer.App.ViewModels;

/// <summary>
/// The overview: what is installed, what is running, and which version the user's shell
/// actually resolves.
/// </summary>
/// <remarks>
/// <para>
/// Built last on purpose. A dashboard is a projection of the capabilities beneath it, and
/// every fact on this screen is one some module already answers — so it was written once
/// the Service Manager existed rather than twice, with half the lights permanently dark.
/// </para>
/// <para>
/// <b>No fact is reached for twice, and no dependency is here to reach one that was already
/// reachable.</b> The contracts this screen asks are exactly the ones the Packages and
/// Services screens ask: the catalog index for a display name, the Version Manager for what
/// is installed and which version the search path resolves, the Package Manager for whether
/// an update can be taken, the Package configuration store for the values a declared
/// service substitutes, the Service Manager for what the machine says, and
/// <see cref="IUserPathRegistry"/> for CR-32. A second route to any of them would be a
/// second answer waiting to disagree with the first.
/// </para>
/// <para>
/// <b>Nothing starts because this screen opened</b> (CR-16). Loading reads: it asks the
/// catalog what exists, the Version Manager what is installed, and the machine what each
/// registered service is doing. The only two things this screen can change are ones the
/// user pressed — stopping what is running, and choosing which installed version their
/// shell should resolve.
/// </para>
/// <para>
/// <b>A light on this screen is never decorative.</b> Every service row carries a
/// <see cref="ServiceIndicator"/> derived from an applied report and from nothing else, and
/// the word beside it is the machine's own answer. A service this application could not
/// question reads as unestablished rather than as stopped, and a Package with nothing on
/// the search path says that no version resolves rather than showing the installed one
/// twice — because a dashboard that fills its gaps with plausible values is worse than one
/// that admits them.
/// </para>
/// <para>
/// <b>A Package that cannot be obtained is an ordinary row.</b> The catalog declares things
/// this build refuses to install, because the trust chain is not optional (`14` §12.5) —
/// and "there is a newer version and nothing published a digest for it" is a sentence the
/// Package Manager already answers with. It arrives here as one more
/// <see cref="UpdateAvailabilityReason"/> and is worded like the rest; nothing on this
/// screen treats it as a failure, and nothing hides it.
/// </para>
/// <para>
/// Nothing here blocks the user-interface thread, the read is cancellable, and the bound
/// collections are only ever changed on the thread that owns them (`13` §11.2 rules 5 and
/// 6). No visual value appears in this file; the view resolves every one of them from the
/// design system.
/// </para>
/// </remarks>
public sealed partial class HomeViewModel : ObservableObject
{
    /// <summary>The catalog, for the one thing an installation record does not carry: a name.</summary>
    /// <remarks>
    /// The same projection the services screen reads, so a Package is called one thing
    /// throughout the application. An installation record holds an identifier, which
    /// `17` §3.1 says is never displayed.
    /// </remarks>
    private readonly IPackageIndexSource _catalog;

    private readonly IVersionManager _versions;
    private readonly IPackageOperations _packages;
    private readonly IPackageConfigurationStore _configuration;
    private readonly IServiceOperations _services;

    /// <summary>
    /// The search path, read only — to answer whether an installation is the one that runs.
    /// </summary>
    /// <remarks>
    /// CR-32, and the reason this screen exists in the shape it does: a tool is installed,
    /// this application reports success, and the user's shell goes on answering with a
    /// different copy. Nothing here writes the path; registering belongs to the
    /// installation workflow and choosing a default belongs to the Version Manager.
    /// </remarks>
    private readonly IUserPathRegistry _userPath;

    private readonly INavigationService _navigation;
    private readonly IAppPaths _paths;

    /// <summary>How much disk the two storage areas below actually hold.</summary>
    /// <remarks>
    /// The owner asked for this figure and, until this contract existed, nothing in the
    /// solution could answer it: <see cref="IAppPaths"/> reports directories,
    /// <c>IArtifactCache</c> reports presence, an installation record carries no size, and
    /// §7.2 rule 2 forbids this class from opening a directory itself. So the screen said
    /// plainly that the size was not measured. That was honest and it was not an answer.
    /// </remarks>
    private readonly IDiskUsageReporter _diskUsage;

    private readonly IFixes _fixes;
    private readonly IServiceUses _uses;
    private readonly IWebTools _tools;
    private readonly IDialogService _dialogs;
    private readonly ILogger<HomeViewModel> _log;

    /// <summary>Everything the modules answered about one installed Package, before it is a row.</summary>
    /// <remarks>
    /// Held for the length of one read so the shadowing questions can be asked together and
    /// off the dispatcher, rather than once per Package on the thread that draws the window.
    /// </remarks>
    private sealed record ToolFacts(
        PackageSummary Summary,
        IReadOnlyList<InstallationRecord> Installed,
        UpdateAvailability Update,
        string? ResolvedVersion);

    public HomeViewModel(
        IPackageIndexSource catalog,
        IVersionManager versions,
        IPackageOperations packages,
        IPackageConfigurationStore configuration,
        IServiceOperations services,
        IUserPathRegistry userPath,
        INavigationService navigation,
        StartupReport report,
        IAppPaths paths,
        IDiskUsageReporter diskUsage,
        IFixes fixes,
        IServiceUses uses,
        IWebTools tools,
        IDialogService dialogs,
        ProjectsViewModel projectList,
        LiveWork live,
        ILogger<HomeViewModel> log)
    {
        Live = live;
        ArgumentNullException.ThrowIfNull(report);
        ArgumentNullException.ThrowIfNull(paths);

        _catalog = catalog;
        _versions = versions;
        _packages = packages;
        _configuration = configuration;
        _services = services;
        _userPath = userPath;
        _navigation = navigation;
        _paths = paths;
        _diskUsage = diskUsage;
        _fixes = fixes;
        _uses = uses;
        _tools = tools;
        _dialogs = dialogs;
        _log = log;
        ProjectList = projectList;
        ProjectList.PropertyChanged += OnProjectsChanged;

        Title = Strings.Home_Title;
        Description = Strings.Home_Description;

        ConfigurationStatus = StatusText(report.ConfigurationReady);
        StorageStatus = StatusText(report.StorageReady);
        LoggingStatus = StatusText(report.LoggingReady);

        ConfigurationIsReady = report.ConfigurationReady;
        StorageIsReady = report.StorageReady;
        LoggingIsReady = report.LoggingReady;

        SchemaVersion = string.Format(
            CultureInfo.CurrentCulture,
            Strings.Home_SchemaVersion,
            report.StorageSchemaVersion);

        StartupNotices = [.. report.Notices.Select(ProblemText.Describe)];
        HasStartupNotices = StartupNotices.Count > 0;
    }

    /// <summary>The screen's heading.</summary>
    public string Title { get; }

    /// <summary>What the screen is for, in one sentence.</summary>
    public string Description { get; }

    // ----- the projects (CR-75) -------------------------------------------------------

    /// <summary>More than this and Home stops being a place to start from.</summary>
    internal const int MostProjects = 5;

    /// <summary>The Projects page itself, so that starting from here is starting from there.</summary>
    public ProjectsViewModel ProjectList { get; }

    /// <summary>
    /// The running ones first, then the others. The order is worked out when the page opens and stays:
    /// a row that moved when its Start was pressed would leave another one under the pointer.
    /// </summary>
    public ObservableCollection<ProjectListItem> Projects { get; } = [];

    [ObservableProperty]
    private bool nothingRegistered;

    /// <summary>The way to the rest, with how many there are.</summary>
    [ObservableProperty]
    private string allProjectsText = Strings.Home_Projects_All;

    [RelayCommand]
    private void OpenProjects() => _navigation.NavigateTo(typeof(ProjectsViewModel));

    /// <summary>Opens the Projects page with its form for a new one.</summary>
    [RelayCommand]
    private void NewProject()
    {
        OpenProjects();

        if (_navigation.Current is ProjectsViewModel page)
        {
            page.New.OpenCommand.Execute(null);
        }
    }

    /// <summary>Opens a Project's own page.</summary>
    [RelayCommand]
    private void OpenProject(ProjectListItem? item)
    {
        OpenProjects();

        if (item is not null && _navigation.Current is ProjectsViewModel page)
        {
            page.OpenWhenListed(item.Id);
        }
    }

    /// <summary>While the page is on the screen: a shared site can stop being shared by itself.</summary>
    public void Attach()
    {
        ProjectList.Attach();
        _following ??= Live.Follow(ended: _ => ReadAgain());
    }

    public void Detach()
    {
        ProjectList.Detach();
        _following?.Dispose();
        _following = null;
    }

    private IDisposable? _following;

    /// <summary>What is being downloaded and installed now, which is in none of the lists here yet (CR-87).</summary>
    public LiveWork Live { get; }

    private bool ReadAgain()
    {
        if (!IsIdle || ProjectList.IsBusy)
        {
            return false;
        }

        _ = LoadCommand.ExecuteAsync(null);
        return true;
    }

    private async Task ReadProjectsAsync()
    {
        if (!ProjectList.LoadCommand.CanExecute(null))
        {
            return;
        }

        await ProjectList.LoadCommand.ExecuteAsync(null).ConfigureAwait(true);
        ShowProjects();
    }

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
        }

        NothingRegistered = ProjectList.IsEmpty;
        AllProjectsText = all.Count > Projects.Count
            ? Strings.Format(nameof(Strings.Home_Projects_AllCount), all.Count)
            : Strings.Home_Projects_All;
    }

    private void OnProjectsChanged(object? sender, PropertyChangedEventArgs e)
    {
        // A project was started or stopped here, and that is done to the servers below.
        if (e.PropertyName == nameof(ProjectsViewModel.IsBusy) && !ProjectList.IsBusy && IsIdle && HasLoaded)
        {
            _ = FollowProjectsAsync();
        }
        else if (e.PropertyName == nameof(ProjectsViewModel.IsLoading) && !ProjectList.IsLoading && HasLoaded)
        {
            // Read again by itself, because one was made, started or removed without this page (CR-88).
            ShowProjects();
        }
    }

    /// <summary>The installed Packages, each with its versions and what the shell resolves.</summary>
    public ObservableCollection<HomeToolItem> Tools { get; } = [];

    /// <summary>The services the installed Packages expose, with what the machine says.</summary>
    public ObservableCollection<HomeServiceItem> Services { get; } = [];

    /// <summary>Conditions reported while the overview was read, already localized.</summary>
    /// <remarks>
    /// Kept beside the lists rather than in place of them. A catalog that dropped a
    /// declaration (CR-10) still answers for the rest, and the list and the reason it may be
    /// incomplete belong on screen together.
    /// </remarks>
    public ObservableCollection<string> Notices { get; } = [];

    /// <summary>Whether anything was reported while reading.</summary>
    public bool HasNotices => Notices.Count > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    [NotifyCanExecuteChangedFor(nameof(LoadCommand))]
    [NotifyCanExecuteChangedFor(nameof(StopAllCommand))]
    [NotifyCanExecuteChangedFor(nameof(MakeDefaultCommand))]
    [NotifyCanExecuteChangedFor(nameof(StartServiceCommand))]
    [NotifyCanExecuteChangedFor(nameof(StopServiceCommand))]
    [NotifyCanExecuteChangedFor(nameof(FixCommand))]
    [NotifyCanExecuteChangedFor(nameof(StartAgainCommand))]
    [NotifyCanExecuteChangedFor(nameof(OpenToolCommand))]
    private bool isLoading;

    /// <summary>Whether a stop, or a change of which version resolves, is running right now.</summary>
    /// <remarks>
    /// One flag for both, and it guards the read as well: a refresh that ran while a stop
    /// was settling would read a transitional state and paint it as the answer.
    /// </remarks>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    [NotifyCanExecuteChangedFor(nameof(LoadCommand))]
    [NotifyCanExecuteChangedFor(nameof(StopAllCommand))]
    [NotifyCanExecuteChangedFor(nameof(MakeDefaultCommand))]
    [NotifyCanExecuteChangedFor(nameof(StartServiceCommand))]
    [NotifyCanExecuteChangedFor(nameof(StopServiceCommand))]
    [NotifyCanExecuteChangedFor(nameof(FixCommand))]
    [NotifyCanExecuteChangedFor(nameof(StartAgainCommand))]
    [NotifyCanExecuteChangedFor(nameof(OpenToolCommand))]
    private bool isBusy;

    /// <summary>Whether a read has completed, whatever it found.</summary>
    [ObservableProperty]
    private bool hasLoaded;

    /// <summary>Whether the read completed and found nothing installed.</summary>
    /// <remarks>
    /// A state of its own rather than "the list is short". False while loading and false
    /// when the read failed, so "nothing is installed" is only ever said when this
    /// application actually established it.
    /// </remarks>
    [ObservableProperty]
    private bool nothingInstalled;

    /// <summary>Whether the read completed and nothing installed exposes a service.</summary>
    /// <remarks>
    /// Distinct from <see cref="NothingInstalled"/>: a machine with three command-line
    /// tools on it has plenty installed and nothing to control, and the two sentences are
    /// not interchangeable.
    /// </remarks>
    [ObservableProperty]
    private bool nothingControllable;

    /// <summary>Whether anything is running that a stop could act on.</summary>
    /// <remarks>
    /// Recomputed from the rows rather than counted as stops complete, so the control is
    /// offered exactly when the machine's own answers say there is something to stop — and
    /// a button that would do nothing is never presented as one that would.
    /// </remarks>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StopAllCommand))]
    private bool anyServiceRunning;

    /// <summary>
    /// What to say when the overview could not be read at all. Empty when there is nothing
    /// to say.
    /// </summary>
    /// <remarks>
    /// Reserved for the case no module reported — an exception, which §17.2 treats as a
    /// defect rather than an operational condition. Reported conditions reach the user
    /// through <see cref="Notices"/> and <see cref="ProblemText"/>.
    /// </remarks>
    [ObservableProperty]
    private string statusMessage = string.Empty;

    /// <summary>Whether the screen is free to start something.</summary>
    public bool IsIdle => !IsLoading && !IsBusy;

    private bool CanStopAll => IsIdle && AnyServiceRunning;

    /// <summary>Whether Application Configuration came up.</summary>
    public string ConfigurationStatus { get; }

    /// <summary>Whether the operational store came up.</summary>
    public string StorageStatus { get; }

    /// <summary>Whether logging came up.</summary>
    public string LoggingStatus { get; }

    public bool ConfigurationIsReady { get; }

    public bool StorageIsReady { get; }

    public bool LoggingIsReady { get; }

    /// <summary>The operational store's schema version, as a sentence.</summary>
    public string SchemaVersion { get; }

    /// <summary>Startup conditions, already localized. Empty when startup was clean.</summary>
    public ObservableCollection<string> StartupNotices { get; }

    /// <summary>Whether startup reported anything.</summary>
    public bool HasStartupNotices { get; }

    /// <summary>Where human-editable configuration is kept.</summary>
    public string ConfigurationDirectory => _paths.ConfigurationDirectory;

    /// <summary>Where the operational store lives.</summary>
    public string DataDirectory => _paths.DataDirectory;

    /// <summary>Where the rolling log files are written.</summary>
    public string LogDirectory => _paths.LogDirectory;

    /// <summary>Where installed Packages live.</summary>
    public string PackagesDirectory => _paths.PackagesDirectory;

    /// <summary>Where retrieved artifacts are cached.</summary>
    public string CacheDirectory => _paths.DefaultDownloadDirectory;

    /// <summary>How much disk the installed Packages use, as a sentence.</summary>
    /// <remarks>
    /// A string rather than a number, because the three things this can say are not three
    /// numbers: a measured size, "still measuring", and "this could not be measured". A
    /// numeric property would force the last of them to be expressed as a value, and the
    /// only value available is zero — which reads as "you are using no disk at all" and is
    /// the one claim this screen must never make by accident.
    /// </remarks>
    [ObservableProperty]
    private string packagesUsage = Strings.Home_Storage_NotMeasured;

    /// <summary>How much disk the retrieved artifacts use, as a sentence.</summary>
    [ObservableProperty]
    private string cacheUsage = Strings.Home_Storage_NotMeasured;

    /// <summary>Whether a measurement is running right now.</summary>
    /// <remarks>
    /// Its own flag rather than <see cref="IsLoading"/>. The measurement deliberately runs
    /// after the overview is on screen, so the two are not the same state and a control
    /// disabled by one has no reason to be disabled by the other.
    /// </remarks>
    [ObservableProperty]
    private bool isMeasuringDiskUsage;

    /// <summary>
    /// What was reported while measuring, already localized. Empty when both areas were
    /// measured whole.
    /// </summary>
    /// <remarks>
    /// Kept beside the figures rather than mixed into <see cref="Notices"/>, because these
    /// say something about the numbers directly above them — that one is short, or that one
    /// could not be taken at all. A reason separated from the figure it qualifies is a
    /// reason the user does not connect to anything.
    /// </remarks>
    public ObservableCollection<string> StorageNotices { get; } = [];

    /// <summary>Whether anything was reported while measuring.</summary>
    public bool HasStorageNotices => StorageNotices.Count > 0;

    /// <summary>
    /// Reads what is installed, what the shell resolves, and what each service is doing.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Every module contract asked is already asynchronous, so nothing here wraps a
    /// synchronous call on a pool thread — with one exception, taken deliberately and for
    /// the reason startup stage 9a takes it: <see cref="IUserPathRegistry.Shadowing"/> is a
    /// synchronous contract that compares what is on disk, and asking it once per installed
    /// Package on the dispatcher would freeze the window for as long as the disk took.
    /// </para>
    /// <para>
    /// The awaits continue on the captured context, so the bound collections are only ever
    /// changed on the thread that owns them.
    /// </para>
    /// <para>
    /// Cancellation is not failure: a read abandoned because the user navigated away leaves
    /// what was last established on screen and says nothing.
    /// </para>
    /// </remarks>
    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(IsIdle))]
    private async Task LoadAsync(CancellationToken cancellationToken)
    {
        IsLoading = true;
        HasLoaded = false;
        NothingInstalled = false;
        NothingControllable = false;
        StatusMessage = string.Empty;

        try
        {
            await ReadProjectsAsync().ConfigureAwait(true);
            await ReadAsync(cancellationToken).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            // The user left. Not a failure and not something to report back to them.
        }
        catch (Exception exception)
        {
            // Every condition a module can report arrives as a Problem, so anything that
            // arrives as an exception is a defect (§17.2) — and a defect in a read must not
            // take the window down with it. What happened goes to the log in full; the user
            // is told the overview could not be read, with no path and no exception text.
            _log.LogError(exception, "The overview could not be read");

            Tools.Clear();
            Services.Clear();
            Notices.Clear();
            OnPropertyChanged(nameof(HasNotices));

            NothingInstalled = false;
            NothingControllable = false;
            StatusMessage = Strings.Home_LoadFailed;
        }
        finally
        {
            IsLoading = false;
            RefreshRunning();
        }

        // Deliberately outside the block above, and therefore after IsLoading has already
        // gone false and the bound collections already hold what was read. Measuring a
        // packages root means walking every installed runtime in it, which is seconds on a
        // cold cache — long enough that doing it before this point would hold the dashboard
        // blank for the whole of it, and the figure it produces is the least urgent thing on
        // the screen. The first await inside returns to the dispatcher immediately, so the
        // overview paints while the walk runs.
        await MeasureDiskUsageAsync(cancellationToken).ConfigureAwait(true);
    }

    private bool CanControl(HomeServiceItem? item) => IsIdle && item is { IsRegistered: true };

    /// <summary>Starts one service from its own row.</summary>
    [RelayCommand(CanExecute = nameof(CanControl))]
    private Task StartServiceAsync(HomeServiceItem item) => ControlAsync(
        item,
        Strings.Services_Starting,
        shouldRun: true,
        () => _services.StartAsync(new ServiceStartRequest { Subject = item.Subject, RequestedBy = ServiceRequester.Person }));

    /// <summary>Stops one service from its own row.</summary>
    [RelayCommand(CanExecute = nameof(CanControl))]
    private Task StopServiceAsync(HomeServiceItem item) => ControlAsync(
        item, Strings.Services_Stopping, shouldRun: false, () => _services.StopAsync(item.Subject));

    private async Task ControlAsync(
        HomeServiceItem item, string activity, bool shouldRun, Func<Task<ServiceReport>> control)
    {
        IsBusy = true;

        try
        {
            await item.ControlAsync(activity, shouldRun, control, _log).ConfigureAwait(true);
        }
        finally
        {
            IsBusy = false;
        }

        // Every row, because one service can change what another one is missing (CR-40).
        await RefreshServiceStatesAsync().ConfigureAwait(true);

        if (shouldRun)
        {
            await RememberAsync().ConfigureAwait(true);
        }

        await ReadProjectsAsync().ConfigureAwait(true);
    }

    /// <summary>A button beside every service that has something wrong and something to do about it.</summary>
    private async Task OfferFixesAsync()
    {
        foreach (var item in Services.ToArray())
        {
            await item.OfferAsync(_fixes).ConfigureAwait(true);
        }
    }

    // Whether there is a fix is not asked: without one the button is not shown, and a fix that is found while
    // or after something else was done would leave its button grey, because nothing asks again (CR-68).
    private bool CanFix(HomeServiceItem? item) => IsIdle && item is not null;

    /// <summary>Does what the button beside a failure says, and then starts the service (CR-68).</summary>
    [RelayCommand(CanExecute = nameof(CanFix))]
    private async Task FixAsync(HomeServiceItem item)
    {
        IsBusy = true;
        bool done;

        try
        {
            done = await item.ApplyFixAsync(_fixes, CancellationToken.None).ConfigureAwait(true);
        }
        finally
        {
            IsBusy = false;
        }

        if (!done)
        {
            return;
        }

        // Read again first: a fix can change the settings the service is started with.
        await LoadAsync(CancellationToken.None).ConfigureAwait(true);

        if (Services.FirstOrDefault(row => row.ServiceName == item.ServiceName) is { IsRunning: false } row && CanControl(row))
        {
            await StartServiceAsync(row).ConfigureAwait(true);
        }
    }

    /// <summary>Stops everything the machine says is running, because the user asked.</summary>
    /// <remarks>
    /// <para>
    /// The direction CR-16 permits. Nothing on this screen starts anything; stopping is
    /// always the user's own decision, and it is asked for once for all of them rather than
    /// once per row — which is the whole point of the control.
    /// </para>
    /// <para>
    /// <b>What is stopped is what the machine currently says is running</b>, not what this
    /// session started. Somebody pressing this on a dashboard means the servers in front of
    /// them; CR-4 revision 2's rule about leaving a registered service alone governs
    /// <em>shutdown</em> — an act of the application — rather than a button somebody
    /// pressed.
    /// </para>
    /// <para>
    /// Every service is asked again afterwards rather than trusted. A screen that reported
    /// what it requested is precisely the screen that says "stopped" over something that
    /// refused.
    /// </para>
    /// </remarks>
    [RelayCommand(CanExecute = nameof(CanStopAll))]
    private async Task StopAllAsync(CancellationToken cancellationToken)
    {
        IsBusy = true;

        try
        {
            foreach (var item in Services.Where(service => service.IsRunning).ToArray())
            {
                item.Take(await _services.StopAsync(item.Subject, cancellationToken).ConfigureAwait(true));
            }
        }
        catch (OperationCanceledException)
        {
            // Stopped by the user. Whatever state each service reached is what the refresh
            // below reports, rather than this method guessing.
        }
        catch (Exception exception)
        {
            _log.LogError(exception, "Stopping the running services did not complete");

            StatusMessage = Strings.Home_Services_StopFailed;
        }
        finally
        {
            IsBusy = false;
        }

        await RefreshServiceStatesAsync().ConfigureAwait(true);
        await ReadProjectsAsync().ConfigureAwait(true);
    }

    /// <summary>
    /// Makes one installed version the one the user's shell resolves.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Outside any pipeline, deliberately: it installs nothing, retrieves nothing and
    /// cannot leave the environment half-changed. What it edits is one entry of the user's
    /// own search path, which CR-13's boundary places inside the user's scope and which
    /// they can undo without an administrator.
    /// </para>
    /// <para>
    /// The search path is re-read afterwards instead of the write being assumed, and the
    /// shadowing question is asked again with it — because making a version the default
    /// does not make it the one that runs when something machine-wide answers first
    /// (CR-32), and that is the case the user most needs to be told about at the moment
    /// they set it.
    /// </para>
    /// </remarks>
    [RelayCommand(CanExecute = nameof(IsIdle))]
    private async Task MakeDefaultAsync(HomeVersionChoice? choice)
    {
        if (choice is null || choice.IsResolved)
        {
            return;
        }

        IsBusy = true;
        StatusMessage = string.Empty;

        try
        {
            var result = await _versions
                .MakeDefaultAsync(choice.PackageId, choice.Version)
                .ConfigureAwait(true);

            if (!result.IsSuccess)
            {
                StatusMessage = Strings.Home_Tools_DefaultRefused;
            }

            await RefreshResolvedAsync(choice.PackageId).ConfigureAwait(true);
        }
        catch (Exception exception)
        {
            _log.LogError(exception, "The version the shell resolves could not be changed");

            StatusMessage = Strings.Home_Tools_DefaultRefused;
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Opens the Packages screen, where an installation is managed in full.</summary>
    [RelayCommand]
    private void OpenPackages() => _navigation.NavigateTo(typeof(PackagesViewModel));

    /// <summary>Opens the catalog, browsed by category.</summary>
    [RelayCommand]
    private void OpenCatalog() => _navigation.NavigateTo(typeof(PackageBrowserViewModel));

    /// <summary>Opens the Services screen, where one service is controlled in detail.</summary>
    [RelayCommand]
    private void OpenServices() => _navigation.NavigateTo(typeof(ServicesViewModel));

    /// <summary>Opens Application Configuration.</summary>
    [RelayCommand]
    private void OpenSettings() => _navigation.NavigateTo(typeof(SettingsViewModel));

    /// <summary>The read itself, split out so the command owns only the flags and the failure.</summary>
    private async Task ReadAsync(CancellationToken cancellationToken)
    {
        var catalog = await _catalog.ReadAsync(cancellationToken).ConfigureAwait(true);

        Notices.Clear();

        foreach (var notice in Describe(catalog.Problems))
        {
            Notices.Add(notice);
        }

        OnPropertyChanged(nameof(HasNotices));

        if (catalog.Value is not { } summaries)
        {
            // The catalog is the answer everything else on this screen is derived from.
            // Without it there is no list to show and no honest way to show a short one.
            Tools.Clear();
            Services.Clear();
            StatusMessage = Strings.Home_LoadFailed;
            return;
        }

        var facts = new List<ToolFacts>();
        var subjects = new List<ServiceSubject>();
        var owners = new List<string>();

        foreach (var summary in summaries)
        {
            var installed = await _versions
                .InstalledAsync(summary.PackageId, cancellationToken)
                .ConfigureAwait(true);

            // A Package with nothing on the machine is not a row here. The catalog is where
            // something is chosen and installed; this screen answers "what have I got", and
            // padding it with everything on offer would bury the answer.
            if (installed.Count == 0)
            {
                continue;
            }

            var update = await _packages
                .AvailableUpdateAsync(summary.PackageId, cancellationToken)
                .ConfigureAwait(true);

            var resolved = await _versions
                .DefaultVersionAsync(summary.PackageId, cancellationToken)
                .ConfigureAwait(true);

            facts.Add(new ToolFacts(summary, installed, update, resolved));

            foreach (var record in installed)
            {
                // A configuration that cannot be read yields an empty one rather than
                // dropping the version: the Service Manager then reports what it can, and
                // the row is absent for a reason the user can act on instead of the
                // installation silently not appearing.
                var configuration = await _configuration
                    .ReadAsync(record.PackageId, record.Version, record.InstallRoot, cancellationToken)
                    .ConfigureAwait(true);

                subjects.Add(new ServiceSubject
                {
                    Installation = record,
                    ConfigurationValues = configuration.Value?.Values
                        ?? new Dictionary<string, string>(StringComparer.Ordinal),
                });

                owners.Add(summary.Name);
            }
        }

        var shadows = await ShadowingAsync(facts, cancellationToken).ConfigureAwait(true);

        var reports = await _services.StatusAsync(subjects, cancellationToken).ConfigureAwait(true);

        Tools.Clear();

        for (var index = 0; index < facts.Count; index++)
        {
            var fact = facts[index];

            Tools.Add(new HomeToolItem(
                fact.Summary, fact.Installed, fact.Update, fact.ResolvedVersion, shadows[index]));
        }

        Services.Clear();

        for (var index = 0; index < reports.Count && index < subjects.Count; index++)
        {
            var report = reports[index];

            // A Package that declares no service is a true answer and an uninteresting one.
            // Every installed command-line tool listed with nothing to control would bury
            // the entries the user came here for.
            if (!report.IsDeclared)
            {
                continue;
            }

            var item = new HomeServiceItem(subjects[index], owners[index]);

            item.Take(report);
            Services.Add(item);
        }

        NothingInstalled = Tools.Count == 0;
        NothingControllable = Services.Count == 0;
        Group(summaries);
        await DescribeServicesAsync(cancellationToken).ConfigureAwait(true);
        HasLoaded = true;
        await OfferFixesAsync().ConfigureAwait(true);
    }

    /// <summary>Asks how much disk the two storage areas hold, and says what it was told.</summary>
    /// <remarks>
    /// <para>
    /// <b>The same accommodation this screen already makes for the search-path registry,
    /// made once more and in the same shape.</b> <see cref="IUserPathRegistry.Shadowing"/>
    /// is synchronous, so <see cref="ShadowingAsync"/> takes one hop off the dispatcher for
    /// the whole batch rather than asking it per Package on the thread that draws the
    /// window. Measuring a directory has the same problem and a worse constant, so
    /// <see cref="IDiskUsageReporter"/> was declared asynchronous and cancellable from the
    /// start and does its own hop in Infrastructure — the accommodation moved into the
    /// contract instead of being repeated here, which is where it belongs when the cost is
    /// intrinsic to the capability rather than to one caller.
    /// </para>
    /// <para>
    /// <b>An area that could not be measured never becomes a zero.</b> A failed measurement
    /// leaves the figure reading as unavailable and puts the reason on screen beside it,
    /// and a partial one shows what was counted together with the sentence saying it is
    /// short. Showing "0 bytes" for a folder this application could not read would tell the
    /// user they are storing nothing, which is a claim the application has not established
    /// and cannot support.
    /// </para>
    /// <para>
    /// Cancellation leaves both figures as they were. A user who navigated away is not
    /// waiting for this, and overwriting a good figure with "unavailable" because they left
    /// would lose an answer the application already had.
    /// </para>
    /// </remarks>
    private async Task MeasureDiskUsageAsync(CancellationToken cancellationToken)
    {
        IsMeasuringDiskUsage = true;

        StorageNotices.Clear();
        OnPropertyChanged(nameof(HasStorageNotices));

        PackagesUsage = Strings.Home_Storage_Measuring;
        CacheUsage = Strings.Home_Storage_Measuring;

        var reported = new HashSet<string>(StringComparer.Ordinal);

        try
        {
            PackagesUsage = await MeasureAsync(DiskArea.InstalledPackages, reported, cancellationToken)
                .ConfigureAwait(true);

            CacheUsage = await MeasureAsync(DiskArea.RetrievedArtifacts, reported, cancellationToken)
                .ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            // The user left mid-walk. Nothing to say and nothing to correct.
        }
        catch (Exception exception)
        {
            // Every condition the reporter can raise arrives as a Problem, so an exception
            // here is a defect (§17.2) — and a defect in a figure must not take the screen
            // down with it. What happened goes to the log; the user sees that the figure is
            // unavailable, which is true.
            _log.LogError(exception, "The disk usage of the storage areas could not be measured");

            PackagesUsage = Strings.Home_Storage_Unavailable;
            CacheUsage = Strings.Home_Storage_Unavailable;
        }
        finally
        {
            IsMeasuringDiskUsage = false;
        }
    }

    /// <summary>One area, turned into the sentence the card shows for it.</summary>
    /// <remarks>
    /// The reported conditions are collected as they arrive, deduplicated across both areas
    /// by code: two unreadable roots are one thing to tell the user, not two, and a card
    /// repeating one sentence twice reads as two separate faults.
    /// </remarks>
    private async Task<string> MeasureAsync(
        DiskArea area,
        HashSet<string> reported,
        CancellationToken cancellationToken)
    {
        var result = await _diskUsage.MeasureAsync(area, cancellationToken).ConfigureAwait(true);

        foreach (var problem in result.Problems)
        {
            if (reported.Add(problem.Code))
            {
                StorageNotices.Add(ProblemText.Describe(problem));
            }
        }

        OnPropertyChanged(nameof(HasStorageNotices));

        if (result.IsCancelled)
        {
            return Strings.Home_Storage_NotMeasured;
        }

        // A success carries a figure; anything else carries none. The check is on the status
        // rather than on the value, because a value is only meaningful when the result says
        // it is — and `long` has no null to fall back on.
        return result.IsSuccess ? SizeText(result.Value) : Strings.Home_Storage_Unavailable;
    }

    /// <summary>A byte count, in the largest unit that leaves a number worth reading.</summary>
    /// <remarks>
    /// Formatted in the active culture, deliberately. §7.2 rule 12 keeps machine-readable
    /// values — paths, versions, port numbers — invariant and left-to-right; a size shown to
    /// a person is none of those, and an Arabic shell should write it the way Arabic writes
    /// a number. The unit travels in the resource string with it, so the two never end up on
    /// opposite sides of a bidirectional run.
    /// </remarks>
    private static string SizeText(long bytes) => Presentation.SizeText.Of(bytes);

    /// <summary>
    /// Asks what shadows each installed Package, all at once and off the dispatcher.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Asked of the directory the version the shell resolves was installed to, so the
    /// answer is about the installation that actually runs rather than about the Package in
    /// general. A Package with nothing on the search path is asked nothing: there is no
    /// installation for something else to resolve ahead of, and a sentence about precedence
    /// would answer a question that does not arise.
    /// </para>
    /// <para>
    /// One hop off the user-interface thread for the whole batch rather than one per
    /// Package. <see cref="IUserPathRegistry"/> is synchronous — it compares what is on
    /// disk — and this is the same accommodation startup stage 9a makes for the restore
    /// point reader, for the same reason and with the same bound: the work is finished
    /// before anything bound is touched.
    /// </para>
    /// </remarks>
    private async Task<ShadowedCommand?[]> ShadowingAsync(
        IReadOnlyList<ToolFacts> facts,
        CancellationToken cancellationToken)
    {
        var roots = new string?[facts.Count];

        for (var index = 0; index < facts.Count; index++)
        {
            var fact = facts[index];

            roots[index] = fact.ResolvedVersion is { } version
                ? fact.Installed
                    .FirstOrDefault(record => string.Equals(record.Version, version, StringComparison.Ordinal))
                    ?.InstallRoot
                : null;
        }

        if (Array.TrueForAll(roots, root => root is null))
        {
            return new ShadowedCommand?[facts.Count];
        }

        return await Task.Run(
            () => Array.ConvertAll(roots, root => root is null ? null : _userPath.Shadowing(root)),
            cancellationToken).ConfigureAwait(true);
    }

    /// <summary>Asks the machine again what every listed service is doing.</summary>
    /// <remarks>
    /// The subjects are the ones already on screen, in the order they are on screen, so the
    /// reports line up with the rows without anything being matched by name.
    /// </remarks>
    private async Task RefreshServiceStatesAsync()
    {
        if (Services.Count == 0)
        {
            RefreshRunning();
            return;
        }

        try
        {
            var subjects = Services.Select(service => service.Subject).ToArray();
            var reports = await _services.StatusAsync(subjects, CancellationToken.None).ConfigureAwait(true);

            for (var index = 0; index < reports.Count && index < Services.Count; index++)
            {
                Services[index].Take(reports[index]);
            }

            await OfferFixesAsync().ConfigureAwait(true);
        }
        catch (Exception exception)
        {
            _log.LogError(exception, "The service states could not be re-read");

            StatusMessage = Strings.Home_Services_StopFailed;
        }
        finally
        {
            RefreshRunning();
        }
    }

    /// <summary>Re-reads which version one Package's commands resolve to, and what shadows it.</summary>
    private async Task RefreshResolvedAsync(PackageId packageId)
    {
        if (Tools.FirstOrDefault(tool => tool.PackageId == packageId) is not { } tool)
        {
            return;
        }

        var resolved = await _versions.DefaultVersionAsync(packageId).ConfigureAwait(true);
        var installed = await _versions.InstalledAsync(packageId).ConfigureAwait(true);

        var root = resolved is null
            ? null
            : installed
                .FirstOrDefault(record => string.Equals(record.Version, resolved, StringComparison.Ordinal))
                ?.InstallRoot;

        var shadow = root is null
            ? null
            : await Task.Run(() => _userPath.Shadowing(root)).ConfigureAwait(true);

        tool.Apply(resolved, shadow);
    }

    /// <summary>Recomputes whether there is anything a stop could act on.</summary>
    private void RefreshRunning()
    {
        AnyServiceRunning = Services.Any(service => service.IsRunning);
        Arrange();
    }

    /// <summary>Turns the reported conditions into distinct sentences.</summary>
    /// <remarks>
    /// Deduplicated by code, because one unreadable catalog would otherwise be reported
    /// once per question asked about it, and a screen repeating one condition eleven times
    /// reads as eleven failures.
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

    private static string StatusText(bool ready) =>
        ready ? Strings.Home_Status_Ready : Strings.Home_Status_Degraded;
}
