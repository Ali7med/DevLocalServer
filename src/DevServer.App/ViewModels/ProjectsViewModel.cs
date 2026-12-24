using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevServer.App.Presentation;
using DevServer.App.Resources;
using DevServer.App.Services;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.EnvironmentManager;
using DevServer.Core.Modules.ProjectManager;
using DevServer.Core.Results;
using Microsoft.Extensions.Logging;

namespace DevServer.App.ViewModels;

/// <summary>
/// Registers, imports, assigns an Environment to, verifies and removes Projects
/// (T-301–T-304, T-307, T-310; `04`).
/// </summary>
/// <remarks>
/// <para>
/// <b>No tool name appears in this file.</b> A Project's type is free text the user types
/// and this application validates the shape of, never a choice from a catalog this build
/// does not have — `04` gives four examples and no closed list, and CR-26 is still open.
/// </para>
/// <para>
/// <b>Starting a Project is on this screen, and it was not before.</b> It used to be blocked
/// on CR-43 — nothing could turn a Project's Environment into services the Service Manager
/// would accept. CR-43 and CR-46 were answered on 2026-08-13 and built, and Start, Stop and
/// Restart are `04`'s Project Operations reached the way `13` §5.3 rule 5 requires.
/// </para>
/// <para>
/// <b>A Project's state is re-read after every control, never assumed.</b> A start that
/// contains a failure (CR-46(b)) leaves some services running and some not, and the row is
/// refreshed from the modules rather than set from what this screen asked for.
/// </para>
/// <para>
/// <b>A removal is never confirmed here.</b> The Project removal workflow asks the approval
/// contract itself, about the Project and its files in one question — the same separation the
/// Packages screen keeps (`14` §7.1).
/// </para>
/// </remarks>
public sealed partial class ProjectsViewModel : ObservableObject
{
    private readonly IProjectOperations _projects;
    private readonly IEnvironmentOperations _environments;
    private readonly IProjectSites _sites;
    private readonly IProjectEnvironmentSetup _setup;
    private readonly IProjectTools _tools;
    private readonly ITerminalService _terminal;
    private readonly IDialogService _dialogs;
    private readonly IFixes _fixes;
    private readonly IProjectBlueprints _blueprints;
    private readonly ISiteNames _names;
    private readonly ISharedSites _sharing;
    private SynchronizationContext? _screen;
    private readonly ILogger<ProjectsViewModel> _log;

    public ProjectsViewModel(
        IProjectOperations projects,
        IEnvironmentOperations environments,
        IProjectSites sites,
        IProjectEnvironmentSetup setup,
        IProjectTools tools,
        ITerminalService terminal,
        IDialogService dialogs,
        NewProjectViewModel newProject,
        ImportViewModel import,
        IFixes fixes,
        IProjectBlueprints blueprints,
        ISiteNames names,
        ISharedSites sharing,
        ProjectProcessesViewModel processes,
        LiveProjects live,
        IProjectTypeSource types,
        IPackageIndexSource packages,
        ILogger<ProjectsViewModel> log)
    {
        _live = live;
        _types = types;
        _packages = packages;
        _projects = projects;
        _environments = environments;
        _sites = sites;
        _setup = setup;
        _tools = tools;
        _terminal = terminal;
        _dialogs = dialogs;
        _fixes = fixes;
        _blueprints = blueprints;
        _names = names;
        _sharing = sharing;
        Processes = processes;
        _log = log;

        Use(newProject, import);

        Title = Strings.Projects_Title;
        Description = Strings.Projects_Description;
    }

    /// <summary>The commands that run with the selected Project.</summary>
    public ProjectProcessesViewModel Processes { get; }

    /// <summary>The form that makes a Project from nothing.</summary>
    public NewProjectViewModel New { get; private set; } = null!;

    /// <summary>The form that brings Projects over from another tool.</summary>
    public ImportViewModel Import { get; private set; } = null!;

    public string Title { get; }

    public string Description { get; }

    public ObservableCollection<ProjectListItem> Projects { get; } = [];

