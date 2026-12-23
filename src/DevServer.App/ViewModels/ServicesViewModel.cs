using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevServer.App.Presentation;
using DevServer.App.Resources;
using DevServer.App.Services;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.ServiceManager;
using DevServer.Core.Modules.VersionManager;
using Microsoft.Extensions.Logging;

namespace DevServer.App.ViewModels;

/// <summary>
/// Starts and stops the services the installed Packages expose, and shows their real state.
/// </summary>
/// <remarks>
/// <para>
/// The control surface CR-16 answered: <b>the user is the one who starts a service.</b>
/// Nothing on this screen runs on navigation except reading what is installed and asking the
/// machine what it is doing — no Package is started because it was listed, selected, or
/// installed a moment ago.
/// </para>
/// <para>
/// <b>No tool name appears in this file</b>, and none could: the rows are built from the
/// installation records the Version Manager reports and the display names the declarations
/// carry, both of which are data (Rule 3). A screen that knew which Packages were servers
/// would be the per-tool branch the conformance scan exists to find.
/// </para>
/// <para>
/// <b>State is re-read, never remembered.</b> Every command refreshes from the Service
/// Manager afterwards rather than assuming its own request took effect, because the machine
/// is the authority and a screen that reported what it asked for is precisely the screen
/// that says "running" over a service that died (CR-34 consequence 4).
/// </para>
/// <para>
/// Nothing here blocks the user-interface thread, every command is cancellable through the
/// token the generated commands supply, and the bound collection is only ever changed on the
/// thread that owns it (`13` §11.2 rules 5 and 6). No visual value appears in this file.
/// </para>
/// </remarks>
public sealed partial class ServicesViewModel : ObservableObject
{
    private readonly IServiceOperations _services;
    private readonly IVersionManager _versions;

    /// <summary>
    /// The catalog, for the one thing a row needs that an installation record does not
    /// carry: what to call the Package on screen.
    /// </summary>
    /// <remarks>
    /// An installation record holds an identifier, which `17` §3.1 says is never displayed.
    /// The index is the L2 projection that answers with a display name and a description
    /// code — the same one the Packages screen reads — so this screen does not invent a
    /// second way to name a Package.
    /// </remarks>
    private readonly IPackageIndexSource _catalog;

    /// <summary>
    /// Each installed version's configuration, because a declared service substitutes it.
    /// </summary>
    /// <remarks>
    /// An outward capability contract, the position <see cref="IUserPathRegistry"/> already
    /// occupies on the Packages screen. The values are what turn a declared
    /// <c>{port}</c> into the port this installation actually serves on, and without them
    /// the Service Manager would answer that a Package which plainly has a server declares
    /// none.
    /// </remarks>
    private readonly IPackageConfigurationStore _configuration;

    private readonly IWebTools _tools;

    private readonly IDialogService _dialogs;

    private readonly IFixes _fixes;
    private readonly ILogger<ServicesViewModel> _log;

    public ServicesViewModel(
        IServiceOperations services,
        IVersionManager versions,
        IPackageIndexSource catalog,
        IPackageConfigurationStore configuration,
        IWebTools tools,
        IDialogService dialogs,
        IFixes fixes,
        LiveWork live,
        ILogger<ServicesViewModel> log)
    {
        Live = live;
        _services = services;
        _versions = versions;
        _catalog = catalog;
        _configuration = configuration;
        _tools = tools;
        _dialogs = dialogs;
        _fixes = fixes;
        _log = log;

        Title = Strings.Services_Title;
        Description = Strings.Services_Description;

        // Stated once, at the top of the screen, rather than repeated per row. It is the one
        // thing about a registered service that surprises a user who expected the child
        // processes CR-3's earlier answer would have given them (CR-4 revision 2).
        Standing = Strings.Services_OutlivesApplication;
    }

    public string Title { get; }

    public string Description { get; }

    /// <summary>What is being downloaded and installed now, and may be a service here soon (CR-87).</summary>
    public LiveWork Live { get; }

    private IDisposable? _following;

    /// <summary>While the page is on the screen.</summary>
    public void Attach() => _following ??= Live.Follow(ended: packages =>
    {
        if (!IsIdle)
        {
            return false;
        }

        _ = LoadCommand.ExecuteAsync(null);
        return true;
    });

    public void Detach()
    {
        _following?.Dispose();
        _following = null;
    }

    /// <summary>What is true of every row, said once.</summary>
    public string Standing { get; }

