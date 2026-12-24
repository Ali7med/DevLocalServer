using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevServer.App.Presentation;
using DevServer.App.Resources;
using DevServer.App.Services;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.PackageManager;
using DevServer.Core.Modules.RepositoryManager;
using DevServer.Core.Modules.ServiceManager;
using DevServer.Core.Modules.VersionManager;
using DevServer.Core.Results;
using Microsoft.Extensions.Logging;

namespace DevServer.App.ViewModels;

/// <summary>
/// Shows the Packages this application knows about, and carries out the four operations
/// `03` defines on them.
/// </summary>
/// <remarks>
/// <para>
/// The first capability screen, and now the first one that changes anything. `13` §5.3
/// rule 5 does not accept a capability as finished until it is <em>reachable and observable
/// in the running application</em>: slices 2.8, 2.11, 2.12 and 4.3 became observable when
/// this screen was read-only, and slices 2.9, 2.13, 2.14 and 4.5 become reachable here.
/// </para>
/// <para>
/// <b>Every request is composed by <see cref="IPackageOperationPlanner"/>, never by hand.</b>
/// A request names an artifact location, an entry in the integrity index, the work to do and
/// the configuration to seed, and every one of those values is stated by a declaration —
/// which only the Package Definition layer may read (Rule 3, `14` §7.2 rule 2). A ViewModel
/// that built one itself would be reading a declaration in the layer furthest from it, and
/// it would be reading today's declaration to act on yesterday's installation (§10.4).
/// </para>
/// <para>
/// <b>Approval is not this screen's to give.</b> The pipeline asks
/// <see cref="IApprovalService"/> before it changes anything, and the presentation
/// realization of that contract hops the dispatcher and shows the dialog. Nothing here asks
/// the user to confirm anything, and nothing here could bypass the ask: the operations these
/// commands call go through the one pipeline (Rule 6).
/// </para>
/// <para>
/// <b>What the four operations do against the shipped catalog is what the integrity index
/// says, not a blanket refusal.</b> Six of the eight shipped Packages (composer, git,
/// mariadb, nginx, node, php) carry a vendor-published digest and install, update and
/// repair against them retrieve for real; apache and mysql still carry a placeholder entry
/// (CR-41, CR-31) and refuse at retrieval with nothing changed (`14` §12.5, §12.6). Repair
/// resolves through the same retrieval an install uses, under one approval that names it
/// (CR-28) — it is refused only where the entry it needs is still a placeholder, the same
/// reason install refuses there. Those refusals are worded as explanations, because they
/// are the trust chain working rather than a fault.
/// </para>
/// <para>
/// <b>CR-29 is closed here, both halves.</b> Dependants are read from the Version Manager
/// immediately before consent is asked for — see <see cref="RemovalNotice"/> — and the
/// values a Package's operations substitute are read from
/// <see cref="IPackageOperationPlanner.RequiredValues"/> when a Package is selected, offered
/// as fields (see <see cref="RequiredValues"/>) with whatever the declaration suggests
/// already in them, and carried on every plan this screen composes. An operation whose
/// values are not all filled in is not offered at all, so the refusal the planner would
/// raise is one the user never has to meet.
/// </para>
/// <para>
/// Nothing here blocks the user-interface thread, every operation is cancellable, and the
/// bound collections are only ever changed on the thread that owns them (`13` §11.2 rules 5
/// and 6). No visual value appears in this file; the view resolves all of them from the
/// design system.
/// </para>
/// </remarks>
public sealed partial class PackagesViewModel : ObservableObject
{
    private readonly IRepositoryOperations _repositories;
    private readonly IPackageOperations _packages;
    private readonly IPackageOperationPlanner _planner;
    private readonly IProviderReleases _releases;
    private readonly IDeclaredRuntimeAddressSource _runtimeAddresses;
    /// <summary>The value every service declares its port under.</summary>
    private const string PortName = "port";

    /// <summary>The setting that names the folder a web server publishes.</summary>
    internal const string RootFolderName = "documentRoot";

    private readonly IVersionManager _versions;

    /// <summary>The selected installed version's own configuration (T-306; CR-5).</summary>
    private readonly IPackageConfigurationStore _configuration;
    private readonly IPortProbe _ports;

    private readonly IAppPaths _paths;

    /// <summary>
    /// Application Configuration, for the one preference this screen owns: which Packages
    /// the catalog shows.
    /// </summary>
    /// <remarks>
    /// An L5 application service contract (`14` §8.2 Category C consumer of an L3 contract),
    /// not a module: what to look at is a user preference and no workflow depends on it.
    /// </remarks>
    private readonly IApplicationSettingsService _settings;

    /// <summary>
    /// The search path, read only — to answer whether this installation is the one that runs.
    /// </summary>
    /// <remarks>
    /// The screen never writes it. Registering belongs to the installation workflow and
    /// choosing a default belongs to the Version Manager; what is left here is the question
    /// CR-32 says the user must be able to see the answer to.
    /// </remarks>
    private readonly IUserPathRegistry _userPath;

    /// <summary>
    /// The machine search path, written through the elevated helper (CR-13 revision 2).
    /// </summary>
    /// <remarks>
    /// The only capability on this screen that raises a consent prompt, and the only one
    /// that can make an installed version outrank a machine-wide copy of the same tool.
    /// </remarks>
    private readonly IMachinePathRegistry _machinePath;

    /// <summary>
    /// How this screen reaches the page that browses the whole catalog by category.
    /// </summary>
    /// <remarks>
    /// The contract rather than a window, because §7.2 rule 2 keeps every user-interface
    /// type out of an L5 ViewModel — a screen that opened its own window would put the one
    /// decision the shell owns, which view renders which view model, inside a list screen.
    /// </remarks>
    private readonly INavigationService _navigation;
    private readonly IWebTools _tools;
    private readonly IDialogService _dialogs;
    private readonly IServiceOperations _services;
    private readonly IRuntimeAddresses _runtimes;
    private readonly IUserSettingsFiles _settingsFiles;
    private readonly IPackageModules _modules;
    private readonly IProjectUpdates _projects;
    private readonly LiveWork _live;
    private readonly ILogger<PackagesViewModel> _log;

    /// <summary>
    /// Where a retrieval reports its progress.
    /// </summary>
    /// <remarks>
    /// A <see cref="Progress{T}"/> built in the constructor, so it captures the
    /// synchronization context of the thread this screen was created on — the
    /// user-interface thread — and marshals every report back onto it. A retrieval runs on a
    /// pool thread and reports from there; without that hop, a bound property would be
    /// written from a thread that does not own it (`13` §11.2 rule 6).
    /// </remarks>
    private readonly IProgress<RetrievalProgress> _progress;

    /// <summary>Whether the list is being read right now.</summary>
    /// <remarks>
    /// Set before the first await and cleared in a <c>finally</c>, so it is true for the
    /// whole read and false afterwards however the read ended.
    /// </remarks>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    [NotifyCanExecuteChangedFor(nameof(LoadCommand))]
    [NotifyCanExecuteChangedFor(nameof(InstallCommand))]
    [NotifyCanExecuteChangedFor(nameof(InstallNextLineCommand))]
    [NotifyCanExecuteChangedFor(nameof(UpdateCommand))]
    [NotifyCanExecuteChangedFor(nameof(DiscoverCommand))]
    [NotifyCanExecuteChangedFor(nameof(RemoveCommand))]
    [NotifyCanExecuteChangedFor(nameof(RepairCommand))]
    [NotifyCanExecuteChangedFor(nameof(SaveSettingsCommand))]
    [NotifyCanExecuteChangedFor(nameof(OpenPageCommand))]
    private bool isLoading;

    /// <summary>
    /// Whether an operation that changes something is running right now.
    /// </summary>
    /// <remarks>
    /// One flag for all four operations rather than one each, because what it guards is the
    /// machine rather than the button: installing while a removal of the same Package is
    /// half-way through would have two operations acting on one versioned root, and the
    /// pipeline's restore point protects one operation at a time. Reading the list is
    /// blocked too — a refresh mid-operation would show a state that is about to change.
    /// </remarks>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    [NotifyCanExecuteChangedFor(nameof(LoadCommand))]
    [NotifyCanExecuteChangedFor(nameof(InstallCommand))]
    [NotifyCanExecuteChangedFor(nameof(InstallNextLineCommand))]
    [NotifyCanExecuteChangedFor(nameof(UpdateCommand))]
    [NotifyCanExecuteChangedFor(nameof(DiscoverCommand))]
    [NotifyCanExecuteChangedFor(nameof(RemoveCommand))]
    [NotifyCanExecuteChangedFor(nameof(RepairCommand))]
    [NotifyCanExecuteChangedFor(nameof(CancelOperationCommand))]
    [NotifyCanExecuteChangedFor(nameof(SaveSettingsCommand))]
    [NotifyCanExecuteChangedFor(nameof(OpenPageCommand))]
    private bool isBusy;

    /// <summary>Whether a read has completed, whatever it found.</summary>
    /// <remarks>
    /// Raised only after the collections hold the result, so no state on this screen ever
    /// describes a list that is not there yet.
    /// </remarks>
    [ObservableProperty]
    private bool hasLoaded;

    /// <summary>
    /// Narrows <see cref="LoadCommand"/>'s read to Packages whose identifier or name
    /// contains this term (T-402; `06`).
    /// </summary>
    /// <remarks>The list follows it while it is typed. See <c>IsListed</c> for what matches.</remarks>
    [ObservableProperty]
    private string searchTerm = string.Empty;

    /// <summary>Whether the catalog was read and holds no Package.</summary>
    /// <remarks>
    /// A state of its own rather than "the list is short". It is false while loading and
    /// false when something was reported, so "there is nothing here" is only ever said when
    /// this application actually established that.
    /// </remarks>
    [ObservableProperty]
    private bool isEmpty;

    /// <summary>Whether anything was reported while the list was read.</summary>
    [ObservableProperty]
    private bool hasNotices;

    /// <summary>
    /// What to say when the list could not be read at all. Empty when there is nothing to say.
    /// </summary>
    /// <remarks>
    /// Reserved for the case no module reported: an exception, which §17.2 treats as a
    /// defect rather than an operational condition. Reported conditions go to
    /// <see cref="Notices"/> through <see cref="ProblemText"/>; this one is a fixed sentence
    /// with no detail in it, because the detail is a stack trace and a path and `11` forbids
    /// putting either in front of a user.
    /// </remarks>
    [ObservableProperty]
    private string statusMessage = string.Empty;

