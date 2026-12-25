using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevServer.App.Presentation;
using DevServer.App.Resources;
using DevServer.App.Services;
using DevServer.App.Startup;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.ServiceManager;
using DevServer.Core.Modules.VersionManager;
using DevServer.Core.Results;
using Microsoft.Extensions.Logging;

namespace DevServer.App.ViewModels;

/// <summary>
/// The servers of what is installed: what runs, on which port and for whom, and what could be started.
/// </summary>
/// <remarks>
/// <para>
/// Shown twice. Home has all of it, one card for each application, and the Projects page has a strip under its list with
/// only what runs or went wrong. Every version with all there is to know about it is on the Services page.
/// </para>
/// <para>
/// <b>No fact is reached for twice.</b> The contracts asked here are the ones every page about services asks:
/// <see cref="IInstalledServices"/> for what is installed, with its name and its settings, the catalog for its
/// categories and for what is wrong with it, and the Service Manager for what the machine says.
/// </para>
/// <para>
/// <b>Nothing starts because this was opened</b> (CR-16). Loading reads.
/// </para>
/// <para>
/// <b>A light on this screen is never decorative.</b> Every service row carries a
/// <see cref="ServiceIndicator"/> derived from an applied report and from nothing else, and
/// the word beside it is the machine's own answer. A service this application could not
/// question reads as unestablished rather than as stopped.
/// </para>
/// <para>
/// Nothing here blocks the user-interface thread, the read is cancellable, and the bound
/// collections are only ever changed on the thread that owns them (`13` §11.2 rules 5 and
/// 6). No visual value appears in this file; the view resolves every one of them from the
/// design system.
/// </para>
/// </remarks>
public sealed partial class ServersViewModel : ObservableObject
{
    /// <summary>The catalog, for its categories and for what could not be read of it.</summary>
    private readonly IPackageIndexSource _catalog;

    /// <summary>What is installed, with its settings and its name.</summary>
    private readonly IInstalledServices _installed;

    private readonly IServiceOperations _services;

    private readonly INavigationService _navigation;

    private readonly IFixes _fixes;
    private readonly IServiceUses _uses;
    private readonly IWebTools _tools;
    private readonly IDialogService _dialogs;
    private readonly ILogger<ServersViewModel> _log;

    public ServersViewModel(
        IPackageIndexSource catalog,
        IInstalledServices installed,
        IServiceOperations services,
        INavigationService navigation,
        StartupReport report,
        IFixes fixes,
        IServiceUses uses,
        IWebTools tools,
        IDialogService dialogs,
        LiveWork live,
        ILogger<ServersViewModel> log)
    {
        Live = live;
        ArgumentNullException.ThrowIfNull(report);

        _catalog = catalog;
        _installed = installed;
        _services = services;
        _navigation = navigation;
        _fixes = fixes;
        _uses = uses;
        _tools = tools;
        _dialogs = dialogs;
        _log = log;

        StartupNotices = [.. report.Notices.Select(ProblemText.Describe)];
        HasStartupNotices = StartupNotices.Count > 0;
    }

    // ----- beside the projects --------------------------------------------------------

    /// <summary>The projects it stands beside, or null for a test that is not about them.</summary>
    public ProjectsViewModel? ProjectList { get; private set; }

    /// <summary>Puts it under the projects: whatever is done to one of them is done to servers, and the other way round.</summary>
    internal void StandBeside(ProjectsViewModel projects)
    {
        ProjectList = projects;
        ProjectList.PropertyChanged += OnProjectsChanged;
    }

    /// <summary>Whether something is done to a project, which would be in the way of what is done here.</summary>
    private bool AreProjectsBusy => ProjectList is { IsBusy: true };

    /// <summary>While it is on the screen.</summary>
    public void Attach() => _following ??= Live.Follow(ended: _ => ReadAgain());

    public void Detach()
    {
        _following?.Dispose();
        _following = null;
    }

    private IDisposable? _following;

    /// <summary>What is being downloaded and installed now, which is in none of the lists here yet (CR-87).</summary>
    public LiveWork Live { get; }