    /// <summary>The installed versions that expose something controllable.</summary>
    public ObservableCollection<ServiceListItem> Services { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    [NotifyCanExecuteChangedFor(nameof(LoadCommand))]
    [NotifyCanExecuteChangedFor(nameof(StartCommand))]
    [NotifyCanExecuteChangedFor(nameof(FixCommand))]
    [NotifyCanExecuteChangedFor(nameof(StopCommand))]
    [NotifyCanExecuteChangedFor(nameof(RestartCommand))]
    [NotifyCanExecuteChangedFor(nameof(OpenToolCommand))]
    private bool isLoading;

    /// <summary>Whether a start, a stop or a restart is running right now.</summary>
    /// <remarks>
    /// One flag for all three rather than one each, and it guards the list as well as the
    /// buttons: a refresh that ran while a start was settling would read a transitional
    /// state and paint it as the answer.
    /// </remarks>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    [NotifyCanExecuteChangedFor(nameof(LoadCommand))]
    [NotifyCanExecuteChangedFor(nameof(StartCommand))]
    [NotifyCanExecuteChangedFor(nameof(FixCommand))]
    [NotifyCanExecuteChangedFor(nameof(StopCommand))]
    [NotifyCanExecuteChangedFor(nameof(RestartCommand))]
    [NotifyCanExecuteChangedFor(nameof(OpenToolCommand))]
    private bool isBusy;

    [ObservableProperty]
    private bool hasLoaded;

    /// <summary>Whether the read completed and found nothing controllable.</summary>
    /// <remarks>
    /// A state of its own rather than "the list is short". False while loading and false
    /// when the read failed, so "nothing here provides a service" is only ever said when
    /// this application actually established it.
    /// </remarks>
    [ObservableProperty]
    private bool isEmpty;

    /// <summary>What to say when the list could not be read at all.</summary>
    /// <remarks>
    /// Reserved for the case no module reported — an exception, which §17.2 treats as a
    /// defect rather than an operational condition. Reported conditions reach the user
    /// through <see cref="ServiceListItem.Notices"/> and <see cref="ProblemText"/>.
    /// </remarks>
    [ObservableProperty]
    private string statusMessage = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartCommand))]
    [NotifyCanExecuteChangedFor(nameof(FixCommand))]
    [NotifyCanExecuteChangedFor(nameof(StopCommand))]
    [NotifyCanExecuteChangedFor(nameof(RestartCommand))]
    private ServiceListItem? selected;

    /// <summary>Whether nothing is in flight.</summary>
    public bool IsIdle => !IsLoading && !IsBusy;

    /// <summary>The row whose button was pressed, or the chosen one when a caller names none.</summary>
    private bool CanControl(ServiceListItem? item) => IsIdle && (item ?? Selected) is { IsRegistered: true };

    /// <summary>How many of them are running, which is what most visits to this page are to find out.</summary>
    [ObservableProperty]
    private string summary = string.Empty;

    private void Summarise() => Summary = Services.Count == 0
        ? string.Empty
        : Strings.Format(nameof(Strings.Services_Summary), Services.Count(item => item.IsRunning), Services.Count);

    /// <summary>Opens one row's detail, or closes it when it is the open one.</summary>
    [RelayCommand]
    private void ToggleDetails(ServiceListItem? item) => Selected = ReferenceEquals(Selected, item) ? null : item;

    /// <summary>Reads what is installed and asks the machine what each service is doing.</summary>
    /// <remarks>
    /// Rows are matched to the ones already on screen by service name and updated in place,
    /// so a refresh does not move the selection out from under a user who is about to press
    /// a button.
    /// </remarks>
    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(IsIdle))]
    private async Task LoadAsync(CancellationToken cancellationToken)
    {
        IsLoading = true;
        StatusMessage = string.Empty;

        try
        {
            var subjects = await ReadSubjectsAsync(cancellationToken).ConfigureAwait(true);
            var reports = await _services.StatusAsync(subjects.Keys.ToArray(), cancellationToken)
                .ConfigureAwait(true);

            // Read before the list is emptied, which empties the selection with it.
            var selectedName = Selected?.ServiceName;
            Services.Clear();

            for (var index = 0; index < reports.Count; index++)
            {
                var report = reports[index];

                // A Package that declares no service is not a row. It is a true answer and
                // an uninteresting one, and a list padded with every command line tool the
                // user has installed would bury the two entries they came here for.
                if (!report.IsDeclared)
                {
                    continue;
                }

                var subject = subjects.Keys.ElementAt(index);
                var item = new ServiceListItem(subject, subjects[subject]);

                item.Apply(report);
                Services.Add(item);
            }

            // Nothing is opened for the user: the list answers the usual question by itself, and
            // a detail nobody asked for pushes half of it off the page.
            Selected = Services.FirstOrDefault(item => item.ServiceName == selectedName);
            Summarise();

            IsEmpty = Services.Count == 0;
            HasLoaded = true;
            await OfferFixesAsync().ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            // The user stopped it. Not a failure and not something to report back to them.
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "The services list could not be read");

            StatusMessage = Strings.Services_LoadFailed;
            IsEmpty = false;
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanControl))]
    private Task StartAsync(ServiceListItem? item, CancellationToken cancellationToken) => ControlAsync(
        item,
        Strings.Services_Starting,
        shouldRun: true,
        subject => _services.StartAsync(
            new ServiceStartRequest { Subject = subject, RequestedBy = ServiceRequester.Person }, cancellationToken));

    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanControl))]
    private Task StopAsync(ServiceListItem? item, CancellationToken cancellationToken) => ControlAsync(
        item, Strings.Services_Stopping, shouldRun: false, subject => _services.StopAsync(subject, cancellationToken));

    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanControl))]
    private Task RestartAsync(ServiceListItem? item, CancellationToken cancellationToken) => ControlAsync(
        item,
        Strings.Services_Restarting,
        shouldRun: true,
        subject => _services.RestartAsync(
            new ServiceStartRequest { Subject = subject, RequestedBy = ServiceRequester.Person }, cancellationToken));

    /// <summary>Runs one control and applies whatever it reports.</summary>
    /// <remarks>
    /// Shared because the three differ only in which member they call, and everything around
    /// them — guarding the list, applying the report, clearing the flag however it ended — is
    /// identical. Three copies would be three chances for one of them to leave the screen
    /// busy after a failure.
    /// </remarks>
    /// <summary>The installed pages that manage the chosen database.</summary>
    public ObservableCollection<ServiceToolItem> Tools { get; } = [];

    /// <summary>
    /// Whether to say that the chosen database can be managed in the browser, because a page for
    /// it exists and none is installed.
    /// </summary>
    [ObservableProperty]
    private bool suggestsTool;

    partial void OnSelectedChanged(ServiceListItem? value) => ShowingTools = ShowToolsAsync(value);

    /// <summary>The reading of <see cref="Tools"/>, while it runs.</summary>
    internal Task ShowingTools { get; private set; } = Task.CompletedTask;

    private async Task ShowToolsAsync(ServiceListItem? item)
    {
        Tools.Clear();
        SuggestsTool = false;

        if (item is null)
        {
            return;
        }

        try
        {
            var database = item.Subject.Installation.PackageId;
            var found = await _tools.ForAsync(database).ConfigureAwait(true);

            // The selection may have moved while this was read.
            if (!ReferenceEquals(Selected, item))
            {
                return;
            }

            foreach (var tool in found)
            {
                Tools.Add(new ServiceToolItem(tool));
            }

            SuggestsTool = found.Count == 0 && _tools.CanManage(database);
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "The pages for {Service} could not be read", item.ServiceName);
        }
    }

    /// <summary>
    /// Starts the chosen database and everything the page needs, then opens it on that database.
    /// </summary>
    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanOpenTool))]
    private async Task OpenToolAsync(ServiceToolItem? choice, CancellationToken cancellationToken)
    {
        if (choice?.Tool is not { } tool || Selected is not { } item)
        {
            return;
        }

        IsBusy = true;
        StatusMessage = string.Empty;

        try
        {
            var opened = await _tools.OpenAsync(tool.PackageId, item.Subject, cancellationToken).ConfigureAwait(true);

            if (opened.Value is { } page)
            {
                _dialogs.OpenPage(page);
            }
            else if (!opened.IsCancelled && opened.Problems.Count > 0)
            {
                StatusMessage = ProblemText.Describe(opened.Problems[0]);
            }
        }
        catch (OperationCanceledException)
        {
            // Stopped by the user. The refresh below says what had started.
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "{Tool} could not be opened", tool.Name);

            StatusMessage = Strings.Services_LoadFailed;
        }
        finally
        {
            IsBusy = false;
        }

        await RefreshAsync().ConfigureAwait(true);
    }

    /// <summary>Shows the web server's root folder in File Explorer.</summary>
    [RelayCommand]
    private void OpenRootFolder(ServiceListItem? item)
    {
        if (item is { HasRootFolder: true })
        {
            StatusMessage = _dialogs.OpenFolder(item.RootFolder)
                ? string.Empty
                : Strings.Format(nameof(Strings.Common_FolderMissing), item.RootFolder);
        }
    }

    private bool CanOpenTool(ServiceToolItem? choice) => IsIdle && choice is not null;

    private async Task ControlAsync(
        ServiceListItem? pressed,
        string activity,
        bool shouldRun,
        Func<ServiceSubject, Task<ServiceReport>> control)
    {
        if ((pressed ?? Selected) is not { } item)
        {
            return;
        }

        IsBusy = true;

        try
        {
            await item.ControlAsync(activity, shouldRun, () => control(item.Subject), _log).ConfigureAwait(true);
        }
        finally
        {
            IsBusy = false;
        }

        // Asked again rather than trusted. What the screen shows is what the machine says
        // now, including after a control that reported success and a service that has since
        // stopped on its own.
        await RefreshAsync().ConfigureAwait(true);
    }

    /// <summary>A button beside every row that has something wrong and something to do about it.</summary>
    private async Task OfferFixesAsync()
    {
        foreach (var item in Services.ToArray())
        {
            await item.OfferAsync(_fixes).ConfigureAwait(true);
        }
    }

    // Whether there is a fix is not asked: without one the button is not shown, and a fix that is found while
    // or after something else was done would leave its button grey, because nothing asks again (CR-68).
    private bool CanFix(ServiceListItem? item) => IsIdle && item is not null;

    /// <summary>Does what the button beside a failure says, and then starts the service (CR-68).</summary>
    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanFix))]
    private async Task FixAsync(ServiceListItem? item, CancellationToken cancellationToken)
    {
        if (item is null)
        {
            return;
        }

        IsBusy = true;
        bool done;

        try
        {
            done = await item.ApplyFixAsync(_fixes, cancellationToken).ConfigureAwait(true);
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
            await StartAsync(row, cancellationToken).ConfigureAwait(true);
        }
    }

    /// <summary>Re-reads every row from the machine, in one call.</summary>
    /// <remarks>
    /// <para>
    /// <b>Every row, not the one that was acted on</b> — and that is CR-40 consequence 1
    /// rather than thoroughness. A service running while a service it requires is not is a
    /// fact about two installations, so the Service Manager can only answer it when it is
    /// given both: a refresh of the single row just started would come back without the
    /// notice and the screen would quietly withdraw a warning that is still true.
    /// </para>
    /// <para>
    /// It is also the payoff in the other direction. Starting the runtime clears the notice
    /// from the web server's row in the same refresh, without the user going back to it.
    /// </para>
    /// <para>
    /// Applied in place and by position, because the list is not rebuilt here — the reports
    /// come back one per subject in the order the subjects were given, which is the property
    /// the batch member is specified to have.
    /// </para>
    /// </remarks>
    private async Task RefreshAsync()
    {
        if (Services.Count == 0)
        {
            return;
        }

        var subjects = Services.Select(service => service.Subject).ToArray();
        var reports = await _services.StatusAsync(subjects, CancellationToken.None).ConfigureAwait(true);

        for (var index = 0; index < reports.Count && index < Services.Count; index++)
        {
            Services[index].Apply(reports[index]);
        }

        Summarise();
        await OfferFixesAsync().ConfigureAwait(true);
    }

    /// <summary>
    /// Every installed version, paired with the name to show and the configuration its
    /// service was declared against.
    /// </summary>
    /// <remarks>
    /// A configuration that cannot be read yields an empty one rather than dropping the
    /// version. The Service Manager then reports what it can — most likely that nothing is
    /// declared, because a <c>{port}</c> with no value will not resolve — and the row is
    /// absent for a reason the user can act on, instead of the installation silently not
    /// appearing on a screen that lists installations.
    /// </remarks>
    private async Task<Dictionary<ServiceSubject, string>> ReadSubjectsAsync(CancellationToken cancellationToken)
    {
        var subjects = new Dictionary<ServiceSubject, string>();
        var catalog = await _catalog.ReadAsync(cancellationToken).ConfigureAwait(true);

        foreach (var summary in catalog.Value ?? [])
        {
            foreach (var record in await _versions.InstalledAsync(summary.PackageId, cancellationToken)
                .ConfigureAwait(true))
            {
                var configuration = await _configuration
                    .ReadAsync(record.PackageId, record.Version, record.InstallRoot, cancellationToken)
                    .ConfigureAwait(true);

                subjects[new ServiceSubject
                {
                    Installation = record,
                    ConfigurationValues = configuration.Value?.Values
                        ?? new Dictionary<string, string>(StringComparer.Ordinal),
                }] = summary.Name;
            }
        }

        return subjects;
    }
}