    /// <summary>The Package whose detail is showing.</summary>
    /// <remarks>
    /// Pure state: everything a row can show was read with the list, so selecting one
    /// starts no work and cannot leave a stale answer behind from a selection the user has
    /// already moved off.
    /// </remarks>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection))]
    [NotifyPropertyChangedFor(nameof(ShowInstall))]
    [NotifyPropertyChangedFor(nameof(ShowUpdate))]
    [NotifyPropertyChangedFor(nameof(UpdateButtonText))]
    [NotifyPropertyChangedFor(nameof(NextLineButtonText))]
    [NotifyPropertyChangedFor(nameof(HasSeveralInstalled))]
    [NotifyPropertyChangedFor(nameof(OffersDiscovery))]
    [NotifyCanExecuteChangedFor(nameof(InstallCommand))]
    [NotifyCanExecuteChangedFor(nameof(InstallNextLineCommand))]
    [NotifyCanExecuteChangedFor(nameof(UpdateCommand))]
    [NotifyCanExecuteChangedFor(nameof(DiscoverCommand))]
    [NotifyCanExecuteChangedFor(nameof(RemoveCommand))]
    [NotifyCanExecuteChangedFor(nameof(RepairCommand))]
    private PackageListItem? selectedPackage;

    /// <summary>
    /// The declared version an installation would take.
    /// </summary>
    /// <remarks>
    /// Chosen from the list rather than typed, because a version the catalog does not
    /// declare is reported rather than resolved to the nearest one — and a user who cannot
    /// mistype cannot meet that refusal by accident.
    /// </remarks>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(InstallCommand))]
    [NotifyCanExecuteChangedFor(nameof(InstallNextLineCommand))]
    [NotifyPropertyChangedFor(nameof(ShowInstall))]
    private PackageVersionItem? selectedVersion;

    /// <summary>
    /// The installed version a removal or a repair would act on.
    /// </summary>
    /// <remarks>
    /// A version rather than an installation record. The record is read at the moment the
    /// operation runs, from the Version Manager, so it describes what is installed now
    /// rather than what was installed when the screen was last read — acting on a stale
    /// record is what §10.4 exists to prevent.
    /// </remarks>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasInstalledSelection))]
    [NotifyPropertyChangedFor(nameof(SelectedIsDefault))]
    [NotifyPropertyChangedFor(nameof(ShowInstalledActions))]
    [NotifyPropertyChangedFor(nameof(ShowTerminal))]
    [NotifyPropertyChangedFor(nameof(HasChanges))]
    [NotifyCanExecuteChangedFor(nameof(RemoveCommand))]
    [NotifyCanExecuteChangedFor(nameof(RepairCommand))]
    [NotifyCanExecuteChangedFor(nameof(MakeDefaultCommand))]
    [NotifyCanExecuteChangedFor(nameof(SaveSettingsCommand))]
    private string? selectedInstalledVersion;

    /// <summary>
    /// What the installation was last read as using: the other half of deciding what changed.
    /// </summary>
    private PackageConfiguration? _loadedPackageConfiguration;

    private int _packageConfigurationGeneration;

    /// <summary>
    /// What the last configuration read or write reported, if anything went wrong.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPackageConfigurationMessage))]
    private string packageConfigurationMessage = string.Empty;

    /// <summary>
    /// Where the selected installed version actually lives. Empty when nothing is selected.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Read afresh whenever the selection changes, never carried on the row.</b> The row
    /// is built once per load and the record is the machine's current answer; binding a path
    /// captured at load time would show a directory that a removal since deleted (§10.4).
    /// This is the same rule the operations follow, applied to a field that is only read.
    /// </para>
    /// <para>
    /// Shown because placement stopped being uniform. Under CR-30 a Package lands either in
    /// this application's versioned root or in a user-scope program directory depending on
    /// what it declares, so "where did it go" became a question the screen has to answer
    /// rather than one the user could infer.
    /// </para>
    /// </remarks>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasInstallPath))]
    private string installPath = string.Empty;

    /// <summary>
    /// What the shell will actually run instead of this installation, already localized.
    /// Empty when nothing shadows it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// CR-32, and the sentence the application owed the user. Installing a tool and
    /// registering its directory does not make it the one that runs: Windows reads the
    /// machine block of the search path before the user block, so a machine-wide copy always
    /// answers first — and this application, unelevated, cannot get ahead of it.
    /// </para>
    /// <para>
    /// Reported rather than hidden, because the alternative is what the user experienced:
    /// a successful installation of a newer version, and a shell that keeps answering with
    /// the old one, with nothing anywhere connecting the two.
    /// </para>
    /// </remarks>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsShadowed))]
    [NotifyPropertyChangedFor(nameof(CanTakePrecedence))]
    [NotifyCanExecuteChangedFor(nameof(TakePrecedenceCommand))]
    private string shadowNotice = string.Empty;

    /// <summary>What shadows the selected installation, as the search path reported it.</summary>
    /// <remarks>
    /// Kept beside the rendered sentence because the two answer different questions: the
    /// sentence is what the user reads, and this is what decides whether elevation could
    /// change anything.
    /// </remarks>
    private ShadowedCommand? _shadow;

    /// <summary>
    /// The installed version the user's shell currently resolves. Empty when none does.
    /// </summary>
    /// <remarks>
    /// Read from the search path through the Version Manager rather than remembered, so a
    /// path the user edited by hand is reflected instead of contradicted (CR-30).
    /// </remarks>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDefaultVersion))]
    [NotifyPropertyChangedFor(nameof(SelectedIsDefault))]
    [NotifyCanExecuteChangedFor(nameof(MakeDefaultCommand))]
    private string defaultVersion = string.Empty;

    /// <summary>
    /// How far the current retrieval has got. Null when nothing is being retrieved.
    /// </summary>
    /// <remarks>
    /// Replaced whole on every report rather than mutated, so one notification carries the
    /// phase, the proportion and whether a proportion is known at all. Null between
    /// operations, which is what collapses the progress area rather than leaving a finished
    /// bar on screen.
    /// </remarks>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProgress))]
    private PackageOperationProgress? operationProgress;

    partial void OnOperationProgressChanged(PackageOperationProgress? value) => ShowProgress();

    /// <summary>
    /// Puts beside each Package what is being done with it, whichever page began that (CR-87).
    /// </summary>
    private void ShowProgress()
    {
        foreach (var row in _catalog)
        {
            row.Progress = _live.Of(row.PackageId) ?? (row.PackageId == _workingOn?.PackageId ? OperationProgress : null);
        }

        ShowWork();
    }

    private IDisposable? _following;

    /// <summary>Whether the page has been left. What an operation comes to then waits for the next one.</summary>
    private bool _left;

    /// <summary>While the page is on the screen.</summary>
    public void Attach()
    {
        _left = false;
        _following ??= _live.Follow(ShowProgress, ReadAgain);
    }

    public void Detach()
    {
        _left = true;
        _following?.Dispose();
        _following = null;
    }

    /// <summary>Work begun on another page is over: what is installed may be different.</summary>
    private bool ReadAgain(IReadOnlyCollection<PackageId> packages)
    {
        // This page's own work reads the list again itself.
        if (IsBusy && packages.All(package => package == _workingOn?.PackageId))
        {
            return true;
        }

        if (!IsIdle)
        {
            return false;
        }

        _ = LoadCommand.ExecuteAsync(null);
        return true;
    }

    /// <summary>Whether something is being done with the Package being looked at, by this page or another.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(InstallCommand))]
    [NotifyCanExecuteChangedFor(nameof(InstallNextLineCommand))]
    [NotifyCanExecuteChangedFor(nameof(UpdateCommand))]
    [NotifyCanExecuteChangedFor(nameof(RemoveCommand))]
    [NotifyCanExecuteChangedFor(nameof(RepairCommand))]
    [NotifyCanExecuteChangedFor(nameof(CancelOperationCommand))]
    private bool isWorkingHere;

    /// <summary>
    /// What is happening, or happened, to another Package than the one being looked at. Empty when
    /// there is nothing to say.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasElsewhere))]
    private string elsewhereText = string.Empty;

    public bool HasElsewhere => ElsewhereText.Length > 0;

    /// <summary>"Open" and its name, for a Package that is a page and is installed. Empty for any other.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPage))]
    [NotifyPropertyChangedFor(nameof(ShowTerminal))]
    [NotifyCanExecuteChangedFor(nameof(OpenPageCommand))]
    private string openPageText = string.Empty;

    public bool HasPage => OpenPageText.Length > 0;

    /// <summary>Where the page is. Empty while no web server is installed that can serve it.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPageAddress))]
    private string pageAddress = string.Empty;

    public bool HasPageAddress => PageAddress.Length > 0;

    /// <summary>
    /// What the last operation came to. Null when none has run, or when one was stopped.
    /// </summary>
    /// <remarks>
    /// Cleared at the start of every operation, so the previous answer can never be read as
    /// this one's. Left null after a cancellation on purpose: the user stopped it, they know
    /// they stopped it, and reporting their own decision back to them as an outcome is how a
    /// cancel button comes to look like a failure.
    /// </remarks>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasOutcome))]
    private PackageOperationOutcome? outcome;

    /// <summary>Creates the screen over the module contracts it asks.</summary>
    /// <param name="repositories">
    /// The Repository Manager: the package list and the declared versions. Reached rather
    /// than the catalog directly, because §7.2 rule 2 forbids a ViewModel from reaching the
    /// catalog and `06` gives listing to this module.
    /// </param>
    /// <param name="packages">
    /// The Package Manager: each Package's state, what is installed, whether an update can
    /// be taken, and the four operations themselves.
    /// </param>
    /// <param name="planner">
    /// What turns a Package, a version and the user's choices into the request an operation
    /// takes. The only permitted producer of one (Rule 3): it reads the declaration, and
    /// nothing above it may.
    /// </param>
    /// <param name="versionManager">
    /// The Version Manager, for the installation record a removal, a repair or an update
    /// acts on. Read at the moment the operation runs rather than cached with the list, so
    /// no operation ever acts on a record that has since changed (§10.4).
    /// </param>
    /// <param name="paths">
    /// Where installed Packages live. Supplied by the application rather than composed here,
    /// because no layer builds a path itself and no machine-specific path is ever compiled
    /// in — the base directory only, from which the Version Manager derives one root per
    /// version.
    /// </param>
    /// <param name="tools">Which Packages are pages, and what opens them.</param>
    /// <param name="dialogs">Opens a page in the browser, and a folder in File Explorer.</param>
    /// <param name="services">Restarts a server its new settings have to reach.</param>
    /// <param name="runtimes">Where the installed runtimes answer, to choose one instead of typing it.</param>
    /// <param name="settingsFiles">Which settings files the user may write in.</param>
    /// <param name="modules">The parts of an installation that are turned on one by one.</param>
    /// <param name="live">What is running now, also what another page began.</param>
    /// <param name="log">
    /// Where a defect goes. The user is told that something could not be done; what actually
    /// happened is written here, which is the split `11` requires and the reason nothing on
    /// this screen is ever an exception message.
    /// </param>
    public PackagesViewModel(
        IRepositoryOperations repositories,
        IPackageOperations packages,
        IPackageOperationPlanner planner,
        IProviderReleases releases,
        IDeclaredRuntimeAddressSource runtimeAddresses,
        IVersionManager versionManager,
        IPackageConfigurationStore configuration,
        IPortProbe ports,
        IAppPaths paths,
        IApplicationSettingsService settings,
        IUserPathRegistry userPath,
        IMachinePathRegistry machinePath,
        INavigationService navigation,
        IWebTools tools,
        IDialogService dialogs,
        IServiceOperations services,
        IRuntimeAddresses runtimes,
        IUserSettingsFiles settingsFiles,
        IPackageModules modules,
        IProjectUpdates projects,
        LiveWork live,
        ILogger<PackagesViewModel> log)
    {
        _live = live;
        _userPath = userPath;
        _machinePath = machinePath;
        _navigation = navigation;
        _tools = tools;
        _dialogs = dialogs;
        _services = services;
        _runtimes = runtimes;
        _settingsFiles = settingsFiles;
        _modules = modules;
        _projects = projects;
        _repositories = repositories;
        _packages = packages;
        _planner = planner;
        _releases = releases;
        _runtimeAddresses = runtimeAddresses;
        _versions = versionManager;
        _configuration = configuration;
        _ports = ports;
        _paths = paths;
        _settings = settings;
        _log = log;

        _progress = new Progress<RetrievalProgress>(
            report =>
            {
                // One that was still on its way when the work ended would leave a bar that never goes.
                if (IsBusy)
                {
                    OperationProgress = new PackageOperationProgress(report);
                }
            });

        Title = Strings.Packages_Title;
        Description = Strings.Packages_Description;

    }

