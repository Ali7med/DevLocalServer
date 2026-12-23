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
/// <b>File deletion is never confirmed here.</b> Removing a Project with
/// <c>DeleteProjectFiles</c> set routes through the Project removal workflow, which asks
/// the approval contract itself — the same separation the Packages screen keeps
/// (`14` §7.1).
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
    private readonly ILogger<ProjectsViewModel> _log;

    public ProjectsViewModel(
        IProjectOperations projects,
        IEnvironmentOperations environments,
        IProjectSites sites,
        IProjectEnvironmentSetup setup,
        IProjectTools tools,
        ITerminalService terminal,
        IDialogService dialogs,
        ILogger<ProjectsViewModel> log)
    {
        _projects = projects;
        _environments = environments;
        _sites = sites;
        _setup = setup;
        _tools = tools;
        _terminal = terminal;
        _dialogs = dialogs;
        _log = log;

        Title = Strings.Projects_Title;
        Description = Strings.Projects_Description;
    }

    public string Title { get; }

    public string Description { get; }

    public ObservableCollection<ProjectListItem> Projects { get; } = [];

    public ObservableCollection<EnvironmentOption> AvailableEnvironments { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    [NotifyCanExecuteChangedFor(nameof(LoadCommand))]
    [NotifyCanExecuteChangedFor(nameof(RegisterCommand))]
    [NotifyCanExecuteChangedFor(nameof(ImportCommand))]
    [NotifyCanExecuteChangedFor(nameof(RemoveCommand))]
    [NotifyCanExecuteChangedFor(nameof(AssignEnvironmentCommand))]
    [NotifyCanExecuteChangedFor(nameof(VerifyCommand))]
    [NotifyCanExecuteChangedFor(nameof(SaveProjectConfigurationCommand))]
    [NotifyCanExecuteChangedFor(nameof(StartCommand))]
    [NotifyCanExecuteChangedFor(nameof(StopCommand))]
    [NotifyCanExecuteChangedFor(nameof(RestartCommand))]
    [NotifyCanExecuteChangedFor(nameof(OpenSiteCommand))]
    [NotifyCanExecuteChangedFor(nameof(OpenTerminalCommand))]
    private bool isLoading;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    [NotifyCanExecuteChangedFor(nameof(LoadCommand))]
    [NotifyCanExecuteChangedFor(nameof(RegisterCommand))]
    [NotifyCanExecuteChangedFor(nameof(ImportCommand))]
    [NotifyCanExecuteChangedFor(nameof(RemoveCommand))]
    [NotifyCanExecuteChangedFor(nameof(AssignEnvironmentCommand))]
    [NotifyCanExecuteChangedFor(nameof(VerifyCommand))]
    [NotifyCanExecuteChangedFor(nameof(SaveProjectConfigurationCommand))]
    [NotifyCanExecuteChangedFor(nameof(StartCommand))]
    [NotifyCanExecuteChangedFor(nameof(StopCommand))]
    [NotifyCanExecuteChangedFor(nameof(RestartCommand))]
    [NotifyCanExecuteChangedFor(nameof(OpenSiteCommand))]
    [NotifyCanExecuteChangedFor(nameof(OpenTerminalCommand))]
    private bool isBusy;

    [ObservableProperty]
    private bool hasLoaded;

    [ObservableProperty]
    private bool isEmpty;

    [ObservableProperty]
    private string statusMessage = string.Empty;

    /// <summary>What went well and is worth knowing, apart from <see cref="StatusMessage"/>'s problems.</summary>
    [ObservableProperty]
    private string noticeMessage = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RemoveCommand))]
    [NotifyCanExecuteChangedFor(nameof(AssignEnvironmentCommand))]
    [NotifyCanExecuteChangedFor(nameof(VerifyCommand))]
    [NotifyCanExecuteChangedFor(nameof(SaveProjectConfigurationCommand))]
    [NotifyCanExecuteChangedFor(nameof(StartCommand))]
    [NotifyCanExecuteChangedFor(nameof(StopCommand))]
    [NotifyCanExecuteChangedFor(nameof(RestartCommand))]
    [NotifyCanExecuteChangedFor(nameof(OpenSiteCommand))]
    [NotifyCanExecuteChangedFor(nameof(OpenTerminalCommand))]
    private ProjectListItem? selected;

    /// <summary>The selected Project's configuration values (T-305; `05`).</summary>
    public ObservableCollection<ConfigurationValueItem> ProjectConfigurationValues { get; } = [];

    /// <summary>The installed versions the selected Project's code could run on (CR-60).</summary>
    public ObservableCollection<string> RuntimeVersions { get; } = [];

    /// <summary>What those are versions of, or empty when the Project runs no code.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRuntime))]
    private string runtimeName = string.Empty;

    public bool HasRuntime => RuntimeName.Length > 0;

    /// <summary>The version in use. Choosing another moves the Project to it.</summary>
    [ObservableProperty]
    private string? runtimeVersion;

    private int _runtimeGeneration;

    /// <summary>What the Project is on, so that filling the list in is not mistaken for a choice.</summary>
    private string? _currentRuntimeVersion;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddProjectConfigurationValueCommand))]
    private string newProjectConfigKey = string.Empty;

    [ObservableProperty]
    private string newProjectConfigValue = string.Empty;

    private int _configurationGeneration;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RegisterCommand))]
    [NotifyCanExecuteChangedFor(nameof(ImportCommand))]
    private string newProjectName = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RegisterCommand))]
    [NotifyCanExecuteChangedFor(nameof(ImportCommand))]
    private string newProjectLocation = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RegisterCommand))]
    [NotifyCanExecuteChangedFor(nameof(ImportCommand))]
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
    private EnvironmentOption? selectedEnvironmentToAssign;

    /// <summary>Whether removal should also delete the Project's own files.</summary>
    [ObservableProperty]
    private bool deleteFilesOnRemove;

    public bool IsIdle => !IsLoading && !IsBusy;

    private bool CanRegisterOrImport =>
        IsIdle
        && !string.IsNullOrWhiteSpace(NewProjectName)
        && !string.IsNullOrWhiteSpace(NewProjectLocation)
        && ProjectType.TryCreate(NewProjectType, out _);

    private bool CanActOnSelected => IsIdle && Selected is not null;

    private bool CanAssign => CanActOnSelected && SelectedEnvironmentToAssign is not null;

    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(IsIdle))]
    private async Task LoadAsync(CancellationToken cancellationToken)
    {
        IsLoading = true;
        StatusMessage = string.Empty;
        NoticeMessage = string.Empty;

        try
        {
            var environments = await _environments.ListAsync(cancellationToken).ConfigureAwait(true);
            var environmentNames = environments.ToDictionary(e => e.Id, e => e.Name);

            AvailableEnvironments.Clear();

            foreach (var environment in environments.OrderBy(e => e.Name, StringComparer.Ordinal))
            {
                AvailableEnvironments.Add(new EnvironmentOption(environment.Id, environment.Name));
            }

            var projects = await _projects.ListAsync(cancellationToken).ConfigureAwait(true);
            var addresses = await _sites.AddressesAsync(cancellationToken).ConfigureAwait(true);
            var selectedId = Selected?.Id;

            Projects.Clear();

            foreach (var project in projects)
            {
                var item = new ProjectListItem(project) { Address = addresses.GetValueOrDefault(project.Id) };

                var status = await _projects.StatusAsync(project.Id, cancellationToken).ConfigureAwait(true);

                if (status.IsSuccess && status.Value is not null)
                {
                    item.ApplyStatus(status.Value);
                }

                var assigned = await _projects.AssignedEnvironmentAsync(project.Id, cancellationToken)
                    .ConfigureAwait(true);

                item.ApplyAssignedEnvironment(
                    assigned is { IsSuccess: true, Value: { } environmentId }
                        && environmentNames.TryGetValue(environmentId, out var name)
                        ? name
                        : null);

                Projects.Add(item);
            }

            Selected = Projects.FirstOrDefault(p => p.Id == selectedId) ?? Projects.FirstOrDefault();
            IsEmpty = Projects.Count == 0;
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

    /// <summary>Reloads the selected Project's configuration values (T-305).</summary>
    /// <remarks>
    /// Loaded on demand rather than with the list — `05` gives Project Configuration no
    /// fixed keys, so nothing about it is needed until a Project is actually open, the same
    /// reasoning <see cref="IProjectOperations.GetConfigurationAsync"/> itself documents.
    /// </remarks>
    partial void OnSelectedChanged(ProjectListItem? value)
    {
        _ = LoadProjectConfigurationAsync(value?.Id);
        _ = LoadRuntimeAsync(value?.Id);
    }

    private async Task LoadRuntimeAsync(ProjectId? projectId)
    {
        var generation = ++_runtimeGeneration;
        ProjectRuntime? runtime = null;

        try
        {
            runtime = projectId is { } id ? await _setup.RuntimeAsync(id).ConfigureAwait(true) : null;
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "The runtime of {Project} could not be read", projectId?.Value);
        }

        if (generation != _runtimeGeneration)
        {
            return;
        }

        _currentRuntimeVersion = null;
        RuntimeVersions.Clear();

        foreach (var version in runtime?.Installed ?? [])
        {
            RuntimeVersions.Add(version);
        }

        _currentRuntimeVersion = runtime?.Version;
        RuntimeVersion = _currentRuntimeVersion;
        RuntimeName = runtime?.Name ?? string.Empty;
    }

    partial void OnRuntimeVersionChanged(string? value)
    {
        if (value is not null && _currentRuntimeVersion is not null && value != _currentRuntimeVersion && Selected is { } project)
        {
            _ = UseRuntimeAsync(project, value);
        }
    }

    private async Task UseRuntimeAsync(ProjectListItem project, string version)
    {
        var name = RuntimeName;
        OperationResult<ProjectEnvironmentOutcome>? result = null;
        IsBusy = true;

        try
        {
            result = await _setup.UseRuntimeAsync(project.Id, version).ConfigureAwait(true);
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

        if (result is { IsSuccess: true })
        {
            NoticeMessage = Strings.Format(nameof(Strings.Projects_RuntimeChanged), project.Name, name, version);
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
        StatusMessage = string.Empty;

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
    private void Report(string project, OperationResult<ProjectEnvironmentOutcome> setUp)
    {
        if (setUp.Value is not { } outcome)
        {
            // Registered all the same, and an Environment can still be assigned by hand.
            StatusMessage = OperationText.Describe(setUp, Strings.Projects_AssignFailed);
        }
        else if (outcome.Missing.Count > 0)
        {
            StatusMessage = Strings.Format(nameof(Strings.Projects_NeedsPackages), project, Alternatives(outcome.Missing));
        }
        else if (outcome.EnvironmentName is { } environment)
        {
            NoticeMessage = Strings.Format(nameof(Strings.Projects_ReadyToStart), project, environment);
        }
    }

    private static string Alternatives(IReadOnlyList<IReadOnlyList<string>> missing) => string.Join(
        Strings.Projects_NeedsPackages_And,
        missing.Select(group => string.Join(Strings.Projects_NeedsPackages_Or, group)));

    private static string FolderNameOf(string location) =>
        location.TrimEnd('\\', '/').Split('\\', '/')[^1];

    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanRegisterOrImport))]
    private Task RegisterAsync(CancellationToken cancellationToken) =>
        AddProjectAsync(_projects.RegisterAsync, cancellationToken);

    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanRegisterOrImport))]
    private Task ImportAsync(CancellationToken cancellationToken) =>
        AddProjectAsync(_projects.ImportAsync, cancellationToken);

    private async Task AddProjectAsync(
        Func<ProjectRegistrationRequest, CancellationToken, Task<OperationResult<Project>>> operation,
        CancellationToken cancellationToken)
    {
        if (!ProjectType.TryCreate(NewProjectType, out var type))
        {
            return;
        }

        IsBusy = true;
        StatusMessage = string.Empty;

        try
        {
            var request = new ProjectRegistrationRequest
            {
                Name = NewProjectName,
                Location = NewProjectLocation,
                Type = type.Value,
            };

            var result = await operation(request, cancellationToken).ConfigureAwait(true);

            if (!result.IsSuccess)
            {
                StatusMessage = result.Problems.Count > 0
                    ? ProblemText.Describe(result.Problems[0])
                    : Strings.Projects_RegisterFailed;

                return;
            }

            NewProjectName = _suggestedName = string.Empty;
            NewProjectLocation = string.Empty;
            NewProjectType = _suggestedType = string.Empty;

            var project = result.Value!;
            var setUp = await _setup.SetUpAsync(project.Id, cancellationToken).ConfigureAwait(true);

            await LoadAsync(cancellationToken).ConfigureAwait(true);

            Selected = Projects.FirstOrDefault(p => p.Id == project.Id);
            Report(project.Name, setUp);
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
        StatusMessage = string.Empty;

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

            project.ApplyAssignedEnvironment(environment.Name);
            project.Address = (await _sites.AddressesAsync(cancellationToken).ConfigureAwait(true))
                .GetValueOrDefault(project.Id);
            OpenSiteCommand.NotifyCanExecuteChanged();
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
        StatusMessage = string.Empty;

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
    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanActOnSelected))]
    private async Task StartAsync(CancellationToken cancellationToken)
    {
        // A Project registered before its web server was installed, or before this existed.
        if (Selected is { HasAssignedEnvironment: false } project)
        {
            OperationResult<ProjectEnvironmentOutcome> setUp;
            IsBusy = true;

            try
            {
                setUp = await _setup.SetUpAsync(project.Id, cancellationToken).ConfigureAwait(true);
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
                Report(project.Name, setUp);
                return;
            }
        }

        await ControlAsync(
            (id, token) => _projects.StartAsync(id, token),
            Strings.Projects_StartFailed,
            cancellationToken).ConfigureAwait(true);
    }

    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanActOnSelected))]
    private Task StopAsync(CancellationToken cancellationToken) =>
        ControlAsync(
            (id, token) => _projects.StopAsync(id, token),
            Strings.Projects_StopFailed,
            cancellationToken);

    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanActOnSelected))]
    private Task RestartAsync(CancellationToken cancellationToken) =>
        ControlAsync(
            (id, token) => _projects.RestartAsync(id, token),
            Strings.Projects_RestartFailed,
            cancellationToken);

    /// <summary>Runs one Project control and re-reads the list from the modules.</summary>
    /// <remarks>
    /// The three differ only in which member they call. The reload afterwards is what makes the
    /// row's Running or Stopped true rather than assumed — and it runs after a refusal as well,
    /// because a refusal is exactly when the user needs to see where the Project actually
    /// stands.
    /// </remarks>
    private static bool IsAboutSites(Problem problem) => problem.Code
        is ProblemCodes.SitesNotIncluded or ProblemCodes.SiteFolderUnusable or ProblemCodes.SiteRuntimeUnknown
        or ProblemCodes.SitesSecurePortInUse or ProblemCodes.LocalHttpsFailed;

    private bool CanOpenSite => IsIdle && Selected is { HasAddress: true };

    [RelayCommand(CanExecute = nameof(CanOpenSite))]
    private void OpenSite()
    {
        if (Selected?.Address is { } address)
        {
            _dialogs.OpenPage(address);
        }
    }

    /// <summary>Opens a terminal in the Project's folder, with the Project's own tools (CR-58).</summary>
    [RelayCommand(CanExecute = nameof(CanActOnSelected))]
    private async Task OpenTerminalAsync()
    {
        if (Selected is not { } project)
        {
            return;
        }

        StatusMessage = string.Empty;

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

    private async Task ControlAsync(
        Func<ProjectId, CancellationToken, Task<OperationResult>> control,
        string fallback,
        CancellationToken cancellationToken)
    {
        if (Selected is not { } project)
        {
            return;
        }

        IsBusy = true;
        StatusMessage = string.Empty;

        try
        {
            var result = await control(project.Id, cancellationToken).ConfigureAwait(true);

            if (!result.IsSuccess)
            {
                StatusMessage = OperationText.Describe(result, fallback);
            }
            else if (result.Problems.FirstOrDefault(IsAboutSites) is { } site)
            {
                // Everything started and a Project still will not answer. Said here, because the
                // browser would only show an empty or a wrong page.
                StatusMessage = site.Code is ProblemCodes.SiteFolderUnusable or ProblemCodes.SiteRuntimeUnknown
                    ? $"{site.Component}: {ProblemText.Describe(site)}"
                    : ProblemText.Describe(site);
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

        await LoadAsync(CancellationToken.None).ConfigureAwait(true);

        // LoadAsync clears the message before it reads. Put back what the control reported, or
        // a refusal would vanish in the refresh that was meant to explain it — but only when it
        // reported something. Restoring an empty message after a successful control would erase
        // the reason the reload itself failed, and leave the user reading a stale list that
        // looks freshly confirmed.
        if (message.Length > 0)
        {
            StatusMessage = message;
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
        StatusMessage = string.Empty;

        try
        {
            var report = await _projects
                .RemoveAsync(
                    new RemoveProjectRequest
                    {
                        ProjectId = project.Id,
                        DeleteProjectFiles = DeleteFilesOnRemove,
                    },
                    cancellationToken)
                .ConfigureAwait(true);

            if (report.Result.IsCancelled)
            {
                // A declined approval. The registration and every file are exactly as they
                // were; nothing to report.
                return;
            }

            if (!report.Result.IsSuccess)
            {
                StatusMessage = report.Result.Problems.Count > 0
                    ? ProblemText.Describe(report.Result.Problems[0])
                    : Strings.Projects_RemoveFailed;

                return;
            }

            DeleteFilesOnRemove = false;

            await LoadAsync(cancellationToken).ConfigureAwait(true);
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