    public ObservableCollection<EnvironmentOption> AvailableEnvironments { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    [NotifyCanExecuteChangedFor(nameof(LoadCommand))]
    [NotifyCanExecuteChangedFor(nameof(RegisterCommand))]
    [NotifyCanExecuteChangedFor(nameof(RemoveCommand))]
    [NotifyCanExecuteChangedFor(nameof(AssignEnvironmentCommand))]
    [NotifyCanExecuteChangedFor(nameof(VerifyCommand))]
    [NotifyCanExecuteChangedFor(nameof(SaveProjectConfigurationCommand))]
    [NotifyCanExecuteChangedFor(nameof(StartCommand))]
    [NotifyCanExecuteChangedFor(nameof(FixCommand))]
    [NotifyCanExecuteChangedFor(nameof(BuildCommand))]
    [NotifyCanExecuteChangedFor(nameof(SaveBlueprintCommand))]
    [NotifyCanExecuteChangedFor(nameof(ShareCommand))]
    [NotifyCanExecuteChangedFor(nameof(StopSharingCommand))]
    [NotifyCanExecuteChangedFor(nameof(StopCommand))]
    [NotifyCanExecuteChangedFor(nameof(RestartCommand))]
    [NotifyCanExecuteChangedFor(nameof(OpenSiteCommand))]
    [NotifyCanExecuteChangedFor(nameof(OpenTerminalCommand))]
    private bool isLoading;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    [NotifyCanExecuteChangedFor(nameof(LoadCommand))]
    [NotifyCanExecuteChangedFor(nameof(RegisterCommand))]
    [NotifyCanExecuteChangedFor(nameof(RemoveCommand))]
    [NotifyCanExecuteChangedFor(nameof(AssignEnvironmentCommand))]
    [NotifyCanExecuteChangedFor(nameof(VerifyCommand))]
    [NotifyCanExecuteChangedFor(nameof(SaveProjectConfigurationCommand))]
    [NotifyCanExecuteChangedFor(nameof(StartCommand))]
    [NotifyCanExecuteChangedFor(nameof(FixCommand))]
    [NotifyCanExecuteChangedFor(nameof(BuildCommand))]
    [NotifyCanExecuteChangedFor(nameof(SaveBlueprintCommand))]
    [NotifyCanExecuteChangedFor(nameof(ShareCommand))]
    [NotifyCanExecuteChangedFor(nameof(StopSharingCommand))]
    [NotifyCanExecuteChangedFor(nameof(StopCommand))]
    [NotifyCanExecuteChangedFor(nameof(RestartCommand))]
    [NotifyCanExecuteChangedFor(nameof(OpenSiteCommand))]
    [NotifyCanExecuteChangedFor(nameof(OpenTerminalCommand))]
    private bool isBusy;

    [ObservableProperty]
    private bool hasLoaded;

    [ObservableProperty]
    private bool isEmpty;

    /// <summary>Whether the form that adds a Project is open. The page is about the Projects there are.</summary>
    [ObservableProperty]
    private bool isAdding;

    /// <summary>How many Projects are running, out of all of them.</summary>
    [ObservableProperty]
    private string summary = string.Empty;

    [ObservableProperty]
    private string statusMessage = string.Empty;

    /// <summary>What went well and is worth knowing, apart from <see cref="StatusMessage"/>'s problems.</summary>
    [ObservableProperty]
    private string noticeMessage = string.Empty;

    /// <summary><see cref="StatusMessage"/> when it is about no Project on the list. Otherwise its row says it.</summary>
    [ObservableProperty]
    private string pageStatus = string.Empty;

    /// <summary><see cref="NoticeMessage"/>, shown by the same rule.</summary>
    [ObservableProperty]
    private string pageNotice = string.Empty;

    /// <summary>The Project the two messages are about.</summary>
    private ProjectId? _subject;

    /// <summary>What can be done about <see cref="StatusMessage"/>, or null (CR-68).</summary>
    private FixItem? _fix;

    /// <summary>The command <see cref="StatusMessage"/> is about, as it was reported, or empty. It has a log.</summary>
    private string _failedProcess = string.Empty;

    partial void OnStatusMessageChanged(string value) => PlaceMessages();

    partial void OnNoticeMessageChanged(string value) => PlaceMessages();

    /// <summary>Begins something new: what was said before is over, and what is said next is about this.</summary>
    private void About(ProjectId? project)
    {
        _subject = project;
        _fix = null;
        _failedProcess = string.Empty;
        StatusMessage = string.Empty;
        NoticeMessage = string.Empty;
    }

    private void PlaceMessages()
    {
        var onRow = false;

        foreach (var row in Projects)
        {
            var isSubject = row.Id == _subject;
            onRow |= isSubject;
            row.Failure = isSubject ? StatusMessage : string.Empty;
            row.Fix = isSubject && StatusMessage.Length > 0 ? _fix : null;
            row.FailedProcess = isSubject && StatusMessage.Length > 0 ? _failedProcess : string.Empty;
            row.Notice = isSubject ? NoticeMessage : string.Empty;
        }

        PageStatus = onRow ? string.Empty : StatusMessage;
        PageNotice = onRow ? string.Empty : NoticeMessage;
    }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RemoveCommand))]
    [NotifyCanExecuteChangedFor(nameof(AssignEnvironmentCommand))]
    [NotifyCanExecuteChangedFor(nameof(VerifyCommand))]
    [NotifyCanExecuteChangedFor(nameof(SaveProjectConfigurationCommand))]
    [NotifyCanExecuteChangedFor(nameof(StartCommand))]
    [NotifyCanExecuteChangedFor(nameof(FixCommand))]
    [NotifyCanExecuteChangedFor(nameof(BuildCommand))]
    [NotifyCanExecuteChangedFor(nameof(SaveBlueprintCommand))]
    [NotifyCanExecuteChangedFor(nameof(ShareCommand))]
    [NotifyCanExecuteChangedFor(nameof(StopSharingCommand))]
    [NotifyCanExecuteChangedFor(nameof(StopCommand))]
    [NotifyCanExecuteChangedFor(nameof(RestartCommand))]
    [NotifyCanExecuteChangedFor(nameof(OpenSiteCommand))]
    [NotifyCanExecuteChangedFor(nameof(OpenTerminalCommand))]
    [NotifyPropertyChangedFor(nameof(OffersEnvironment))]
    [NotifyPropertyChangedFor(nameof(Mode))]
    private ProjectListItem? selected;

    /// <summary>The selected Project's configuration values (T-305; `05`).</summary>
    public ObservableCollection<ConfigurationValueItem> ProjectConfigurationValues { get; } = [];

    /// <summary>What the selected Project's code runs on. Choosing another version moves the Project to it.</summary>
    public ObservableCollection<ProjectRuntimeChoice> Runtimes { get; } = [];

    private int _runtimeGeneration;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddProjectConfigurationValueCommand))]
    private string newProjectConfigKey = string.Empty;

    [ObservableProperty]
    private string newProjectConfigValue = string.Empty;

    private int _configurationGeneration;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RegisterCommand))]
    private string newProjectName = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RegisterCommand))]
    private string newProjectLocation = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RegisterCommand))]
    private string newProjectType = string.Empty;

    /// <summary>What `IdentifyTypeAsync` said about the current location, once asked.</summary>
    [ObservableProperty]
    private string identificationMessage = string.Empty;

    /// <summary>The kind the folder was recognised as, or empty (CR-26).</summary>
    [ObservableProperty]
    private string recognitionMessage = string.Empty;

    private int _identificationGeneration;

    // What this screen filled in. A field that still holds it may be filled in again for another
    // folder; anything else is the user's own.
    private string _suggestedName = string.Empty;
    private string _suggestedType = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AssignEnvironmentCommand))]
    [NotifyPropertyChangedFor(nameof(OffersEnvironment))]
    private EnvironmentOption? selectedEnvironmentToAssign;

    /// <summary>Whether the list shows another Environment than the one in use, so there is something to confirm.</summary>
    public bool OffersEnvironment =>
        SelectedEnvironmentToAssign is { } chosen && Selected is { } project && chosen.Id != project.AssignedEnvironmentId;

    public bool IsIdle => !IsLoading && !IsBusy;

    private bool CanRegister =>
        IsIdle
        && !string.IsNullOrWhiteSpace(NewProjectName)
        && !string.IsNullOrWhiteSpace(NewProjectLocation)
        && ProjectType.TryCreate(NewProjectType, out _);

    private bool CanActOnSelected => IsIdle && Selected is { IsMaking: false };

    /// <summary>
    /// A button on a row acts on that row, and one without a row on the open one. Not while it is being made,
    /// and not while another page is starting or stopping it (CR-88).
    /// </summary>
    private bool CanActOn(ProjectListItem? item) => IsIdle && (item ?? Selected) is { IsReady: true, IsAtWork: false };

    private bool CanAssign => CanActOnSelected && SelectedEnvironmentToAssign is not null;

    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(IsIdle))]
    private Task LoadAsync(CancellationToken cancellationToken)
    {
        About(null);
        return ReadAsync(cancellationToken);
    }

    /// <summary>Reads the list without taking back what is said on it: nobody asked for this, so nobody has read that.</summary>
    private async Task ReadAsync(CancellationToken cancellationToken)
    {
        IsLoading = true;
        _isStale = false;

        try
        {
            await ReadNamesAsync(cancellationToken).ConfigureAwait(true);

            var environments = await _environments.ListAsync(cancellationToken).ConfigureAwait(true);
            var environmentNames = environments.ToDictionary(e => e.Id, e => e.Name);
            _supplies = environments.ToDictionary(environment => environment.Id, environment => environment.Supplies);

            var options = environments.OrderBy(e => e.Name, StringComparer.Ordinal).Select(e => new EnvironmentOption(e.Id, e.Name)).ToList();

            // Emptied only for a reason: with it goes what is chosen in the list and not used yet.
            if (!options.SequenceEqual(AvailableEnvironments))
            {
                AvailableEnvironments.Clear();
                options.ForEach(AvailableEnvironments.Add);
            }

            var projects = await _projects.ListAsync(cancellationToken).ConfigureAwait(true);
            var addresses = await _sites.AddressesAsync(cancellationToken).ConfigureAwait(true);
            var selectedId = Selected?.Id;
            var rows = new List<ProjectListItem>();

            foreach (var project in projects)
            {
                // A row that is still right is kept, so that reading again closes nothing the user
                // has open and loses nothing half typed.
                var item = Projects.FirstOrDefault(row => row.Shows(project)) ?? new ProjectListItem(project);
                item.Address = addresses.GetValueOrDefault(project.Id);
                item.SharedAddress = _sharing.Shared.GetValueOrDefault(project.Id);
                item.KindName = _kinds.GetValueOrDefault(item.Type)?.Name ?? item.Type;
                item.ForgetVerification();

                var status = await _projects.StatusAsync(project.Id, cancellationToken).ConfigureAwait(true);

                if (status.IsSuccess && status.Value is not null)
                {
                    item.ApplyStatus(status.Value);
                }

                // After its state, which knows nothing of this and would say that it can be started.
                var configured = await _projects.GetConfigurationAsync(project.Id, cancellationToken).ConfigureAwait(true);
                item.ApplyUnfinished(configured.Value is { IsUnfinished: true } && _live.Of(project.Id) is not { IsMaking: true });

                var assigned = await _projects.AssignedEnvironmentAsync(project.Id, cancellationToken)
                    .ConfigureAwait(true);

                item.ApplyAssignedEnvironment(
                    assigned.Value,
                    assigned.Value is { } environmentId ? environmentNames.GetValueOrDefault(environmentId) : null);

                var described = await _blueprints.ReadAsync(project.Location, cancellationToken).ConfigureAwait(true);
                item.CanBuild = described is not null &&
                    !await _blueprints.IsMetAsync(project.Id, described, cancellationToken).ConfigureAwait(true);

                rows.Add(item);
            }

            if (!rows.SequenceEqual(Projects))
            {
                Projects.Clear();
                rows.ForEach(Projects.Add);
            }

            ShowJobs();
            PlaceMessages();

            var open = rows.FirstOrDefault(row => row.Id == selectedId);

            if (ReferenceEquals(open, Selected))
            {
                ShowWhatItUses(open, keepTyped: true);
            }
            else
            {
                Selected = open;
            }

            OpenListed();
            Summarise();
            IsEmpty = rows.Count == 0;
            HasLoaded = true;
        }
        catch (OperationCanceledException)
        {
            // The user stopped it.
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "The projects list could not be read");
            StatusMessage = Strings.Projects_LoadFailed;
        }
        finally
        {
            IsLoading = false;
        }
    }

    private void Summarise() => Summary = Projects.Count == 0
        ? string.Empty
        : Strings.Format(nameof(Strings.Services_Summary), Projects.Count(row => row.IsRunning), Projects.Count);

    /// <summary>Reloads the selected Project's configuration values (T-305).</summary>
    /// <remarks>
    /// Loaded on demand rather than with the list — `05` gives Project Configuration no
    /// fixed keys, so nothing about it is needed until a Project is actually open, the same
    /// reasoning <see cref="IProjectOperations.GetConfigurationAsync"/> itself documents.
    /// </remarks>
    partial void OnSelectedChanged(ProjectListItem? value)
    {
        _ = LoadProjectConfigurationAsync(value?.Id);
        ShowWhatItUses(value);
    }

    private void ShowWhatItUses(ProjectListItem? project, bool keepTyped = false)
    {
        // The list shows what is assigned. Left empty, it read as if nothing were. Another one that was
        // chosen and not used yet stays, when it is only that the page was read again.
        if (!keepTyped || SelectedEnvironmentToAssign is null || !AvailableEnvironments.Contains(SelectedEnvironmentToAssign))
        {
            SelectedEnvironmentToAssign = AvailableEnvironments.FirstOrDefault(option => option.Id == project?.AssignedEnvironmentId);
        }

        OnPropertyChanged(nameof(OffersEnvironment));
        _ = LoadRuntimeAsync(project?.Id);
        ShowingProcesses = Processes.ShowAsync(project?.Id, project is { IsRunning: true }, keepTyped);
    }

    /// <summary>The reading of what runs with the selected Project, while it goes on.</summary>
    internal Task ShowingProcesses { get; private set; } = Task.CompletedTask;

    /// <summary>Opens one row's detail, or closes it when it is the open one.</summary>
    [RelayCommand]
    private void ToggleDetails(ProjectListItem? item) => Selected = ReferenceEquals(Selected, item) ? null : item;

    private async Task LoadRuntimeAsync(ProjectId? projectId)
    {
        var generation = ++_runtimeGeneration;
        IReadOnlyList<ProjectRuntime> runtimes = [];

        try
        {
            runtimes = projectId is { } id ? await _setup.RuntimesAsync(id).ConfigureAwait(true) : [];
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "The runtime of {Project} could not be read", projectId?.Value);
        }

        if (generation != _runtimeGeneration)
        {
            return;
        }

        Runtimes.Clear();

        foreach (var runtime in runtimes)
        {
            Runtimes.Add(new ProjectRuntimeChoice(runtime, (choice, version) =>
            {
                if (Selected is { } project)
                {
                    ChangingRuntime = UseRuntimeAsync(project, choice, version);
                }
            }));
        }

        ShowParts(Selected);
    }

    /// <summary>The move to another version, while it runs.</summary>
    internal Task ChangingRuntime { get; private set; } = Task.CompletedTask;

    private async Task UseRuntimeAsync(ProjectListItem project, ProjectRuntimeChoice runtime, string version)
    {
        OperationResult<ProjectEnvironmentOutcome>? result = null;
        IsBusy = true;

        try
        {
            result = await _setup.UseRuntimeAsync(project.Id, runtime.PackageId, version).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "{Project} could not be moved to {Version}", project.Id.Value, version);
        }
        finally
        {
            IsBusy = false;
        }

        // Read again whatever happened, so that the list shows the version really in use.
        await LoadAsync(CancellationToken.None).ConfigureAwait(true);
        _subject = project.Id;

        if (result is { IsSuccess: true })
        {
            NoticeMessage = Strings.Format(nameof(Strings.Projects_RuntimeChanged), project.Name, runtime.Name, version);
        }
        else
        {
            StatusMessage = result is null ? Strings.Projects_AssignFailed : OperationText.Describe(result, Strings.Projects_AssignFailed);
        }
    }

    private async Task LoadProjectConfigurationAsync(ProjectId? projectId)
    {
        var generation = ++_configurationGeneration;

        ProjectConfigurationValues.Clear();
        NewProjectConfigKey = string.Empty;
        NewProjectConfigValue = string.Empty;

        if (projectId is not { } id)
        {
            return;
        }

        var read = await _projects.GetConfigurationAsync(id, CancellationToken.None).ConfigureAwait(true);

        if (generation != _configurationGeneration || !read.IsSuccess || read.Value is not { } configuration)
        {
            return;
        }

        foreach (var (key, value) in configuration.Values.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            ProjectConfigurationValues.Add(new ConfigurationValueItem(key, value));
        }

        // The collection itself carries no change notification a command can subscribe to,
        // so its two commands are told explicitly — the same reason Add and Remove below
        // tell them again after every mutation, rather than trusting a binding that would
        // otherwise go stale the moment this loop finishes.
        AddProjectConfigurationValueCommand.NotifyCanExecuteChanged();
    }

    private bool CanAddProjectConfigurationValue =>
        !string.IsNullOrWhiteSpace(NewProjectConfigKey)
        && ProjectConfigurationValues.All(v => v.Key != NewProjectConfigKey);

    [RelayCommand(CanExecute = nameof(CanAddProjectConfigurationValue))]
    private void AddProjectConfigurationValue()
    {
        ProjectConfigurationValues.Add(new ConfigurationValueItem(NewProjectConfigKey, NewProjectConfigValue));
        NewProjectConfigKey = string.Empty;
        NewProjectConfigValue = string.Empty;
        AddProjectConfigurationValueCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand]
    private void RemoveProjectConfigurationValue(ConfigurationValueItem? item)
    {
        if (item is not null)
        {
            ProjectConfigurationValues.Remove(item);
            AddProjectConfigurationValueCommand.NotifyCanExecuteChanged();
        }
    }

    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanActOnSelected))]
    private async Task SaveProjectConfigurationAsync(CancellationToken cancellationToken)
    {
        if (Selected is not { } project)
        {
            return;
        }

        IsBusy = true;
        About(project.Id);

        try
        {
            var request = new ConfigureProjectRequest
            {
                ProjectId = project.Id,
                Values = ProjectConfigurationValues.ToDictionary(
                    v => v.Key, v => v.Value, StringComparer.Ordinal),
            };

            var result = await _projects.ConfigureAsync(request, cancellationToken).ConfigureAwait(true);

            if (!result.IsSuccess)
            {
                StatusMessage = result.Problems.Count > 0
                    ? ProblemText.Describe(result.Problems[0])
                    : Strings.Projects_ConfigurationSaveFailed;
            }
        }
        catch (OperationCanceledException)
        {
            // The user stopped it.
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Configuration could not be saved for {Project}", project.Id.Value);
            StatusMessage = Strings.Projects_ConfigurationSaveFailed;
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void Browse()
    {
        var chosen = _dialogs.PickFolder(Strings.Projects_Browse_Title, NewProjectLocation);

        if (chosen is not null)
        {
            NewProjectLocation = chosen;
        }
    }

    /// <summary>
    /// Tries automatic identification whenever the location changes, per `04`: identify
    /// "using their standard project structure whenever possible", manual selection only
    /// when that cannot complete.
    /// </summary>
    /// <remarks>
    /// `IdentifyTypeAsync` always refuses in this build (CR-26 — no document names the
    /// identifying structure or fixes the catalog of types), so the outcome shown here is
    /// always the manual-selection message today. It is still asked rather than assumed:
    /// the day CR-26 is answered and a type comes back, this is the one place that needs to
    /// change, and nothing about the Type field itself has to.
    /// </remarks>
    partial void OnNewProjectLocationChanged(string value) => _ = IdentifyLocationAsync(value);

    private async Task IdentifyLocationAsync(string location)
    {
        var generation = ++_identificationGeneration;

        if (string.IsNullOrWhiteSpace(location))
        {
            IdentificationMessage = string.Empty;
            RecognitionMessage = string.Empty;
            return;
        }

        ProjectTypeIdentification result;

        try
        {
            result = await _projects.IdentifyTypeAsync(location).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Type identification failed for {Location}", location);
            return;
        }

        if (generation != _identificationGeneration)
        {
            // Superseded by a newer edit; that call's answer is the one that matters now.
            return;
        }

        Suggest(result);

        IdentificationMessage = result.Problems.Count > 0
            ? ProblemText.Describe(result.Problems[0])
            : result.RequiresManualSelection
                ? Strings.Projects_Identification_ManualRequired
                : string.Empty;
    }

    /// <summary>Fills in the name and the type from the folder, over nothing the user typed.</summary>
    private void Suggest(ProjectTypeIdentification result)
    {
        var isFolder = result.Type is not null || result.RequiresManualSelection;
        var name = isFolder ? FolderNameOf(result.Location) : string.Empty;
        var type = result.Type?.Value ?? string.Empty;

        if (NewProjectName == _suggestedName)
        {
            NewProjectName = name;
            _suggestedName = name;
        }

        if (NewProjectType == _suggestedType)
        {
            NewProjectType = type;
            _suggestedType = type;
        }

        RecognitionMessage = result.TypeName is { } known
            ? Strings.Format(nameof(Strings.Projects_Recognised), known)
            : string.Empty;
    }

    /// <summary>Says what a Project was given, or what to install so that it can be given one.</summary>
    private async Task ReportAsync(ProjectId id, string project, OperationResult<ProjectEnvironmentOutcome> setUp)
    {
        _subject = id;

        if (setUp.Value is not { } outcome)
        {
            // Registered all the same, and an Environment can still be assigned by hand.
            StatusMessage = OperationText.Describe(setUp, Strings.Projects_AssignFailed);
        }
        else if (outcome.Missing.Count > 0)
        {
            _fix = await _fixes.ForMissingAsync(outcome.Missing).ConfigureAwait(true);
            StatusMessage = Strings.Format(nameof(Strings.Projects_NeedsPackages), project, Alternatives(outcome.Missing));
        }
        else if (outcome.EnvironmentName is { } environment)
        {
            NoticeMessage = Strings.Format(nameof(Strings.Projects_ReadyToStart), project, environment);
        }
    }

    internal static string Alternatives(IReadOnlyList<IReadOnlyList<string>> missing) => string.Join(
        Strings.Projects_NeedsPackages_And,
        missing.Select(group => string.Join(Strings.Projects_NeedsPackages_Or, group)));

    private static string FolderNameOf(string location) =>
        location.TrimEnd('\\', '/').Split('\\', '/')[^1];

    /// <summary>Opens the form that adds a Project.</summary>
    [RelayCommand]
    private void ShowAdding()
    {
        CloseForms();
        Selected = null;
        IsAdding = true;
    }

    [RelayCommand]
    private Task ShowNewAsync()
    {
        // As it was left: what was typed, and why the last one could not be made.
        CloseForms(butNew: true);
        Selected = null;
        return ShowTheOneBeingMade() ? Task.CompletedTask : New.OpenCommand.ExecuteAsync(null);
    }

    [RelayCommand]
    private Task ShowImportAsync()
    {
        CloseForms();
        Selected = null;
        IsImportAside = false;
        return Import.OpenCommand.ExecuteAsync(null);
    }

    /// <summary>One form at a time. One that is at work stays, because its progress is in it.</summary>
    private void CloseForms(bool butNew = false)
    {
        CancelAdding();

        if (!butNew && New.CloseCommand.CanExecute(null))
        {
            New.CloseCommand.Execute(null);
        }

        if (Import.CloseCommand.CanExecute(null))
        {
            Import.CloseCommand.Execute(null);
        }
    }

    /// <summary>Puts a Project that was just made on the list, starts it and opens it in the browser.</summary>
    private async Task ShowNewAsync(NewProject made)
    {
        await LoadAsync(CancellationToken.None).ConfigureAwait(true);

        if (Projects.FirstOrDefault(row => row.Id == made.Project?.Id) is not { } row)
        {
            return;
        }

        // Not over something else the user went on with meanwhile.
        if (Mode is ProjectsMode.List)
        {
            Selected = row;
        }

        await StartAsync(row, CancellationToken.None).ConfigureAwait(true);

        // Read again, because starting reads the list again.
        if (Projects.FirstOrDefault(candidate => candidate.Id == row.Id) is { IsRunning: true, Address: { } address })
        {
            _dialogs.OpenPage(address);
        }
    }

    /// <summary>Closes it, and forgets what was filled in.</summary>
    [RelayCommand]
    private void CancelAdding()
    {
        ClearForm();
        About(null);
        IsAdding = false;
    }

    private void ClearForm()
    {
        NewProjectName = _suggestedName = string.Empty;
        NewProjectLocation = string.Empty;
        NewProjectType = _suggestedType = string.Empty;
    }

    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanRegister))]
    private async Task RegisterAsync(CancellationToken cancellationToken)
    {
        if (!ProjectType.TryCreate(NewProjectType, out var type))
        {
            return;
        }

        IsBusy = true;
        About(null);

        try
        {
            var request = new ProjectRegistrationRequest
            {
                Name = NewProjectName,
                Location = NewProjectLocation,
                Type = type.Value,
            };

            var result = await _projects.RegisterAsync(request, cancellationToken).ConfigureAwait(true);

            if (!result.IsSuccess)
            {
                StatusMessage = result.Problems.Count > 0
                    ? ProblemText.Describe(result.Problems[0])
                    : Strings.Projects_RegisterFailed;

                return;
            }

            ClearForm();
            IsAdding = false;

            var project = result.Value!;

            // One that says what it runs on is not given something else first.
            if (await _blueprints.ReadAsync(project.Location, cancellationToken).ConfigureAwait(true) is { Packages.Count: > 0 } described)
            {
                await LoadAsync(cancellationToken).ConfigureAwait(true);

                Selected = Projects.FirstOrDefault(p => p.Id == project.Id);
                _subject = project.Id;
                NoticeMessage = Strings.Format(nameof(Strings.Projects_Blueprint_Found), Listing(described));
                return;
            }

            var setUp = await _setup.SetUpAsync(project.Id, cancellationToken).ConfigureAwait(true);

            await LoadAsync(cancellationToken).ConfigureAwait(true);

            Selected = Projects.FirstOrDefault(p => p.Id == project.Id);
            await ReportAsync(project.Id, project.Name, setUp).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            // The user stopped it.
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "A project could not be registered");
            StatusMessage = Strings.Projects_RegisterFailed;
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanAssign))]
    private async Task AssignEnvironmentAsync(CancellationToken cancellationToken)
    {
        if (Selected is not { } project || SelectedEnvironmentToAssign is not { } environment)
        {
            return;
        }

        IsBusy = true;
        About(project.Id);

        try
        {
            var result = await _projects
                .AssignEnvironmentAsync(project.Id, environment.Id, cancellationToken)
                .ConfigureAwait(true);

            if (!result.IsSuccess)
            {
                StatusMessage = result.Problems.Count > 0
                    ? ProblemText.Describe(result.Problems[0])
                    : Strings.Projects_AssignFailed;

                return;
            }

            project.ApplyAssignedEnvironment(environment.Id, environment.Name);
            _supplies = (await _environments.ListAsync(cancellationToken).ConfigureAwait(true)).ToDictionary(known => known.Id, known => known.Supplies);
            project.Address = (await _sites.AddressesAsync(cancellationToken).ConfigureAwait(true))
                .GetValueOrDefault(project.Id);
            project.ForgetVerification();
            OpenSiteCommand.NotifyCanExecuteChanged();
            OnPropertyChanged(nameof(OffersEnvironment));
            await LoadRuntimeAsync(project.Id).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            // The user stopped it.
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "An environment could not be assigned to {Project}", project.Id.Value);
            StatusMessage = Strings.Projects_AssignFailed;
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanActOnSelected))]
    private async Task VerifyAsync(CancellationToken cancellationToken)
    {
        if (Selected is not { } project)
        {
            return;
        }

        IsBusy = true;
        About(project.Id);

        try
        {
            var result = await _projects.VerifyRequirementsAsync(project.Id, cancellationToken)
                .ConfigureAwait(true);

            if (result.IsSuccess && result.Value is not null)
            {
                project.ApplyVerification(result.Value);
            }
            else
            {
                StatusMessage = result.Problems.Count > 0
                    ? ProblemText.Describe(result.Problems[0])
                    : Strings.Projects_VerifyFailed;
            }
        }
        catch (OperationCanceledException)
        {
            // The user stopped it.
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Requirements could not be verified for {Project}", project.Id.Value);
            StatusMessage = Strings.Projects_VerifyFailed;
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Starts everything the Project's Environment supplies (T-308; `04`).</summary>
    /// <remarks>
    /// Every service it starts is recorded as this Project's, which is what CR-4 needs in order
    /// to stop later only what this application started. The screen does not supply that fact
    /// and could not — it comes from the Project Manager, which is the only party that knows
    /// which Project asked.
    /// </remarks>
    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanActOn))]
    private async Task StartAsync(ProjectListItem? item, CancellationToken cancellationToken)
    {
        // A Project registered before its web server was installed, or before this existed.
        if ((item ?? Selected) is { HasAssignedEnvironment: false } project)
        {
            OperationResult<ProjectEnvironmentOutcome> setUp;
            IsBusy = true;
            About(project.Id);

            try
            {
                using (project.Showing(Strings.Services_Starting))
                {
                    setUp = await _setup.SetUpAsync(project.Id, cancellationToken).ConfigureAwait(true);
                }
            }
            catch (OperationCanceledException)
            {
                return;
            }
            finally
            {
                IsBusy = false;
            }

            if (setUp.Value is { Missing.Count: > 0 })
            {
                await ReportAsync(project.Id, project.Name, setUp).ConfigureAwait(true);
                return;
            }
        }

        // Before it starts, so that its address is right from the first moment. Without the permission
        // it starts all the same, at the address that needs none.
        var named = await _names.EnsureAsync(cancellationToken).ConfigureAwait(true);

        await ControlAsync(
            item,
            Strings.Services_Starting,
            (id, token) => _projects.StartAsync(id, token),
            Strings.Projects_StartFailed,
            cancellationToken).ConfigureAwait(true);

        if (!named.IsSuccess && StatusMessage.Length == 0 && (item ?? Selected) is { } started)
        {
            _subject = started.Id;
            NoticeMessage = Strings.Format(nameof(Strings.Projects_ShortNameMissing), started.Name);
        }
    }

    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanActOn))]
    private Task StopAsync(ProjectListItem? item, CancellationToken cancellationToken) =>
        ControlAsync(
            item,
            Strings.Services_Stopping,
            async (id, token) =>
            {
                var stopped = await _projects.StopAsync(id, token).ConfigureAwait(true);

                // An address that leads to nothing looks broken to whoever was given it.
                await _sharing.StopAsync(id, CancellationToken.None).ConfigureAwait(true);
                return stopped;
            },
            Strings.Projects_StopFailed,
            cancellationToken);

    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanActOn))]
    private Task RestartAsync(ProjectListItem? item, CancellationToken cancellationToken) =>
        ControlAsync(
            item,
            Strings.Services_Restarting,
            (id, token) => _projects.RestartAsync(id, token),
            Strings.Projects_RestartFailed,
            cancellationToken);

    private static string Listing(ProjectBlueprint blueprint) =>
        string.Join(", ", blueprint.Packages.Select(package => $"{package.PackageId.Value} {package.Version}"));

    /// <summary>Writes what the Project runs on into its folder (CR-69).</summary>
    [RelayCommand(CanExecute = nameof(CanActOn))]
    private async Task SaveBlueprintAsync(ProjectListItem? item)
    {
        if ((item ?? Selected) is not { } project)
        {
            return;
        }

        About(project.Id);
        var written = await _blueprints.WriteAsync(project.Id).ConfigureAwait(true);

        if (written.IsSuccess)
        {
            project.CanBuild = false;
            NoticeMessage = Strings.Projects_Blueprint_Saved;
        }
        else
        {
            StatusMessage = OperationText.Describe(written, Strings.Projects_Blueprint_SaveFailed);
        }
    }

    private bool CanShare(ProjectListItem? item) => CanActOn(item) && (item ?? Selected) is { IsShared: false };

    private bool CanStopSharing(ProjectListItem? item) => IsIdle && (item ?? Selected) is { IsShared: true };

    /// <summary>
    /// Gives the site a public address. Asked every time: it is the one thing here that lets somebody
    /// else in.
    /// </summary>
    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanShare))]
    private async Task ShareAsync(ProjectListItem? item, CancellationToken cancellationToken)
    {
        if ((item ?? Selected) is not { } project)
        {
            return;
        }

        var message = Strings.Projects_Share_Confirm_Message;

        if (!await _sharing.IsReadyAsync(cancellationToken).ConfigureAwait(true))
        {
            message += Strings.Projects_Share_Confirm_Download;
        }

        if (!_dialogs.Confirm(Strings.Format(nameof(Strings.Projects_Share_Confirm_Title), project.Name), message))
        {
            return;
        }

        OperationResult<Uri>? result = null;
        IsBusy = true;
        About(project.Id);
        project.IsSharing = true;

        try
        {
            using var showing = project.Showing(Strings.Projects_Share_Opening);
            result = await _sharing
                .ShareAsync(project.Id, new Progress<InstallProgress>(progress => project.Status = Fixes.Describe(progress)), cancellationToken)
                .ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "{Project} could not be shared", project.Id.Value);
        }
        finally
        {
            project.IsSharing = false;
            IsBusy = false;
        }

        // Sharing starts a Project that was stopped.
        await LoadAsync(CancellationToken.None).ConfigureAwait(true);

        if (result is not { IsSuccess: true } && result is not { IsCancelled: true } && !cancellationToken.IsCancellationRequested)
        {
            _subject = project.Id;
            StatusMessage = result is null ? Strings.Projects_Share_Failed : OperationText.Describe(result, Strings.Projects_Share_Failed);
        }
    }

    [RelayCommand(CanExecute = nameof(CanStopSharing))]
    private async Task StopSharingAsync(ProjectListItem? item)
    {
        if ((item ?? Selected) is not { } project)
        {
            return;
        }

        IsBusy = true;
        About(project.Id);

        try
        {
            await _sharing.StopAsync(project.Id).ConfigureAwait(true);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void CopySharedAddress(ProjectListItem? item)
    {
        if (item is { IsShared: true })
        {
            _dialogs.Copy(item.SharedText);
        }
    }

    [RelayCommand]
    private void OpenSharedAddress(ProjectListItem? item)
    {
        if (item?.SharedAddress is { } address)
        {
            _dialogs.OpenPage(address);
        }
    }

    /// <summary>While the page is on the screen: a connection can end by itself.</summary>
    public void Attach()
    {
        _screen = SynchronizationContext.Current;
        _sharing.Changed += OnSharingChanged;
        _live.Changed += OnJobsChanged;
        ShowShared();
        OnJobsChanged(this, EventArgs.Empty);
    }

    public void Detach()
    {
        _sharing.Changed -= OnSharingChanged;
        _live.Changed -= OnJobsChanged;
    }

    private void OnSharingChanged(object? sender, EventArgs e)
    {
        if (_screen is { } screen)
        {
            screen.Post(_ => ShowShared(), null);
        }
        else
        {
            ShowShared();
        }
    }

    private void ShowShared()
    {
        var shared = _sharing.Shared;

        foreach (var project in Projects)
        {
            var address = shared.GetValueOrDefault(project.Id);

            if (project.IsShared && address is null && IsIdle)
            {
                // Nobody asked for this end.
                _subject = project.Id;
                StatusMessage = Strings.Format(nameof(Strings.Projects_Share_Ended), project.Name);
            }

            project.SharedAddress = address;
        }

        ShareCommand.NotifyCanExecuteChanged();
        StopSharingCommand.NotifyCanExecuteChanged();
    }

    private bool CanBuildFrom(ProjectListItem? item) => CanActOn(item) && item is { CanBuild: true };

    /// <summary>Makes the environment its file describes, and starts it (CR-69).</summary>
    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanBuildFrom))]
    private async Task BuildAsync(ProjectListItem? project, CancellationToken cancellationToken)
    {
        if (project is null ||
            await _blueprints.ReadAsync(project.Location, cancellationToken).ConfigureAwait(true) is not { } described ||
            !_dialogs.Confirm(
                Strings.Format(nameof(Strings.Projects_Blueprint_Confirm_Title), project.Name),
                Strings.Format(nameof(Strings.Projects_Blueprint_Confirm_Message), Listing(described))))
        {
            return;
        }

        OperationResult<BlueprintOutcome>? result = null;
        IsBusy = true;
        About(project.Id);
        project.IsBuilding = true;

        try
        {
            using var showing = project.Showing(Strings.NewProject_Stage_Preparing);
            result = await _blueprints
                .BuildAsync(project.Id, new Progress<BlueprintProgress>(progress => ShowBuilding(project, progress)), cancellationToken)
                .ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            // What is installed stays, and pressing again goes on from there.
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "{Project} could not be set up from its file", project.Id.Value);
        }
        finally
        {
            project.IsBuilding = false;
            IsBusy = false;
        }

        if (result is { IsCancelled: true } || cancellationToken.IsCancellationRequested)
        {
            await LoadAsync(CancellationToken.None).ConfigureAwait(true);
            return;
        }

        if (result?.Value is not { } outcome)
        {
            await LoadAsync(CancellationToken.None).ConfigureAwait(true);
            _subject = project.Id;
            StatusMessage = result is null ? Strings.Projects_Blueprint_Failed : OperationText.Describe(result, Strings.Projects_Blueprint_Failed);
            return;
        }

        await StartAsync(project, cancellationToken).ConfigureAwait(true);

        if (StatusMessage.Length == 0)
        {
            _subject = project.Id;
            NoticeMessage = string.Join(' ', outcome.Replaced
                .Select(entry => Strings.Format(nameof(Strings.Projects_Blueprint_Replaced), entry.Name, entry.Wanted, entry.Used))
                .Prepend(Strings.Format(nameof(Strings.Projects_Blueprint_Done), project.Name, outcome.EnvironmentName)));
        }
    }

    private static void ShowBuilding(ProjectListItem project, BlueprintProgress progress)
    {
        // Reports arrive through a queue, and the last ones after the work is over. How far it is, is said by
        // the job as soon as that is seen.
        if (project is { IsBuilding: true, IsMaking: false })
        {
            project.Status = progress switch
            {
                { Install: { } install } => Fixes.Describe(install),
                { Stage: BlueprintStage.Files } => Strings.NewProject_Stage_Files,
                { Stage: BlueprintStage.Database } => Strings.NewProject_Stage_Database,
                _ => Strings.NewProject_Stage_Finishing,
            };
        }
    }

    // Whether there is a fix is not asked: without one the button is not shown, and a fix that is found while
    // or after something else was done would leave its button grey, because nothing asks again (CR-68).
    private bool CanFix(object? target) => IsIdle && target is not null;

    /// <summary>Does what the button beside a failure says, and then what failed before (CR-68).</summary>
    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanFix))]
    private async Task FixAsync(object? target, CancellationToken cancellationToken)
    {
        switch (target)
        {
            case NewProjectViewModel form:
                await form.FixAsync(cancellationToken).ConfigureAwait(true);
                return;

            case ImportViewModel form:
                await form.FixAsync(cancellationToken).ConfigureAwait(true);
                return;

            case ProjectListItem { Fix: { } fix } row:
                string? reason;
                IsBusy = true;
                About(row.Id);

                try
                {
                    using var showing = row.Showing(fix.Doing);
                    reason = await _fixes.ApplyAsync(fix, activity => row.Status = activity, cancellationToken).ConfigureAwait(true);
                }
                finally
                {
                    IsBusy = false;
                }

                if (reason is null)
                {
                    await StartAsync(row, cancellationToken).ConfigureAwait(true);
                }
                else
                {
                    _subject = row.Id;
                    _fix = fix;
                    StatusMessage = reason;
                }

                return;
        }
    }

    /// <summary>Runs one Project control and re-reads the list from the modules.</summary>
    /// <remarks>
    /// The three differ only in which member they call. The reload afterwards is what makes the
    /// row's Running or Stopped true rather than assumed — and it runs after a refusal as well,
    /// because a refusal is exactly when the user needs to see where the Project actually
    /// stands.
    /// </remarks>
    private static bool IsWorthSaying(Problem problem) => problem.Code
        is ProblemCodes.SitesNotIncluded or ProblemCodes.SiteFolderUnusable or ProblemCodes.SiteRuntimeUnknown
        or ProblemCodes.SitesSecurePortInUse or ProblemCodes.LocalHttpsFailed or ProblemCodes.SiteAppNotServed
        or ProblemCodes.ProjectProcessFailed or ProblemCodes.ServicePortInUse;

    private bool CanOpenSite(ProjectListItem? item) => IsIdle && (item ?? Selected) is { HasAddress: true, IsReady: true };

    [RelayCommand(CanExecute = nameof(CanOpenSite))]
    private void OpenSite(ProjectListItem? item)
    {
        if ((item ?? Selected)?.Address is { } address)
        {
            _dialogs.OpenPage(address);
        }
    }

    /// <summary>Opens a terminal in the Project's folder, with the Project's own tools (CR-58).</summary>
    [RelayCommand(CanExecute = nameof(CanActOn))]
    private async Task OpenTerminalAsync(ProjectListItem? item)
    {
        if ((item ?? Selected) is not { } project)
        {
            return;
        }

        About(project.Id);

        var tools = await _tools.ForAsync(project.Id).ConfigureAwait(true);

        if (tools.Value is not { } toolset)
        {
            StatusMessage = OperationText.Describe(tools, Strings.Projects_TerminalFailed);
        }
        else if (!_terminal.Open(toolset))
        {
            StatusMessage = Strings.Projects_TerminalFailed;
        }
    }

    [RelayCommand]
    private void OpenProjectFolder(ProjectListItem? item)
    {
        if ((item ?? Selected) is not { } project)
        {
            return;
        }

        About(project.Id);

        if (!_dialogs.OpenFolder(project.Location))
        {
            StatusMessage = Strings.Format(nameof(Strings.Common_FolderMissing), project.Location);
        }
    }

    private async Task ControlAsync(
        ProjectListItem? item,
        string activity,
        Func<ProjectId, CancellationToken, Task<OperationResult>> control,
        string fallback,
        CancellationToken cancellationToken)
    {
        if ((item ?? Selected) is not { } project)
        {
            return;
        }

        IsBusy = true;
        About(project.Id);

        try
        {
            OperationResult result;

            using (project.Showing(activity))
            {
                result = await control(project.Id, cancellationToken).ConfigureAwait(true);
            }

            _failedProcess = result.Problems.FirstOrDefault(problem => problem.Code == ProblemCodes.ProjectProcessFailed)?.Component ?? string.Empty;

            if (!result.IsSuccess || result.Problems.Any(IsWorthSaying))
            {
                _fix = await _fixes.ForAsync(result.Problems, new ProblemContext { Project = project.Id }).ConfigureAwait(true);
            }

            if (!result.IsSuccess)
            {
                StatusMessage = OperationText.Describe(result, fallback);
            }
            else if (result.Problems.FirstOrDefault(IsWorthSaying) is { } site)
            {
                // Its servers started, and a Project still will not answer or not all of it runs. Said
                // here, because the browser would only show an empty or a wrong page.
                StatusMessage = site.Code is ProblemCodes.SiteFolderUnusable or ProblemCodes.SiteRuntimeUnknown
                    ? $"{site.Component}: {ProblemText.Describe(site)}"
                    : ProblemText.Describe(site);
            }
            else if (result.Problems.FirstOrDefault(problem => problem.Code == ProblemCodes.ProjectServicesKept) is { } kept)
            {
                NoticeMessage = ProblemText.Describe(kept);
            }
        }
        catch (OperationCanceledException)
        {
            // The user stopped it. Whatever had already started is still running; the reload
            // below is what says which.
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "A project control did not complete for {Project}", project.Id.Value);
            StatusMessage = fallback;
        }
        finally
        {
            IsBusy = false;
        }

        var message = StatusMessage;
        var notice = NoticeMessage;
        var fix = _fix;
        var failed = _failedProcess;

        await LoadAsync(CancellationToken.None).ConfigureAwait(true);

        // LoadAsync clears the message before it reads. Put back what the control reported, or
        // a refusal would vanish in the refresh that was meant to explain it — but only when it
        // reported something. Restoring an empty message after a successful control would erase
        // the reason the reload itself failed, and leave the user reading a stale list that
        // looks freshly confirmed.
        if (message.Length > 0)
        {
            _subject = project.Id;
            _fix = fix;
            _failedProcess = failed;
            StatusMessage = message;
        }
        else if (notice.Length > 0 && StatusMessage.Length == 0)
        {
            _subject = project.Id;
            NoticeMessage = notice;
        }
    }

    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanActOnSelected))]
    private async Task RemoveAsync(CancellationToken cancellationToken)
    {
        if (Selected is not { } project)
        {
            return;
        }

        IsBusy = true;
        About(project.Id);

        try
        {
            var report = await _projects
                .RemoveAsync(
                    new RemoveProjectRequest
                    {
                        ProjectId = project.Id,
                        AsksUser = true,

                        // Its row goes, and with it the only button that ends this.
                        EndFirst = token => _sharing.StopAsync(project.Id, token),
                    },
                    cancellationToken)
                .ConfigureAwait(true);

            if (report.Result.IsCancelled)
            {
                // A declined approval. The registration and every file are exactly as they
                // were; nothing to report.
                return;
            }

            // Read again whatever came of it: one that could not be removed was stopped all the same.
            await LoadAsync(CancellationToken.None).ConfigureAwait(true);

            if (!report.Result.IsSuccess)
            {
                _subject = project.Id;
                StatusMessage = report.Result.Problems.Count > 0
                    ? ProblemText.Describe(report.Result.Problems[0])
                    : Strings.Projects_RemoveFailed;
            }
        }
        catch (OperationCanceledException)
        {
            // The user stopped it.
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Project {Project} could not be removed", project.Id.Value);
            StatusMessage = Strings.Projects_RemoveFailed;
        }
        finally
        {
            IsBusy = false;
        }
    }
}

/// <summary>An Environment a Project may be assigned to.</summary>
public sealed record EnvironmentOption(EnvironmentId Id, string Name);

/// <summary>One configuration value, staged for editing. Shared with the Packages screen.</summary>
public sealed record ConfigurationValueItem(string Key, string Value);