    /// <summary>The Packages the catalog offers, in the order it offers them.</summary>
    /// <remarks>
    /// Replaced wholesale by a completed read rather than added to as answers arrive: a
    /// half-filled list is indistinguishable from a short one, and the collection is bound,
    /// so every change to it has to happen on the user-interface thread.
    /// </remarks>
    public ObservableCollection<PackageListItem> Packages { get; } = [];

    /// <summary>
    /// The settings the selected Package's operations substitute, as the user fills them
    /// in.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>CR-29(b).</b> Read from <see cref="IPackageOperationPlanner.RequiredValues"/>
    /// rather than known here: which values a Package needs is stated by its declaration,
    /// and this layer may not read one (Rule 3). Empty for most Packages, and an empty list
    /// is what collapses the whole area rather than leaving an empty box on screen.
    /// </para>
    /// <para>
    /// The union across all four operations rather than one list per button. They are the
    /// <em>Package's</em> settings — one port serves its installation, its update and its
    /// repair — and a form that changed as the user moved between four buttons would be
    /// asking them the same question in four places. It is also the safe direction: a value
    /// only the repair substitutes is collected before the install runs, so the repair
    /// cannot be the operation that discovers it is missing.
    /// </para>
    /// </remarks>
    public ObservableCollection<PackageValue> RequiredValues { get; } = [];

    /// <summary>Whether this Package asks the user to decide anything at all.</summary>
    public bool HasRequiredValues => RequiredValues.Count > 0;

    /// <summary>
    /// Whether every value the selected Package's operations substitute has been decided.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The gate on all four operations. Approval is asked for inside the operation, so a
    /// screen that let one start with a value missing would put the question in front of
    /// the user and then refuse — consent collected for work this application already knew
    /// could not be carried out (C23, `14` §12.5).
    /// </para>
    /// <para>
    /// Recomputed on every keystroke, because each field notifies. Checking it when a
    /// button is pressed would leave the button enabled over an incomplete form, which is
    /// the version of this that teaches the user the button is unreliable.
    /// </para>
    /// </remarks>
    public bool AreValuesSupplied => RequiredValues.All(value => value.IsSupplied);

    /// <summary>
    /// The last complete set of rows, before the visibility preference was applied.
    /// </summary>
    /// <remarks>
    /// Held so a change to the preference re-filters what is already in hand. Reloading
    /// instead would ask the modules four questions per Package to answer one about display.
    /// </remarks>
    private IReadOnlyList<PackageListItem> _catalog = [];

    /// <summary>
    /// Everything that is installed, whatever is typed in the search. <see cref="Packages"/> is only
    /// what the list shows, and is never the answer to what this computer has.
    /// </summary>
    private IEnumerable<PackageListItem> InstalledRows => _catalog.Where(row => row.HasInstalledVersions);

    /// <summary>
    /// Conditions reported while the list was read, already localized.
    /// </summary>
    /// <remarks>
    /// Kept beside the list rather than in place of it. `06` requires an unavailable
    /// repository to be reported, and a repository that could not answer is the reason a
    /// Package the user knows exists may be missing — so the list and the reason it may be
    /// incomplete are shown together.
    /// </remarks>
    public ObservableCollection<string> Notices { get; } = [];

    /// <summary>The screen's heading.</summary>
    public string Title { get; }

    /// <summary>What the screen is for, in one sentence.</summary>
    public string Description { get; }

    /// <summary>
    /// What this removal cannot tell the user, already localized. Empty when nothing is
    /// unknown.
    /// </summary>
    /// <remarks>
    /// <para>
    /// CR-14 rule 5 makes a removal name what it breaks, and CR-29a supplied the member
    /// that answers it. So this is no longer a standing sentence about every removal —
    /// it is set from the dependants read, immediately before consent is asked for, and is
    /// empty in the ordinary case where the answer is known.
    /// </para>
    /// <para>
    /// It survives for the one case that remains genuinely unanswerable: an installed
    /// Package the catalog no longer declares, whose requirements cannot be read at all
    /// (<see cref="ProblemCodes.RemovalDependantsUnknown"/>). Saying nothing there would
    /// be the reassuring answer in the case where nothing is known.
    /// </para>
    /// <para>
    /// It does not block, in either case: CR-14 rule 5 says dependants are named and never
    /// used to block, and it is the user's machine.
    /// </para>
    /// </remarks>
    public string RemovalNotice
    {
        get => _removalNotice;
        private set => SetProperty(ref _removalNotice, value);
    }

    private string _removalNotice = string.Empty;

    /// <summary>Whether an installation path could be reported for the current selection.</summary>
    public bool HasInstallPath => InstallPath.Length > 0;

    /// <summary>Whether something earlier on the search path answers this tool's name first.</summary>
    public bool IsShadowed => ShadowNotice.Length > 0;

    /// <summary>
    /// Whether the shadowing is one only elevation can undo.
    /// </summary>
    /// <remarks>
    /// Offered for the machine-wide case only. A user-scope entry the developer put there
    /// themselves is theirs to reorder, and raising a consent prompt to edit the machine
    /// block for it would ask for privilege the situation does not need.
    /// </remarks>
    public bool CanTakePrecedence => IsIdle && _shadow is { IsMachineWide: true } && InstallPath.Length > 0;

    /// <summary>
    /// Whether the Install action is offered at all.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Keyed on the <em>selected declared version</em>, not on whether the Package has
    /// anything installed. A Package may declare several versions and a developer may want a
    /// second one; what makes no sense is offering to install the exact version that is
    /// already there, and that is the only case this hides.
    /// </para>
    /// <para>
    /// <b>Visibility, not permission.</b> <c>CanInstall</c> is unchanged and still decides
    /// whether the command runs. The two are separate because a hidden control explains
    /// nothing and a disabled one explains little — the reason a version cannot be had is
    /// stated in words beside it either way.
    /// </para>
    /// </remarks>
    public bool ShowInstall =>
        SelectedPackage is { } package &&
        SelectedVersion is { } version &&
        !package.InstalledVersions.Contains(version.Version, StringComparer.Ordinal);

    /// <summary>
    /// Whether the Update action is offered.
    /// </summary>
    /// <remarks>
    /// Only when there is a newer version this application can actually verify — which is
    /// the Package Manager's answer, not a comparison made here. When there is not, the
    /// reason is still shown in words: hiding the button removes a dead control, and the
    /// four distinct causes of "no update" are what the user actually needs.
    /// </remarks>
    public bool ShowUpdate => SelectedPackage is { IsUpdateAvailable: true };

    /// <summary>Whether the Remove and Repair actions are offered.</summary>
    /// <remarks>
    /// Both act on one installed version, so both appear exactly when one is selected.
    /// Showing them against nothing installed offered the user two operations whose only
    /// possible outcome was a refusal.
    /// </remarks>
    public bool ShowInstalledActions => HasInstalledSelection;

    /// <summary>Whether the selected installed version is the one the shell resolves.</summary>
    public bool SelectedIsDefault =>
        SelectedInstalledVersion is { } version &&
        string.Equals(version, DefaultVersion, StringComparison.Ordinal);

    /// <summary>Whether any installed version is currently the shell's.</summary>
    public bool HasDefaultVersion => DefaultVersion.Length > 0;

    /// <summary>
    /// Whether the selected version can be made the one the shell resolves.
    /// </summary>
    /// <remarks>
    /// Already being the default is not a reason to offer it again: the button would do
    /// nothing and report success, which teaches the user that it does nothing.
    /// </remarks>
    private bool CanMakeDefault => IsIdle && HasInstalledSelection && !SelectedIsDefault;

    /// <summary>Whether a Package is selected, so its detail can be shown.</summary>
    public bool HasSelection => SelectedPackage is not null;

    /// <summary>Whether an installed version is selected, so it can be removed or repaired.</summary>
    public bool HasInstalledSelection => SelectedInstalledVersion is not null;

    /// <summary>Whether a retrieval is reporting progress right now.</summary>
    public bool HasProgress => OperationProgress is not null;

    /// <summary>Whether there is an outcome to show.</summary>
    public bool HasOutcome => Outcome is not null;

    /// <summary>
    /// Whether the screen is free to start something.
    /// </summary>
    /// <remarks>
    /// Reading and operating are both exclusive, and each excludes the other. Exposed as one
    /// value so the view can dim the whole operations area rather than each control in it,
    /// and so "why is this disabled" has one answer.
    /// </remarks>
    public bool IsIdle => !IsBusy && !IsLoading;