    private bool ReadAgain()
    {
        if (!IsIdle || AreProjectsBusy)
        {
            return false;
        }

        _ = LoadCommand.ExecuteAsync(null);
        return true;
    }

    /// <summary>A server was started or stopped here, and whether a project runs is told by its servers.</summary>
    private Task ReadProjectsAsync() => ProjectList is { IsIdle: true, HasLoaded: true } projects
        ? projects.LookAgainAsync()
        : Task.CompletedTask;

    private void OnProjectsChanged(object? sender, PropertyChangedEventArgs e)
    {
        // A project was started or stopped, and that is done to the servers here.
        if (e.PropertyName == nameof(ProjectsViewModel.IsBusy) && !AreProjectsBusy && IsIdle && HasLoaded)
        {
            _ = FollowProjectsAsync();
        }
    }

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
    [NotifyCanExecuteChangedFor(nameof(StartServiceCommand))]
    [NotifyCanExecuteChangedFor(nameof(StopServiceCommand))]
    [NotifyCanExecuteChangedFor(nameof(FixCommand))]
    [NotifyCanExecuteChangedFor(nameof(StartAgainCommand))]
    [NotifyCanExecuteChangedFor(nameof(OpenToolCommand))]
    private bool isLoading;

    /// <summary>Whether something is started or stopped right now.</summary>
    /// <remarks>
    /// It guards the read as well: a refresh that ran while a stop
    /// was settling would read a transitional state and paint it as the answer.
    /// </remarks>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    [NotifyCanExecuteChangedFor(nameof(LoadCommand))]
    [NotifyCanExecuteChangedFor(nameof(StopAllCommand))]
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

    /// <summary>Startup conditions, already localized. Empty when startup was clean.</summary>
    public ObservableCollection<string> StartupNotices { get; }

    /// <summary>Whether startup reported anything.</summary>
    public bool HasStartupNotices { get; }

    /// <summary>
    /// Reads what is installed and what each service is doing.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Every module contract asked is already asynchronous, so nothing here wraps a
    /// synchronous call on a pool thread.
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
        else
        {
            // It ran all the time, and what was started is another one. A project may run again by that.
            await ReadProjectsAsync().ConfigureAwait(true);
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
            // Not what somebody else installed: other programs use it, and Windows would ask in the middle of it.
            foreach (var item in Services.Where(service => service is { IsRunning: true, IsOutside: false }).ToArray())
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

    /// <summary>Opens the page with all of them, also those that rest.</summary>
    [RelayCommand]
    private void OpenServices() => _navigation.NavigateTo(typeof(ServicesViewModel));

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
            Services.Clear();
            StatusMessage = Strings.Home_LoadFailed;
            return;
        }

        // What the catalog no longer knows has no row: there is nothing to say about it but its identifier.
        // A Package with nothing on the machine has none either. The catalog is where something is chosen
        // and installed; this screen answers "what have I got".
        var installed = (await _installed.EverythingAsync(cancellationToken).ConfigureAwait(true))
            .Where(entry => entry.Package is not null)
            .ToArray();

        var reports = await _services
            .StatusAsync([.. installed.Select(entry => entry.Subject)], cancellationToken)
            .ConfigureAwait(true);

        Services.Clear();

        for (var index = 0; index < reports.Count && index < installed.Length; index++)
        {
            var report = reports[index];

            // A Package that declares no service is a true answer and an uninteresting one.
            // Every installed command-line tool listed with nothing to control would bury
            // the entries the user came here for.
            if (!report.IsDeclared)
            {
                continue;
            }

            var item = new HomeServiceItem(installed[index].Subject, installed[index].Name);

            item.Take(report);
            Services.Add(item);
        }

        NothingInstalled = installed.Length == 0;
        NothingControllable = Services.Count == 0;
        Group(summaries);
        await DescribeServicesAsync(cancellationToken).ConfigureAwait(true);
        HasLoaded = true;
        await OfferFixesAsync().ConfigureAwait(true);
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

    /// <summary>Recomputes whether there is anything a stop could act on.</summary>
    private void RefreshRunning()
    {
        AnyServiceRunning = Services.Any(service => service is { IsRunning: true, IsOutside: false });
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
}