    /// <summary>
    /// Reads the package list and everything shown about each Package.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Nothing here blocks the user-interface thread. Every module contract asked is already
    /// asynchronous and continues on a pool thread of its own, so there is no
    /// <c>Task.Run</c> wrapping a synchronous call — `13` §11.2 rule 5. The awaits continue
    /// on the captured context so that the bound collections are only ever changed on the
    /// thread that owns them (rule 6).
    /// </para>
    /// <para>
    /// The read costs no network traffic: search, version listing and availability are all
    /// answered from the shipped catalog, the shipped integrity index and the local cache
    /// (`14` §12.2). That is what makes it acceptable to ask four questions per Package when
    /// the screen opens; with a catalog large enough for that to matter, the questions would
    /// have to move behind selection, and the shape of that is guessed today rather than
    /// known.
    /// </para>
    /// <para>
    /// Cancellation is honoured throughout and is not a failure: a read abandoned because
    /// the user left leaves the previous list in place and says nothing.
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
            // Not a failure and not something to report. The list the user was looking at
            // is still the last one this application actually established.
        }
        catch (Exception exception)
        {
            // Every condition a module can report arrives as a Problem, so anything that
            // arrives as an exception is a defect (§17.2) — and a defect in a read must not
            // take the window down with it. What happened goes to the log in full; the user
            // is told the list could not be read, with no path and no exception text in it.
            _log.LogError(exception, "The package list could not be read");

            Packages.Clear();
            Notices.Clear();
            SelectedPackage = null;
            HasNotices = false;
            StatusMessage = Strings.Packages_LoadFailed;
        }
        finally
        {
            IsLoading = false;
        }
    }

    /// <summary>
    /// Installs the chosen declared version of the chosen Package.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The plan is composed first and the module is asked second, and the order carries a
    /// guarantee: planning performs no IO and touches nothing, so a Package or a version the
    /// catalog does not declare is refused before the user is asked to approve anything.
    /// </para>
    /// <para>
    /// <b>No version is filtered out of the list this command can be pointed at</b>, not even
    /// one the Repository Manager already reported as unobtainable. Refusing here would tell
    /// the user this application cannot install it; letting it reach retrieval tells them
    /// <em>why</em> — that nothing has published a digest for that artifact and the trust
    /// chain will not be bypassed — which is the answer they can act on, and the one `14`
    /// §12.5 requires them to be given.
    /// </para>
    /// </remarks>
    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanInstall))]
    private Task InstallAsync(CancellationToken cancellationToken)
    {
        var row = SelectedPackage;
        var version = SelectedVersion;

        if (row is null || version is null)
        {
            return Task.CompletedTask;
        }

        var (values, dataDirectory) = (RequiredValues.ToArray(), DataDirectoryFor(row.PackageId));

        return RunAsync(
            async token =>
            {
                if (!await IsWantedBesideAsync(row, token).ConfigureAwait(true))
                {
                    return null;
                }

                // T-210 (`13` slice 2.10). Checked before the plan is composed: a Package
                // whose declared dependency is missing would still plan and copy correctly,
                // then sit on disk unable to do anything useful, with nothing having asked
                // first whether it could.
                var dependencies = await _packages
                    .VerifyOwnDependenciesAsync(row.PackageId, token)
                    .ConfigureAwait(true);

                if (dependencies.Value is not { } dependencyReport)
                {
                    return PackageOperationOutcome.Refused(
                        "Packages_Outcome_Install_Refused", dependencies.Problems);
                }

                if (!dependencyReport.IsSatisfied)
                {
                    return PackageOperationOutcome.Refused(
                        "Packages_Outcome_Install_Refused",
                        [.. DependencyProblems(dependencyReport)]);
                }

                await ChooseFreePortAsync(values, token).ConfigureAwait(true);

                var planned = _planner.PlanInstall(new InstallPlanRequest
                {
                    PackageId = row.PackageId,
                    Version = version.Version,
                    PackagesRoot = _paths.PackagesDirectory,

                    // Both bases are handed over on every plan; which one is used is decided
                    // by what the Package declares, not by this screen (CR-30). Passing only
                    // one of them would make the screen the thing that decides placement.
                    SharedProgramsRoot = _paths.SharedProgramsDirectory,

                    // CR-29b. What the developer filled in above, and the location this
                    // Package's hosted data goes to — the second only when something
                    // declared actually writes there. The command is disabled while either
                    // is outstanding, so reaching here means the plan can be composed.
                    SuppliedValues = SuppliedValues(values),
                    DataDirectory = dataDirectory,
                });

                if (planned.Value is not { } request)
                {
                    return PackageOperationOutcome.Refused(
                        "Packages_Outcome_Install_Refused", planned.Problems);
                }

                var report = await _packages
                    .InstallAsync(request, _progress, token)
                    .ConfigureAwait(true);

                return report.Result.IsCancelled ? null
                    : PackageOperationOutcome.Installed(report, report.Result.IsSuccess ? await MoveReplacedAsync(row, version.Version).ConfigureAwait(true) : null);
            },
            cancellationToken);
    }

    /// <summary>
    /// Looks once more for a copy the user has already, and asks whether another one is wanted (CR-86).
    /// The list may have been read before that copy was there.
    /// </summary>
    private async Task<bool> IsWantedBesideAsync(PackageListItem row, CancellationToken cancellationToken)
    {
        if (row.HasInstalledVersions ||
            await CopyElsewhere.FindAsync(_planner, _packages, row.PackageId, _log, cancellationToken).ConfigureAwait(true) is not { } copy)
        {
            return !cancellationToken.IsCancellationRequested;
        }

        row.ShowCopyElsewhere(copy);

        return _dialogs.Confirm(
            Strings.Format(nameof(Strings.Packages_Install_Beside_Title), row.Name),
            Strings.Format(nameof(Strings.Packages_Install_Beside), row.Name, copy.Version ?? Strings.Packages_Elsewhere_VersionUnknown, copy.Root));
    }

    private bool CanInstallNextLine => CanInstall && SelectedPackage is { HasNextLine: true };

    /// <summary>Installs the newer release line beside the one that is there (CR-75).</summary>
    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanInstallNextLine))]
    private Task InstallNextLineAsync(CancellationToken cancellationToken)
    {
        SelectedVersion = SelectedPackage?.Versions.FirstOrDefault(version => version.Version == SelectedPackage.NextLineVersion);

        return InstallAsync(cancellationToken);
    }

    /// <summary>
    /// Looks for a copy of this Package already on the machine, without installing anything.
    /// </summary>
    /// <remarks>
    /// CR-17. The request states where to look and how to confirm a version — both are
    /// facts about the Package, not this screen's to invent — so composing it is the
    /// planner's job, the same as every other operation on this screen (Rule 3). Nothing
    /// this finds is installed by it; that is a separate, not-yet-built step (T-208's CR
    /// on registering a discovered installation), so <see cref="RunAsync"/> is told not to
    /// refresh the list afterwards — there is nothing for a refresh to find.
    /// </remarks>
    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanDiscover))]
    private Task DiscoverAsync(CancellationToken cancellationToken)
    {
        var row = SelectedPackage;

        if (row is null)
        {
            return Task.CompletedTask;
        }

        return RunAsync(
            async token =>
            {
                var planned = _planner.PlanDiscovery(row.PackageId);

                if (planned.Value is not { } request)
                {
                    return PackageOperationOutcome.Refused(
                        "Packages_Outcome_Discover_Refused", planned.Problems);
                }

                var outcome = await _packages.DiscoverAsync(request, token).ConfigureAwait(true);

                if ((outcome.Found.FirstOrDefault(copy => copy.Version is not null) ?? outcome.Found.FirstOrDefault()) is { } found)
                {
                    row.ShowCopyElsewhere(found);
                }

                return PackageOperationOutcome.Discovered(outcome);
            },
            cancellationToken,
            refreshAfter: false);
    }

    /// <summary>Turns an unsatisfied dependency report into refusal Problems.</summary>
    /// <remarks>
    /// The same translation <c>EnvironmentValidator</c> makes from a dependency report to
    /// Problems, made here instead because this caller is the one that asked the question —
    /// the module only knows what remains unmet, not what to tell the user about installing
    /// over it.
    /// </remarks>
    private static IEnumerable<Problem> DependencyProblems(DependencyReport report)
    {
        foreach (var unmet in report.Unmet)
        {
            yield return Problem.Error(
                unmet.Reason == UnmetReason.NotInstalled
                    ? ProblemCodes.PackageDependencyNotInstalled
                    : ProblemCodes.PackageDependencyVersionOutOfRange,
                unmet.Requirement.PackageId.Value,
                unmet.Requirement.Minimum);
        }

        foreach (var conflict in report.Conflicts)
        {
            yield return Problem.Error(
                ProblemCodes.PackageDependencyConflict,
                conflict.PackageId.Value,
                conflict.ReasonCode);
        }
    }

    /// <summary>
    /// Installs the newer version the Package Manager selected, beside the one installed.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The version an update moves to is not chosen here.
    /// <see cref="IPackageOperations.AvailableUpdateAsync"/> owns that selection, and a
    /// second rule on this screen would offer a version the update refuses the day the two
    /// disagreed. When it selected none, this command reports the module's own reason rather
    /// than a general failure — "a newer version exists that cannot be verified" is not "you
    /// are up to date", and only one of them is true of every shipped Package today.
    /// </para>
    /// <para>
    /// The command stays enabled whenever something is installed, including then. A control
    /// that disappeared would leave the user with a version they can see is out of date and
    /// no way to find out why nothing is offered.
    /// </para>
    /// </remarks>
    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanUpdate))]
    private Task UpdateAsync(CancellationToken cancellationToken)
    {
        var row = SelectedPackage;

        if (row is null)
        {
            return Task.CompletedTask;
        }

        var (values, dataDirectory) = (RequiredValues.ToArray(), DataDirectoryFor(row.PackageId));

        return RunAsync(
            async token =>
            {
                if (!row.HasUpdateVersion || !row.HasUpdateFromVersion)
                {
                    return PackageOperationOutcome.RefusedBecause(
                        "Packages_Outcome_Update_Refused", row.UpdateText);
                }

                var current = await FindInstallationAsync(row.PackageId, row.UpdateFromVersion, token)
                    .ConfigureAwait(true);

                if (current.Value is not { } record)
                {
                    return PackageOperationOutcome.Refused(
                        "Packages_Outcome_Update_Refused", current.Problems);
                }

                var planned = _planner.PlanUpdate(new UpdatePlanRequest
                {
                    Current = record,
                    TargetVersion = row.UpdateVersion,
                    PackagesRoot = _paths.PackagesDirectory,
                    SharedProgramsRoot = _paths.SharedProgramsDirectory,

                    // CR-29b. The same settings the installation used, as the developer
                    // has them now. The data directory is left to the record when nothing
                    // declared writes to one, which is what keeps an update pointing at the
                    // directory the previous version created rather than at a new one.
                    SuppliedValues = SuppliedValues(values),
                    DataDirectory = dataDirectory,
                });

                if (planned.Value is not { } request)
                {
                    return PackageOperationOutcome.Refused(
                        "Packages_Outcome_Update_Refused", planned.Problems);
                }

                var report = await _packages
                    .UpdateAsync(request, _progress, token)
                    .ConfigureAwait(true);

                if (!report.Result.IsSuccess)
                {
                    return report.Result.IsCancelled ? null : PackageOperationOutcome.Updated(report);
                }

                // The new version is there, whether or not the user has had enough of waiting.
                var moved = await _projects
                    .MoveAsync(row.PackageId, report.FromVersion, report.ToVersion, CancellationToken.None)
                    .ConfigureAwait(true);

                return PackageOperationOutcome.Updated(
                    report, moved, !await IsInstalledAsync(row.PackageId, report.FromVersion).ConfigureAwait(true));
            },
            cancellationToken);
    }

    /// <summary>
    /// Takes along the Projects of a version that is gone, because this Package keeps only one. They
    /// could not start any more.
    /// </summary>
    private async Task<ProjectsMoved?> MoveReplacedAsync(PackageListItem row, string version)
    {
        ProjectsMoved? moved = null;

        foreach (var old in row.InstalledVersions.Where(old => old != version))
        {
            if (!await IsInstalledAsync(row.PackageId, old).ConfigureAwait(true))
            {
                moved = await _projects.MoveAsync(row.PackageId, old, version, CancellationToken.None).ConfigureAwait(true);
            }
        }

        return moved;
    }

    private async Task<bool> IsInstalledAsync(PackageId packageId, string version) =>
        (await _versions.InstalledAsync(packageId).ConfigureAwait(true)).Any(record => record.Version == version);

    /// <summary>
    /// Removes the chosen installed version.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The removal acts on the installation record — what this application actually created,
    /// on this machine, at the time it ran — and never on the current declaration (§10.4).
    /// The record is read here rather than carried on the row, so a version removed some
    /// other way since the list was read is reported as no longer installed instead of being
    /// deleted from a path that has moved.
    /// </para>
    /// <para>
    /// What it deleted and what it kept are graded apart:
    /// <see cref="RemovalReport.IsComplete"/> is false whenever anything was retained, and a
    /// retained data directory is the ordinary case for a database server (CR-14 rule 2). A
    /// user who removed one and later finds its data still on disk has to have been told that
    /// this was a decision, or they delete it by hand without knowing what it was.
    /// </para>
    /// <para>
    /// It is planned with no dependants, and <see cref="RemovalNotice"/> says so before the
    /// user commits.
    /// </para>
    /// </remarks>
    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanOperateOnInstalled))]
    private Task RemoveAsync(CancellationToken cancellationToken)
    {
        var row = SelectedPackage;
        var version = SelectedInstalledVersion;

        if (row is null || version is null)
        {
            return Task.CompletedTask;
        }

        var values = RequiredValues.ToArray();

        return RunAsync(
            async token =>
            {
                var found = await FindInstallationAsync(row.PackageId, version, token).ConfigureAwait(true);

                if (found.Value is not { } record)
                {
                    return PackageOperationOutcome.Refused(
                        "Packages_Outcome_Remove_Refused", found.Problems);
                }

                // CR-29a. Read here, immediately before the plan, rather than with the
                // list: what is installed changes between a screen load and an operation,
                // and an approval naming a casualty that has since been removed is worse
                // than one naming none.
                var dependants = await _versions
                    .DependantsAsync(record.PackageId, token)
                    .ConfigureAwait(true);

                // Accurate at the moment consent is asked for, rather than a standing
                // sentence. Empty when the dependants are known — the approval itself then
                // names them, which is what CR-14 rule 5 asks for.
                RemovalNotice = dependants.Problems.Count == 0
                    ? string.Empty
                    : ProblemText.Describe(dependants.Problems[0]);

                var planned = _planner.PlanRemoval(new RemovalPlanRequest
                {
                    InstallationRecord = record,
                    Dependants = dependants.Value ?? [],

                    // CR-29b. Most removals substitute nothing — the deletion comes from
                    // the record, not from the declaration (`17` §3.5 rule 8) — but a
                    // Package that ships its own uninstaller may, and a removal refused
                    // for a value nobody asked for would strand the installation.
                    SuppliedValues = SuppliedValues(values),
                });

                if (planned.Value is not { } request)
                {
                    return PackageOperationOutcome.Refused(
                        "Packages_Outcome_Remove_Refused", planned.Problems);
                }

                var report = await _packages.RemoveAsync(request, token).ConfigureAwait(true);

                return report.Result.IsCancelled ? null : PackageOperationOutcome.Removed(report);
            },
            cancellationToken);
    }

    /// <summary>
    /// Repairs the chosen installed version, and reports whether it worked.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Retrieves through the same path an install uses, by CR-28.</b> Repair resolves its
    /// steps immediately — its versioned root already exists on the record, so it waits on
    /// nothing — then retrieves the artifact under the one approval that names it, the same
    /// as install. Every shipped repair operation re-extracts an archive or re-runs a vendor
    /// installer, so it succeeds wherever the shipped integrity index carries a published
    /// digest (six of the eight shipped Packages) and is refused, before approval and before
    /// a restore point, wherever the entry is still a placeholder (apache, mysql — CR-41,
    /// CR-31), with nothing on the machine touched either way.
    /// </para>
    /// <para>
    /// The command is neither hidden nor disabled for it. Hiding it would present a missing
    /// capability as a missing feature, and the user would have no way to learn that the
    /// package definitions are what needs changing.
    /// </para>
    /// <para>
    /// A repair that does run is graded on <see cref="RepairReport.IsVerified"/> rather than
    /// on its result. `13` slice 2.13 requires the verification precisely so that a repair
    /// which ran every step and left the finding in place is not reported as a success — the
    /// failure mode `07` exists to prevent is the user being told the problem is fixed and
    /// stopping their investigation.
    /// </para>
    /// </remarks>
    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanOperateOnInstalled))]
    private Task RepairAsync(CancellationToken cancellationToken)
    {
        var row = SelectedPackage;
        var version = SelectedInstalledVersion;

        if (row is null || version is null)
        {
            return Task.CompletedTask;
        }

        var values = SuppliedValues(RequiredValues);
        var before = _loadedPackageConfiguration?.Values;
        var modules = ModulesToFetch();

        return RunAsync(
            async token =>
            {
                var found = await FindInstallationAsync(row.PackageId, version, token).ConfigureAwait(true);

                if (found.Value is not { } record)
                {
                    return PackageOperationOutcome.Refused(
                        "Packages_Outcome_Repair_Refused", found.Problems);
                }

                var planned = _planner.PlanRepair(new RepairPlanRequest
                {
                    InstallationRecord = record,

                    // CR-29b. A repair re-renders the configuration file the installation
                    // wrote, so it substitutes the same values. The data directory is the
                    // record's, which is why none is passed here: the repair acts on the
                    // installation that exists, not on one derived again today (§10.4).
                    SuppliedValues = values,
                    ModulesToFetch = modules,
                });

                if (planned.Value is not { } request)
                {
                    return PackageOperationOutcome.Refused(
                        "Packages_Outcome_Repair_Refused", planned.Problems);
                }

                var wasRunning = (await _services
                    .StatusAsync(SubjectOf(record, before), token)
                    .ConfigureAwait(true)).IsRunning;

                var report = await _packages.RepairAsync(request, token).ConfigureAwait(true);

                if (report.Result.IsCancelled)
                {
                    return null;
                }

                // Stopped for the repair, as for saving settings. One that failed has started it itself.
                var restarted = report.Result.IsSuccess && wasRunning
                    ? await StartAsync(SubjectOf(record, values), CancellationToken.None).ConfigureAwait(true)
                    : null;

                return PackageOperationOutcome.Repaired(report, restarted);
            },
            cancellationToken);
    }

    /// <summary>
    /// Stops whichever operation is running.
    /// </summary>
    /// <remarks>
    /// <para>
    /// One control rather than one each, because only one operation can be running (see
    /// <see cref="IsBusy"/>) and a user watching a progress bar should not have to work out
    /// which of several stop buttons belongs to it. Each generated cancel command is asked in
    /// turn; the ones that are not running do nothing, because cancelling a command that
    /// never started is what they are defined to ignore.
    /// </para>
    /// <para>
    /// Stopping is not a failure and leaves nothing on screen. What it leaves on the
    /// <em>machine</em> is another matter, and the pipeline reports that: a cancellation
    /// after the first step has run comes back as a partial result, which is graded and
    /// described like any other partial outcome (Rule 13).
    /// </para>
    /// </remarks>
    [RelayCommand(CanExecute = nameof(CanCancelOperation))]
    private void CancelOperation()
    {
        // Begun by another page, or by this one before it was left.
        if (SelectedPackage is { } shown && shown.PackageId != _workingOn?.PackageId && _live.Of(shown.PackageId) is not null)
        {
            _live.Stop(shown.PackageId);
            return;
        }

        OpenPageCancelCommand.Execute(null);
        OpenPlaceCancelCommand.Execute(null);
        SaveSettingsCancelCommand.Execute(null);
        FetchModuleCancelCommand.Execute(null);
        DiscoverCancelCommand.Execute(null);
        InstallCancelCommand.Execute(null);
        UpdateCancelCommand.Execute(null);
        RemoveCancelCommand.Execute(null);
        RepairCancelCommand.Execute(null);
    }

    private bool CanCancelOperation => IsBusy || IsWorkingHere;

    /// <summary>
    /// Whether there is a Package, a declared version, and every value it needs.
    /// </summary>
    /// <remarks>
    /// CR-29(b). An installation missing one of the values its declaration substitutes is
    /// refused by the planner before approval; disabling the command means the user never
    /// meets that refusal, and the field they have to fill in is the control immediately
    /// above the one that is disabled.
    /// </remarks>
    private bool CanInstall =>
        IsIdle && !IsWorkingHere && SelectedPackage is not null && SelectedVersion is not null && AreValuesSupplied && AreValuesUsable;

    /// <summary>
    /// Whether an update can be attempted: something of this Package is installed, and
    /// everything it substitutes has been decided.
    /// </summary>
    /// <remarks>
    /// Deliberately not "an update is available". The four causes of "no update" are four
    /// different things to tell a user, and a disabled button says none of them. An
    /// unfilled value is the fifth, and it is the one the user can act on directly — which
    /// is why it is the only one that disables the command rather than being explained
    /// afterwards.
    /// </remarks>
    private bool CanUpdate =>
        IsIdle && !IsWorkingHere && SelectedPackage is { HasInstalledVersions: true } && AreValuesSupplied;

    /// <summary>Whether an installed version is chosen for a removal or a repair.</summary>
    /// <remarks>
    /// Gated on the values too. A repair re-renders the same configuration file the
    /// installation wrote, so it substitutes the same values — and a repair refused for a
    /// missing one would be refused after the restore point, on an installation the user
    /// asked this application to put right.
    /// </remarks>
    private bool CanOperateOnInstalled =>
        IsIdle && !IsWorkingHere && SelectedPackage is not null && HasInstalledSelection && AreValuesSupplied;

    /// <summary>Whether a search for an already-installed copy can be started.</summary>
    /// <remarks>
    /// CR-17. Gated on a selected Package only — not on a chosen version, and not on
    /// <see cref="AreValuesSupplied"/>. Discovery answers "is this on the machine already",
    /// which is a question worth asking before either of those is decided, not after.
    /// </remarks>
    private bool CanDiscover => IsIdle && SelectedPackage is not null;

    /// <summary>
    /// Runs one operation: clear what the last one said, do the work, report what this one
    /// came to, and leave the screen showing the machine as it now is.
    /// </summary>
    /// <remarks>
    /// <para>
    /// One method for all four because everything except the work itself is identical, and
    /// four copies would be four chances for one of them to stop clearing the busy flag or
    /// to start reporting a cancellation as a failure. The differences travel as the
    /// delegate.
    /// </para>
    /// <para>
    /// <b>Cancellation is not failure and is not reported.</b> It arrives two ways — an
    /// <see cref="OperationCanceledException"/> from a token the user tripped, and a
    /// cancelled <see cref="OperationResult"/>, which is also what a declined approval
    /// produces (C23 makes refusal an outcome rather than an error). Neither leaves anything
    /// on screen, because in both cases the user already knows what they chose.
    /// </para>
    /// <para>
    /// The list is re-read afterwards only when something actually happened and the caller
    /// wants that reflected: a refused operation changed nothing, and
    /// <paramref name="refreshAfter"/> — true by default — is passed as false by discovery,
    /// which never changes the machine either. Both cases would cost a read that could only
    /// produce the same list.
    /// </para>
    /// </remarks>
    private async Task RunAsync(
        Func<CancellationToken, Task<PackageOperationOutcome?>> work,
        CancellationToken cancellationToken,
        bool refreshAfter = true)
    {
        IsBusy = true;
        OperationProgress = null;

        // The Package this is about, whatever the user looks at while it runs.
        _workingOn = SelectedPackage;
        Report(null);

        try
        {
            var result = await work(cancellationToken).ConfigureAwait(true);

            Report(result);

            if (result is not null && !result.IsRefused && refreshAfter)
            {
                // What is installed has changed, so what the screen says about it is now the
                // previous answer. Re-read whatever was pressed: a removal that was too far along to
                // stop is a removal, and the list may not go on showing what is gone.
                await ReadAsync(CancellationToken.None).ConfigureAwait(true);
            }
        }
        catch (OperationCanceledException)
        {
            // Nothing to say. The environment is whatever the pipeline left it as, and the
            // pipeline reports that through the result rather than through an exception.
        }
        catch (Exception exception)
        {
            // A module reports every operational condition as a Problem, so an exception here
            // is a defect (§17.2). It goes to the log in full and reaches the user as one
            // fixed sentence with no path and no exception text in it.
            _log.LogError(exception, "A package operation could not be carried out");

            Report(PackageOperationOutcome.RefusedBecause(
                "Packages_Outcome_Failed", Strings.Error_Unexpected_Message));
        }
        finally
        {
            OperationProgress = null;
            IsBusy = false;
            ShowWork();
        }
    }

    private void Report(PackageOperationOutcome? result)
    {
        _result = result;
        _resultSeen = false;

        if (_left && result is not null && _workingOn is { } row)
        {
            _live.Keep(row.PackageId, result);
        }

        ShowWork();
    }

    /// <summary>
    /// Puts the work and what it came to beside the Package it is about, and one line about it
    /// beside any other.
    /// </summary>
    private void ShowWork()
    {
        var here = SelectedPackage is { } selected && selected.PackageId == _workingOn?.PackageId;

        IsWorkingHere = (IsBusy && here) || (SelectedPackage is { } shown && _live.Of(shown.PackageId) is not null);
        Outcome = here ? _result : null;
        _resultSeen |= Outcome is not null;

        ElsewhereText = SelectedPackage is null || here || _workingOn is not { } other ? string.Empty
            : IsBusy ? Strings.Format(nameof(Strings.Packages_Elsewhere_Working), other.Name)
            : _result is { } result ? Strings.Format(nameof(Strings.Packages_Elsewhere_Finished), other.Name, result.Headline)
            : string.Empty;
    }

    /// <summary>
    /// Opens the selected page, starting the web server, its runtime and a database first.
    /// </summary>
    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanOpenPage))]
    private Task OpenPageAsync(CancellationToken cancellationToken)
    {
        if (SelectedPackage is not { } row)
        {
            return Task.CompletedTask;
        }

        return RunAsync(
            async token =>
            {
                var opened = await _tools.OpenAsync(row.PackageId, database: null, token).ConfigureAwait(true);

                if (opened.Value is { } page)
                {
                    _dialogs.OpenPage(page);
                    return null;
                }

                return opened.IsCancelled
                    ? null
                    : PackageOperationOutcome.Refused("Packages_Outcome_Open_Refused", opened.Problems);
            },
            cancellationToken,
            refreshAfter: false);
    }

    private bool CanOpenPage => IsIdle && HasPage;

    /// <summary>The reading of <see cref="PageAddress"/>, while it runs.</summary>
    internal Task ShowingPage { get; private set; } = Task.CompletedTask;

    private async Task ShowPageAsync(PackageListItem? row)
    {
        PageAddress = string.Empty;
        OpenPageText = row is { HasInstalledVersions: true } && _tools.IsPage(row.PackageId)
            ? Strings.Format(nameof(Strings.Services_OpenTool), row.Name)
            : string.Empty;

        if (row is null || !HasPage)
        {
            return;
        }

        try
        {
            var address = await _tools.AddressAsync(row.PackageId).ConfigureAwait(true);

            if (ReferenceEquals(row, SelectedPackage))
            {
                PageAddress = address?.ToString() ?? string.Empty;
                ShowPlaces();
            }
        }
        catch (Exception ex)
        {
            // The button still says why when it is pressed.
            _log.LogWarning(ex, "The address of {PackageId} could not be read", row.PackageId.Value);
        }
    }

    /// <summary>
    /// Finds the record of one installed version, or reports that it is not installed.
    /// </summary>
    /// <remarks>
    /// Read through the Version Manager's published contract at the moment the operation
    /// runs. A record cached with the list would describe an installation that may since have
    /// been removed — and removal and repair act on the record, so acting on a stale one
    /// would delete or re-extract a path this application no longer owns (§10.4).
    /// </remarks>
    private async Task<OperationResult<InstallationRecord>> FindInstallationAsync(
        PackageId packageId,
        string version,
        CancellationToken cancellationToken)
    {
        var installed = await _versions.InstalledAsync(packageId, cancellationToken).ConfigureAwait(true);

        var record = installed.FirstOrDefault(
            candidate => string.Equals(candidate.Version, version, StringComparison.Ordinal));

        return record is not null
            ? OperationResult<InstallationRecord>.Success(record)
            : OperationResult<InstallationRecord>.Failure(Problem.Error(
                ProblemCodes.RequestedVersionNotInstalled, packageId.Value, version));
    }

    /// <summary>Asks every question the list is built from, then publishes the answers.</summary>
    /// <remarks>
    /// Separate from the command so an operation can refresh the list without going through a
    /// command that is disabled while it is running — and without a second copy of the
    /// question order, which is the thing that would quietly start asking twice.
    /// </remarks>
    private async Task ReadAsync(CancellationToken cancellationToken)
    {
        // Everything, whatever is typed: the list is narrowed from what is in hand (CR-75), and asking
        // four modules about every Package at each letter would make typing wait.
        var outcome = await _repositories
            .SearchAsync(new SearchRequest(), cancellationToken)
            .ConfigureAwait(true);

        var rows = new List<PackageListItem>(outcome.Found.Count);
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

            var versions = await _repositories
                .VersionsAsync(found.PackageId, cancellationToken)
                .ConfigureAwait(true);

            problems.AddRange(update.Problems);
            problems.AddRange(versions.Problems);

            rows.Add(new PackageListItem(found, status, update, versions));
        }

        Publish(rows, problems);

        LookElsewhere(rows);
    }

    /// <summary>How long an answer from the providers is good for.</summary>
    private static readonly TimeSpan CheckInterval = TimeSpan.FromHours(6);

    /// <summary>What the last question to the providers came to, or empty before the first.</summary>
    [ObservableProperty]
    private string versionCheckText = string.Empty;

    /// <summary>Whether there is something to say about the last check.</summary>

    /// <summary>
    /// Asks each Package's own provider which versions exist now, and lists them (CR-54).
    /// </summary>
    /// <remarks>
    /// The list stays usable meanwhile. It is read again only when something was found and no
    /// operation is running: an operation reads it again itself when it finishes.
    /// </remarks>
    [RelayCommand]
    private async Task CheckVersionsAsync()
    {
        VersionCheckText = Strings.Packages_Check_Running;

        try
        {
            var check = await _releases.CheckAsync().ConfigureAwait(true);

            VersionCheckText = Describe(check);

            if (IsIdle)
            {
                await LoadAsync(CancellationToken.None).ConfigureAwait(true);
            }
        }
        catch (Exception exception)
        {
            _log.LogError(exception, "The providers could not be asked for newer versions");

            VersionCheckText = Strings.Packages_Check_Failed;
        }
    }

    /// <summary>Asks by itself when the last answer is old, so that nobody has to remember to.</summary>
    internal Task CheckVersionsWhenDueAsync(DateTimeOffset now) =>
        CheckVersionsCommand.IsRunning || (_releases.LastChecked is { } last && now - last < CheckInterval)
            ? Task.CompletedTask
            : CheckVersionsCommand.ExecuteAsync(null);

    private static string Describe(ProviderCheck check)
    {
        var found = check.Added.Count == 0
            ? Strings.Packages_Check_NothingNew
            : Strings.Format(nameof(Strings.Packages_Check_Found), check.Added.Count);

        return check.Unread.Count == 0
            ? found
            : $"{found} {Strings.Format(nameof(Strings.Packages_Check_Unread), string.Join(", ", check.Unread))}";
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
    /// </remarks>
    private void LookElsewhere(IReadOnlyList<PackageListItem> rows)
    {
        _lookingElsewhere?.Cancel();

        var search = new CancellationTokenSource();
        _lookingElsewhere = search;

        LookingElsewhere = Task.WhenAll(rows
            .Where(row => !row.HasInstalledVersions)
            .Select(async row =>
            {
                var copy = await CopyElsewhere
                    .FindAsync(_planner, _packages, row.PackageId, _log, search.Token)
                    .ConfigureAwait(true);

                if (copy is not null && !search.IsCancellationRequested)
                {
                    row.ShowCopyElsewhere(copy);
                }
            }));
    }

    /// <summary>Puts a completed read in front of the user, and nothing before that.</summary>
    /// <remarks>
    /// One method because the order matters: the collections are filled first, then the
    /// states that describe them are raised. Raising <see cref="HasLoaded"/> earlier would
    /// let a binding read "loaded" while the list was still the previous one.
    /// </remarks>
    /// <summary>
    /// Opens the page that lists every declared Package under its category, where the user also chooses
    /// which of them this list shows. A page and not a dialog: it reads the same catalog.
    /// </summary>
    [RelayCommand]
    private void BrowseCatalog() => _navigation.NavigateTo(typeof(PackageBrowserViewModel));

    // ----- what the list shows (CR-75) -----------------------------------------------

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

    partial void OnFilterChanged(PackageFilter value) => ShowRows();

    partial void OnSearchTermChanged(string value) => ShowRows();

    /// <summary>
    /// Whether a row is listed now. What is typed looks through everything, also what the user chose not
    /// to see in the list, and through the descriptions: Garnet is found by who looks for Redis.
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
        var wanted = _catalog.Where(IsListed).ToList();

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

        HasCatalog = _catalog.Count > 0;
        NothingMatches = HasCatalog && Packages.Count == 0;

        if (SelectedPackage is null || !Packages.Contains(SelectedPackage))
        {
            SelectedPackage = Packages.FirstOrDefault();
        }
    }

    private void Publish(IReadOnlyList<PackageListItem> rows, IReadOnlyList<Problem> problems)
    {
        // Remembered across the replacement so a refresh does not throw the user back to
        // the top of the list — the rows are new objects, so the previous selection can only
        // be found again by identity.
        // On a page that has just been opened, it is the one something is being done with (CR-87).
        var previous = SelectedPackage?.PackageId ?? _live.Any;

        // Kept whole, so the chooser can offer every Package the catalog declares even while
        // the list shows a subset. Filtering the source would make a Package unreachable the
        // moment it was hidden, including from the control that hides it.
        _catalog = rows;

        // The rows are new, and work may still be running on one of them.
        ShowProgress();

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
            SelectedPackage = chosen;
        }

        ShowRows();

        Notices.Clear();

        foreach (var text in Describe(problems))
        {
            Notices.Add(text);
        }

        HasNotices = Notices.Count > 0;

        // Empty only when the read succeeded, found nothing, and had nothing to report.
        // "Nothing found" and "nothing found because the only enabled repository is
        // unreachable" look identical to a user and mean opposite things (`14` §12.1).
        IsEmpty = !HasCatalog && !HasNotices;
        HasLoaded = true;
        ShowUnread();
    }

    /// <summary>Shows what an operation came to that ended while no page was there to say so (CR-87).</summary>
    private void ShowUnread()
    {
        if (IsBusy || _left || _result is not null || _live.Take() is not { } unread ||
            _catalog.FirstOrDefault(row => row.PackageId == unread.Package) is not { } row)
        {
            return;
        }

        _workingOn = row;
        Report(unread.Outcome);
    }

    /// <summary>
    /// Moves the two operation selections onto the Package that was just chosen, and asks
    /// what that Package needs decided.
    /// </summary>
    /// <remarks>
    /// Both selections are reset rather than carried across, because a version number means
    /// nothing outside the Package that declares it: leaving the previous one selected would
    /// point an installation at a version this Package may also declare and the user never
    /// chose. The defaults are the newest declared version and the newest installed one,
    /// which are the two the lists are ordered to put first. The values are rebuilt for the
    /// same reason — a port belongs to the Package that substitutes it, and carrying one
    /// across would offer the previous Package's setting under this Package's name.
    /// </remarks>
    partial void OnSelectedPackageChanged(PackageListItem? value)
    {
        SelectedVersion = value?.Versions.FirstOrDefault();
        ShowVersions = value is { HasInstalledVersions: false };

        // Cleared first, because a version that reads the same as the last one raises no
        // change — and what belongs to it has to be read again for this Package, and after
        // every operation.
        SelectedInstalledVersion = null;

        if (value?.InstalledVersions.FirstOrDefault() is { } installed)
        {
            // Builds the fields too, and fills them with what this version is using.
            SelectedInstalledVersion = installed;
        }
        else
        {
            PublishRequiredValues(value?.PackageId);
        }

        // A result that has been read goes when the user moves on; one that arrived while they
        // were elsewhere waits for them. The refresh after an operation passes through "nothing
        // selected", which is not moving on.
        if (_resultSeen && value is not null && value.PackageId != _workingOn?.PackageId)
        {
            _result = null;
            _resultSeen = false;
        }

        ShowWork();
        ShowingPage = ShowPageAsync(value);
        ShowingProjects = ShowProjectsAsync(value);
    }

    /// <summary>
    /// Rebuilds the fields the selected Package asks the user to fill in.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>CR-29(b), and the whole reason this screen can now install a Package that needs a
    /// port.</b> The planner reads the declaration and reports which values each operation
    /// substitutes and what, if anything, it suggests for each; the fields are built from
    /// that answer and never from a list held here, because a list held here is one this
    /// layer maintains about declarations it may not read (Rule 3).
    /// </para>
    /// <para>
    /// Synchronous, and that is a property of the contract rather than a shortcut: the
    /// planner projects a catalog already in memory and performs no IO (`14` §5.6), so
    /// there is nothing to await and nothing to leave the user waiting on. A selection
    /// change produces the form immediately.
    /// </para>
    /// <para>
    /// Every operation is asked, including ones this Package does not declare — an
    /// undeclared operation is reported rather than answered, and that report is not a
    /// condition to show anyone. Most Packages declare no removal, and a screen that
    /// surfaced that as a notice would put an explanation on screen for the ordinary case.
    /// </para>
    /// <para>
    /// Each field notifies, and the notification is subscribed to, so a value the user
    /// types re-decides whether the four operations may run. Without that the buttons would
    /// stay disabled over a form the user had just completed.
    /// </para>
    /// </remarks>
    private void PublishRequiredValues(PackageId? packageId)
    {
        foreach (var previous in RequiredValues)
        {
            previous.PropertyChanged -= OnRequiredValueChanged;
        }

        RequiredValues.Clear();
        ClearModules();
        _needsDataDirectory = false;

        if (packageId is { } id)
        {
            // CR-39: the cross-package addresses to offer, keyed by the placeholder each
            // fills. An installed dependency that declares a service (a web server's PHP)
            // yields 127.0.0.1:{its port}; anything absent yields nothing, so the field stays
            // empty and the CR-29b refusal applies until the developer supplies it. The
            // installed set is the rows already read, all of them and not only the listed ones: a
            // search for the web server hides the PHP it needs (CR-75). This stays a projection
            // over declarations plus that set, performing no IO of its own.
            var offered = _runtimeAddresses.Offered(id, [.. InstalledRows.Select(row => row.PackageId)]);

            foreach (var operation in Enum.GetValues<PackageOperation>())
            {
                var required = _planner.RequiredValues(id, operation);

                if (required.Value is not { } values)
                {
                    continue;
                }

                _needsDataDirectory |= values.RequiresDataDirectory;

                foreach (var value in values.Values)
                {
                    // One field per name across every operation. The same port declared by
                    // an install and a repair is one setting, and asking for it twice would
                    // let the user give two answers to one question.
                    if (RequiredValues.Any(existing => string.Equals(existing.Name, value.Name, StringComparison.Ordinal)))
                    {
                        continue;
                    }

                    // CR-39: an offered cross-package address takes the place of the declared
                    // default — over it when the declaration also suggests one, in place of it
                    // when the declaration suggests none (the web servers no longer ship a
                    // runtimeAddress suggestion of their own). A value with neither stays
                    // required and empty, where the CR-29b refusal holds until it is supplied.
                    var suggestion = offered.GetValueOrDefault(value.Name) ?? value.DefaultValue;

                    var field = new PackageValue
                    {
                        Name = value.Name,
                        Label = PackageText.Value(value.Name),
                        Hint = PackageText.ValueHint(value.Name),
                        Kind = PackageText.ValueKind(value.Name),

                        // Has a suggestion behind it whether the declaration offered one or the
                        // dependency did — either way the field can be emptied and refilled
                        // rather than blocking as an unanswered required value.
                        HasDefault = suggestion is not null,

                        // Pre-filled, and visibly so. A suggestion the user can see and
                        // change before they approve anything is the difference between a
                        // default and a value nobody chose (`14` CR-13).
                        Text = suggestion ?? string.Empty,
                        Suggestion = suggestion,
                    };

                    Check(field);
                    field.PropertyChanged += OnRequiredValueChanged;
                    RequiredValues.Add(field);
                }
            }
        }

        OnPropertyChanged(nameof(HasRequiredValues));
        RaiseValuesChanged();

        if (packageId is { } chosen)
        {
            ShowingChoices = ShowChoicesAsync(chosen, [.. RequiredValues]);
        }
    }

    /// <summary>
    /// Whether the selected Package hosts data outside its own installed root.
    /// </summary>
    /// <remarks>
    /// Read from the declaration through the planner rather than assumed, and kept as a
    /// flag rather than as a field: the location is one this application derives (CR-29b),
    /// so there is nothing for the user to decide and nothing to show them. What it decides
    /// is whether a plan carries one at all — recording a data directory for a Package that
    /// hosts none would have a removal announce that it kept a directory nothing created.
    /// </remarks>
    private bool _needsDataDirectory;

    private void OnRequiredValueChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (sender is not PackageValue field)
        {
            return;
        }

        if (string.Equals(e.PropertyName, nameof(PackageValue.Text), StringComparison.Ordinal))
        {
            Check(field);
            CheckingPort = WarnAboutPortAsync(field);

            if (field.Kind == PackageValueKind.Modules)
            {
                ReadModulesField();
            }
        }

        if (e.PropertyName is nameof(PackageValue.IsChanged) or nameof(PackageValue.Problem))
        {
            RaiseValuesChanged();
        }
    }

    private void RaiseValuesChanged()
    {
        OnPropertyChanged(nameof(AreValuesSupplied));
        OnPropertyChanged(nameof(HasChanges));

        SaveSettingsCommand.NotifyCanExecuteChanged();
        UndoSettingsCommand.NotifyCanExecuteChanged();
        FetchModuleCommand.NotifyCanExecuteChanged();

        InstallCommand.NotifyCanExecuteChanged();
        UpdateCommand.NotifyCanExecuteChanged();
        RemoveCommand.NotifyCanExecuteChanged();
        RepairCommand.NotifyCanExecuteChanged();
    }

    /// <summary>
    /// Replaces a port that is already taken with one that is free (CR-53, `22` 1.7).
    /// </summary>
    /// <remarks>
    /// Taken by any installed Package, running or not, because two of them would refuse each
    /// other the day both are started. Taken by another program only when the port is the
    /// suggested one: a port the user typed is theirs to clear. The field changes too, so the
    /// choice can be seen.
    /// </remarks>
    private async Task ChooseFreePortAsync(IReadOnlyList<PackageValue> values, CancellationToken cancellationToken)
    {
        var fields = values.Where(value => value.Kind == PackageValueKind.Port).ToArray();

        if (fields.Length == 0)
        {
            return;
        }

        var taken = await PortOwnersAsync(except: null, cancellationToken).ConfigureAwait(true);

        foreach (var field in fields)
        {
            if (!int.TryParse(field.Text, NumberStyles.None, CultureInfo.InvariantCulture, out var port))
            {
                continue;
            }

            var suggested = field.Text == field.Suggestion;

            while (port < 65535 &&
                (taken.ContainsKey(port) || (suggested && await _ports.IsInUseAsync(port, cancellationToken).ConfigureAwait(true))))
            {
                // Below 1024 every number belongs to some other service, so 81 is not the next best to 80.
                port = port < 1024 ? 8080 : port + 1;
            }

            field.Text = port.ToString(CultureInfo.InvariantCulture);

            // A Package with two ports needs two different ones.
            taken.TryAdd(port, field.Label);
        }
    }

    /// <summary>The port of every installed version, and whose it is.</summary>
    private async Task<Dictionary<int, string>> PortOwnersAsync(InstallationRecord? except, CancellationToken cancellationToken)
    {
        var ports = new Dictionary<int, string>();

        foreach (var row in InstalledRows.ToArray())
        {
            foreach (var record in await _versions.InstalledAsync(row.PackageId, cancellationToken).ConfigureAwait(true))
            {
                if (record.PackageId == except?.PackageId && record.Version == except.Version)
                {
                    continue;
                }

                var read = await _configuration
                    .ReadAsync(record.PackageId, record.Version, record.InstallRoot, cancellationToken)
                    .ConfigureAwait(true);

                foreach (var (name, value) in read.Value?.Values ?? new Dictionary<string, string>(StringComparer.Ordinal))
                {
                    if (PackageText.ValueKind(name) == PackageValueKind.Port &&
                        int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var port))
                    {
                        ports.TryAdd(port, $"{row.Name} {record.Version}");
                    }
                }
            }
        }

        return ports;
    }

    /// <summary>What the user has decided, keyed as the plan requests carry it.</summary>
    /// <remarks>
    /// From the fields as they were when the button was pressed: choosing another Package while
    /// the operation runs replaces them with that one's. Blank entries
    /// are dropped rather than passed as empty text: an empty value is not a decision, and
    /// the planner treats a name it does not hold and a name holding nothing identically
    /// (CR-29b) — which is what keeps the two from having to be checked separately.
    /// </remarks>
    private static IReadOnlyDictionary<string, string> SuppliedValues(IReadOnlyList<PackageValue> values)
    {
        var supplied = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var value in values.Where(value => value.IsSupplied))
        {
            supplied[value.Name] = value.Text.Trim();
        }

        return supplied;
    }

    /// <summary>
    /// Where the selected Package's hosted data lives, or null when it hosts none.
    /// </summary>
    /// <remarks>
    /// <para>
    /// CR-29(b)'s other half, joined up. <see cref="IAppPaths.PackageDataDirectory"/> is
    /// the base and the Version Manager derives the per-Package root from it — keyed by
    /// Package and never by version, so an update leaves the data where the previous
    /// version put it. Neither half is composed here: this layer builds no paths.
    /// </para>
    /// <para>
    /// Null when nothing declared mentions one, which is most Packages. Supplying a
    /// location anyway would put a path on the installation record that nothing ever
    /// created, and a removal would then report that it kept a directory that does not
    /// exist.
    /// </para>
    /// </remarks>
    private string? DataDirectoryFor(PackageId packageId) =>
        _needsDataDirectory ? _versions.DataRoot(_paths.PackageDataDirectory, packageId) : null;

    /// <summary>The Package the running, or last, operation is about.</summary>
    private PackageListItem? _workingOn;

    /// <summary>What that operation came to, shown only beside its own Package.</summary>
    private PackageOperationOutcome? _result;

    private bool _resultSeen;

    /// <summary>
    /// Reports where the newly selected installed version lives.
    /// </summary>
    /// <remarks>
    /// Cleared first, so the previous Package's directory is never on screen beside this
    /// Package's name while the read is in flight. A stale path is worse than none: it is
    /// the one field a user would copy without re-reading the heading above it.
    /// </remarks>
    partial void OnSelectedInstalledVersionChanged(string? value)
    {
        InstallPath = string.Empty;
        _record = null;
        Places.Clear();
        ShadowNotice = string.Empty;

        PackageConfigurationMessage = string.Empty;
        _loadedPackageConfiguration = null;

        if (SelectedPackage is not { } package || value is null)
        {
            return;
        }

        // Back to the suggestions, so a version whose own settings cannot be read is never
        // offered the ones of the version chosen before it.
        PublishRequiredValues(package.PackageId);

        // Not awaited, because a property change notification cannot be. Every failure is
        // handled inside, so nothing escapes to the unobserved-task handler; the field is a
        // read-only convenience and no operation depends on it having arrived.
        _ = ReportInstallPathAsync(package.PackageId, value);
        _ = RefreshDefaultVersionAsync(package.PackageId);
        ShowingDetails = LoadPackageConfigurationAsync(package.PackageId, value);
    }

    /// <summary>Reads the selected installed version's configuration (T-306; CR-5).</summary>
    private async Task LoadPackageConfigurationAsync(PackageId packageId, string version)
    {
        var generation = ++_packageConfigurationGeneration;

        var found = await FindInstallationAsync(packageId, version, CancellationToken.None).ConfigureAwait(true);

        if (generation != _packageConfigurationGeneration || found.Value is not { } record)
        {
            return;
        }

        _record = record;

        var read = await _configuration
            .ReadAsync(packageId, version, record.InstallRoot, CancellationToken.None)
            .ConfigureAwait(true);

        if (generation != _packageConfigurationGeneration)
        {
            return;
        }

        if (!read.IsSuccess || read.Value is not { } configuration)
        {
            // Absent is damage (`07`), not "never created" — every install writes one. Said
            // rather than left blank with no explanation, but nothing here repairs it: that
            // stays Diagnostics and Repair's path.
            PackageConfigurationMessage = read.Problems.Count > 0
                ? ProblemText.Describe(read.Problems[0])
                : Strings.Packages_Configuration_ReadFailed;

            ShowPlaces();

            return;
        }

        _loadedPackageConfiguration = configuration;
        ShowInstalledValues(configuration);
        ShowPlaces();
        await ShowModulesAsync(record, generation).ConfigureAwait(true);
    }

    /// <summary>Fills the fields with what the installed version is using.</summary>
    /// <remarks>
    /// Over the declaration's suggestion, not only where there is none: a repair renders
    /// what these fields hold, and a suggested port would replace the one in use.
    /// </remarks>
    private void ShowInstalledValues(PackageConfiguration configuration)
    {
        foreach (var field in RequiredValues)
        {
            if (configuration.Values.TryGetValue(field.Name, out var value) && !string.IsNullOrWhiteSpace(value))
            {
                field.Applied = value;
                field.Text = value;
            }
            else if (field.Kind == PackageValueKind.Modules)
            {
                // Installed before there were switches: what is on is what was always on.
                field.Applied = field.Suggestion;
            }
        }
    }

    /// <summary>
    /// Makes the selected installed version the one the user's shell resolves.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Outside <c>RunAsync</c> and outside the Rule 6 pipeline, deliberately: this installs
    /// nothing, retrieves nothing and cannot leave the environment half-changed. What it
    /// edits is one entry of the user's own search path, which CR-13's boundary places
    /// inside the user's scope and which they can undo without an administrator.
    /// </para>
    /// <para>
    /// It re-reads the default afterwards instead of assuming the write took: the answer
    /// this screen shows is what the path says, not what this application last asked for.
    /// </para>
    /// </remarks>
    [RelayCommand(CanExecute = nameof(CanMakeDefault))]
    private async Task MakeDefaultAsync()
    {
        if (SelectedPackage is not { } package || SelectedInstalledVersion is not { } version)
        {
            return;
        }

        var result = await _versions.MakeDefaultAsync(package.PackageId, version).ConfigureAwait(true);

        if (!result.IsSuccess)
        {
            Outcome = PackageOperationOutcome.Refused(
                "Packages_Outcome_Default_Refused", result.Problems);
        }

        await RefreshDefaultVersionAsync(package.PackageId).ConfigureAwait(true);
    }

    /// <summary>
    /// Asks Windows to resolve this installation first, which needs elevation.
    /// </summary>
    /// <remarks>
    /// <para>
    /// CR-13 revision 2 and the answer to CR-32. The machine block is the only place an
    /// entry can be written that outranks another machine-wide installation, and writing it
    /// requires administrative privilege — so this raises a consent prompt through the
    /// helper and does nothing else.
    /// </para>
    /// <para>
    /// <b>Declining is not a failure.</b> The package stays installed and the machine path
    /// stays as it was; the screen re-reads the search path afterwards and goes on saying
    /// which copy the shell will run. Reporting that as an error would tell the user
    /// something went wrong when they made a choice.
    /// </para>
    /// </remarks>
    [RelayCommand(CanExecute = nameof(CanTakePrecedence))]
    private async Task TakePrecedenceAsync()
    {
        if (SelectedPackage is not { } package || InstallPath.Length == 0)
        {
            return;
        }

        var registered = await _machinePath.RegisterAsync(InstallPath).ConfigureAwait(true);

        if (!registered.IsSuccess)
        {
            Outcome = PackageOperationOutcome.Refused(
                "Packages_Outcome_Precedence_Refused", registered.Problems);
        }

        // Re-read rather than assume. What the screen reports about which copy runs is what
        // the search path says now, including after a prompt the user declined.
        if (SelectedInstalledVersion is { } version)
        {
            await ReportInstallPathAsync(package.PackageId, version).ConfigureAwait(true);
        }
    }

    // The wording a shadowing answer becomes moved to the presentation boundary
    // (see ShadowText) when the overview began asking the same question about every
    // installed Package. One rule for one fact: two screens wording CR-32 separately is
    // two chances for one of them to tell a user with a machine-wide copy that they can
    // fix it themselves.

    private async Task RefreshDefaultVersionAsync(PackageId packageId)
    {
        try
        {
            DefaultVersion = await _versions.DefaultVersionAsync(packageId).ConfigureAwait(true) ?? string.Empty;
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "Could not read the default version for {PackageId}", packageId.Value);

            DefaultVersion = string.Empty;
        }
    }

    private async Task ReportInstallPathAsync(PackageId packageId, string version)
    {
        try
        {
            var installed = await _versions.InstalledAsync(packageId).ConfigureAwait(true);

            var record = installed.FirstOrDefault(
                candidate => string.Equals(candidate.Version, version, StringComparison.Ordinal));

            // The selection may have moved on while this was in flight — the user clicking
            // down a list produces one of these per row. Applying an answer for a version
            // that is no longer selected is how the path comes to disagree with the version
            // number printed above it.
            if (string.Equals(SelectedInstalledVersion, version, StringComparison.Ordinal))
            {
                InstallPath = record?.InstallRoot ?? string.Empty;

                // CR-32. Asked of the directory that was actually installed to, so the answer
                // is about this installation rather than about the Package in general.
                _shadow = record is null ? null : _userPath.Shadowing(record.InstallRoot);
                ShadowNotice = ShadowText.Describe(_shadow);
            }
        }
        catch (Exception ex)
        {
            // Logged, not reported. The screen's contract is unaffected: the path is absent,
            // which is what the empty state already means, and raising a notice for it would
            // put an error in front of the user about a field they did not ask for.
            _log.LogWarning(ex, "Could not report the installation path for {PackageId}", packageId.Value);

            InstallPath = string.Empty;
            ShadowNotice = string.Empty;
        }
    }

    /// <summary>Turns the reported conditions into distinct sentences.</summary>
    /// <remarks>
    /// <para>
    /// Rendered through <see cref="ProblemText"/>, which resolves the stable code and never
    /// touches <see cref="Problem.Detail"/> — the detail is developer context holding paths
    /// and exception text, and `11` forbids surfacing it.
    /// </para>
    /// <para>
    /// Deduplicated by code, because one consultation answers all four questions asked per
    /// Package: a repository that could not be reached would otherwise be reported once per
    /// Package per question, and a screen repeating one condition eleven times reads as
    /// eleven failures.
    /// </para>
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
