using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevServer.App.Presentation;
using DevServer.App.Resources;
using DevServer.App.Services;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.EnvironmentManager;
using DevServer.Core.Modules.PackageManager;
using DevServer.Core.Modules.ProjectManager;
using DevServer.Core.Modules.VersionManager;
using DevServer.Core.Results;
using Microsoft.Extensions.Logging;

namespace DevServer.App.ViewModels;

/// <summary>
/// Defines, lists, validates, activates and deactivates Development Environments
/// (T-304, T-309; `05`).
/// </summary>
/// <remarks>
/// <para>
/// No editing and no removal — <see cref="IEnvironmentOperations"/> has no member for either,
/// and this screen invents neither.
/// </para>
/// <para>
/// <b>Activation is here now, and it was not before.</b> It used to be refused everywhere in
/// this build while CR-46 was open, so a button for it would only ever have shown a refusal.
/// CR-46 was answered on 2026-08-13 and built, which is what turns those two commands from a
/// dead surface into the one place a user starts an Environment.
/// </para>
/// <para>
/// <b>What is running is observed, never remembered.</b> The row's state comes from asking the
/// machine about each supplied service and handing those observations to
/// <see cref="IEnvironmentOperations.StatusAsync"/> — which is exactly what
/// <c>EnvironmentStatusRequest.ServiceStates</c> is specified for. An Environment activated a
/// moment ago and since stopped by hand reads as stopped here, rather than as whatever this
/// screen last asked for (CR-34 consequence 4).
/// </para>
/// </remarks>
public sealed partial class EnvironmentsViewModel : ObservableObject, ITabPage
{
    private readonly IEnvironmentOperations _environments;
    private readonly IVersionManager _versions;
    private readonly IPackageIndexSource _catalog;

    /// <summary>
    /// The capability that answers what one supplied Package's service is doing (CR-43).
    /// </summary>
    /// <remarks>
    /// A screen may hold this where the Environment Manager may not: reading a service's state
    /// needs the Service Manager and a resolved subject, and `14` §6.11 leaves that module a
    /// single edge on purpose. The alternative — a second copy of subject resolution in
    /// presentation — is the one this contract exists to prevent.
    /// </remarks>
    private readonly ISuppliedServiceControl _supplied;

    /// <summary>Which Projects run on what: stopping an Environment stops them.</summary>
    private readonly IProjectOperations _projects;

    private readonly IFixes _fixes;
    private readonly IDialogService? _dialogs;
    private readonly ILogger<EnvironmentsViewModel> _log;

    public EnvironmentsViewModel(
        IEnvironmentOperations environments,
        IVersionManager versions,
        IPackageIndexSource catalog,
        ISuppliedServiceControl supplied,
        IProjectOperations projects,
        IFixes fixes,
        ILogger<EnvironmentsViewModel> log,
        IDialogService? dialogs = null)
    {
        _dialogs = dialogs;
        _environments = environments;
        _versions = versions;
        _catalog = catalog;
        _supplied = supplied;
        _projects = projects;
        _fixes = fixes;
        _log = log;

        Title = Strings.Environments_Title;
        Description = Strings.Environments_Description;
    }

    public string Title { get; }

    public string Description { get; }

    public ObservableCollection<EnvironmentListItem> Environments { get; } = [];

    /// <summary>Installed Packages a new Environment may supply, each with its versions.</summary>
    public ObservableCollection<AvailablePackageOption> AvailablePackages { get; } = [];

    /// <summary>Supplies staged for the Environment being created, not yet submitted.</summary>
    public ObservableCollection<PendingSupplyItem> PendingSupplies { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    [NotifyCanExecuteChangedFor(nameof(LoadCommand))]
    [NotifyCanExecuteChangedFor(nameof(CreateCommand))]
    [NotifyCanExecuteChangedFor(nameof(ActivateCommand))]
    [NotifyCanExecuteChangedFor(nameof(FixCommand))]
    [NotifyCanExecuteChangedFor(nameof(DeactivateCommand))]
    [NotifyCanExecuteChangedFor(nameof(RenameCommand))]
    [NotifyCanExecuteChangedFor(nameof(DeleteCommand))]
    private bool isLoading;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    [NotifyCanExecuteChangedFor(nameof(LoadCommand))]
    [NotifyCanExecuteChangedFor(nameof(CreateCommand))]
    [NotifyCanExecuteChangedFor(nameof(ActivateCommand))]
    [NotifyCanExecuteChangedFor(nameof(FixCommand))]
    [NotifyCanExecuteChangedFor(nameof(DeactivateCommand))]
    [NotifyCanExecuteChangedFor(nameof(RenameCommand))]
    [NotifyCanExecuteChangedFor(nameof(DeleteCommand))]
    private bool isBusy;

    [ObservableProperty]
    private bool hasLoaded;

    [ObservableProperty]
    private bool isEmpty;

    /// <summary>Whether the form that makes an Environment is open. The page is about those there are.</summary>
    [ObservableProperty]
    private bool isAdding;

    /// <summary>How many Environments are running, out of all of them.</summary>
    [ObservableProperty]
    private string summary = string.Empty;

    [ObservableProperty]
    private string statusMessage = string.Empty;

    /// <summary><see cref="StatusMessage"/> when it is about no Environment on the list. Otherwise its row says it.</summary>
    [ObservableProperty]
    private string pageStatus = string.Empty;

    /// <summary>The Environment the message is about.</summary>
    private EnvironmentId? _subject;

    partial void OnStatusMessageChanged(string value)
    {
        var onRow = false;

        foreach (var row in Environments)
        {
            var isSubject = row.Id == _subject;
            onRow |= isSubject;
            row.Failure = isSubject ? value : string.Empty;
        }

        PageStatus = onRow ? string.Empty : value;
    }

    /// <summary>Begins something new: what was said before is over, and what is said next is about this.</summary>
    private void About(EnvironmentId? environment)
    {
        StatusMessage = string.Empty;
        _subject = environment;
    }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ActivateCommand))]
    [NotifyCanExecuteChangedFor(nameof(FixCommand))]
    [NotifyCanExecuteChangedFor(nameof(DeactivateCommand))]
    private EnvironmentListItem? selected;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CreateCommand))]
    private string newName = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddSupplyCommand))]
    private AvailablePackageOption? selectedSupplyPackage;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddSupplyCommand))]
    private string? selectedSupplyVersion;

    public bool IsIdle => !IsLoading && !IsBusy;

    /// <summary>One that supplies nothing would run nothing, and usually means Add was forgotten.</summary>
    private bool CanCreate => IsIdle && !string.IsNullOrWhiteSpace(NewName) && HasSupplies;

    public bool HasSupplies => PendingSupplies.Count > 0;

    /// <summary>
    /// Whether there is an Environment to act on and nothing else in flight. A button on a row acts
    /// on that row, and one without a row on the open one.
    /// </summary>
    /// <remarks>
    /// Deliberately not narrowed by the row's status. Activation refuses an Environment that
    /// does not validate as Ready, and it refuses it with a reason the user can read and act
    /// on — a disabled button would say only that the application will not, which is the
    /// silence `07` exists to prevent.
    /// </remarks>
    private bool CanControl(EnvironmentListItem? item) => IsIdle && (item ?? Selected) is not null;

    private bool CanAddSupply =>
        SelectedSupplyPackage is not null
        && !string.IsNullOrEmpty(SelectedSupplyVersion)
        && !PendingSupplies.Any(s => s.PackageId == SelectedSupplyPackage.PackageId);

    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(IsIdle))]
    private async Task LoadAsync(CancellationToken cancellationToken)
    {
        IsLoading = true;
        About(null);

        try
        {
            var names = await ReadAvailablePackagesAsync(cancellationToken).ConfigureAwait(true);
            var users = await UsersAsync(cancellationToken).ConfigureAwait(true);
            var environments = await _environments.ListAsync(cancellationToken).ConfigureAwait(true);
            var selectedId = Selected?.Id;
            var rows = new List<EnvironmentListItem>();

            foreach (var environment in environments.OrderBy(e => e.Name, StringComparer.Ordinal))
            {
                // A row that is there is kept, so that reading again closes nothing the user has open.
                var item = Environments.FirstOrDefault(row => row.Id == environment.Id && row.Name == environment.Name)
                    ?? new EnvironmentListItem(environment, names);
                var states = await ObserveAsync(environment, cancellationToken).ConfigureAwait(true);

                var report = await _environments
                    .StatusAsync(
                        new EnvironmentStatusRequest
                        {
                            EnvironmentId = environment.Id,
                            ServiceStates = states,
                        },
                        cancellationToken)
                    .ConfigureAwait(true);

                item.Apply(report, states);
                item.ApplyUsers(users.GetValueOrDefault(environment.Id) ?? []);
                rows.Add(item);
            }

            if (!rows.SequenceEqual(Environments))
            {
                Environments.Clear();
                rows.ForEach(Environments.Add);
            }

            Selected = rows.FirstOrDefault(row => row.Id == selectedId);
            Summary = rows.Count == 0
                ? string.Empty
                : Strings.Format(nameof(Strings.Services_Summary), rows.Count(row => row.IsRunning), rows.Count);
            IsEmpty = rows.Count == 0;
            HasLoaded = true;
        }
        catch (OperationCanceledException)
        {
            // The user stopped it.
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "The environments list could not be read");
            StatusMessage = Strings.Environments_LoadFailed;
        }
        finally
        {
            IsLoading = false;
        }
    }

    /// <summary>Opens one row's detail, or closes it when it is the open one.</summary>
    [RelayCommand]
    private void ToggleDetails(EnvironmentListItem? item) => Selected = ReferenceEquals(Selected, item) ? null : item;

    [RelayCommand]
    private void ShowAdding() => IsAdding = true;

    [RelayCommand]
    private void CancelAdding()
    {
        IsAdding = false;
        ClearForm();
        About(null);
    }

    private void ClearForm()
    {
        NewName = string.Empty;
        SelectedSupplyPackage = null;
        PendingSupplies.Clear();
        SuppliesChanged();
    }

    /// <summary>The newest one, which is the usual answer. The list is in that order.</summary>
    partial void OnSelectedSupplyPackageChanged(AvailablePackageOption? value) =>
        SelectedSupplyVersion = value?.Versions.FirstOrDefault();

    [RelayCommand(CanExecute = nameof(CanAddSupply))]
    private void AddSupply()
    {
        if (SelectedSupplyPackage is not { } package || SelectedSupplyVersion is not { } version)
        {
            return;
        }

        PendingSupplies.Add(new PendingSupplyItem(package.PackageId, package.Name, version));
        SelectedSupplyPackage = null;
        SuppliesChanged();
    }

    /// <summary>
    /// The collection carries no change notification a command can subscribe to, so what reads it
    /// is told here.
    /// </summary>
    private void SuppliesChanged()
    {
        OnPropertyChanged(nameof(HasSupplies));
        AddSupplyCommand.NotifyCanExecuteChanged();
        CreateCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand]
    private void RemoveSupply(PendingSupplyItem? item)
    {
        if (item is not null)
        {
            PendingSupplies.Remove(item);
            SuppliesChanged();
        }
    }

    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanCreate))]
    private async Task CreateAsync(CancellationToken cancellationToken)
    {
        IsBusy = true;
        About(null);

        try
        {
            var request = new CreateEnvironmentRequest
            {
                Name = NewName,
                Supplies = [.. PendingSupplies.Select(s => new SuppliedPackage
                {
                    PackageId = s.PackageId,
                    Version = s.Version,
                })],
            };

            var result = await _environments.CreateAsync(request, cancellationToken).ConfigureAwait(true);

            if (!result.IsSuccess)
            {
                StatusMessage = result.Problems.Count > 0
                    ? ProblemText.Describe(result.Problems[0])
                    : Strings.Environments_CreateFailed;

                return;
            }

            ClearForm();
            IsAdding = false;

            await LoadAsync(cancellationToken).ConfigureAwait(true);

            Selected = Environments.FirstOrDefault(e => e.Id == result.Value!.Id);
        }
        catch (OperationCanceledException)
        {
            // The user stopped it.
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "An environment could not be created");
            StatusMessage = Strings.Environments_CreateFailed;
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Starts everything the Environment supplies, because a user asked.</summary>
    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanControl))]
    private Task ActivateAsync(EnvironmentListItem? item, CancellationToken cancellationToken) =>
        ControlAsync(
            item,
            Strings.Services_Starting,
            (id, token) => _environments.ActivateAsync(id, token),
            Strings.Environments_ActivateFailed,
            cancellationToken);

    /// <summary>Stops everything it supplies, in the reverse of the order they started.</summary>
    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanControl))]
    private Task DeactivateAsync(EnvironmentListItem? item, CancellationToken cancellationToken) =>
        ControlAsync(
            item,
            Strings.Services_Stopping,
            (id, token) => _environments.DeactivateAsync(id, token),
            Strings.Environments_DeactivateFailed,
            cancellationToken);

    /// <summary>
    /// Gives it the name that was typed. It is the user's own from then on, and stays when no Project uses it any more.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanControl))]
    private Task RenameAsync(EnvironmentListItem? item) =>
        item is null || item.NewName.Trim() is not { Length: > 0 } name || name == item.Name
            ? Task.CompletedTask
            : ChangeAsync(
                item,
                () => _environments.ChangeAsync(item.Definition with { Name = name, IsAutomatic = false }),
                Strings.Environments_RenameFailed);

    /// <summary>Deletes one that no Project uses. What is in it stays installed.</summary>
    [RelayCommand(CanExecute = nameof(CanControl))]
    private Task DeleteAsync(EnvironmentListItem? item) =>
        item is null || _dialogs?.Ask(new DialogContent(
            Strings.Format(nameof(Strings.Environments_Delete_Title), item.Name),
            Strings.Environments_Delete_Message,
            Strings.Environments_Delete,
            Strings.Common_Cancel,
            IsDestructive: true)) == false
            ? Task.CompletedTask
            : ChangeAsync(item, () => _projects.RemoveEnvironmentAsync(item.Id), Strings.Environments_DeleteFailed);

    private async Task ChangeAsync(EnvironmentListItem item, Func<Task<OperationResult>> change, string fallback)
    {
        IsBusy = true;
        About(item.Id);
        string? reason = null;

        try
        {
            var result = await change().ConfigureAwait(true);
            reason = result.IsSuccess ? null : OperationText.Describe(result, fallback);
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "{Environment} could not be changed", item.Id.Value);
            reason = fallback;
        }
        finally
        {
            IsBusy = false;
        }

        await LoadAsync(CancellationToken.None).ConfigureAwait(true);

        if (reason is not null)
        {
            _subject = item.Id;
            StatusMessage = reason;
        }
    }

    // Whether there is a fix is not asked: without one the button is not shown, and a fix that is found while
    // or after something else was done would leave its button grey, because nothing asks again (CR-68).
    private bool CanFix(EnvironmentListItem? item) => IsIdle && item is not null;

    /// <summary>Installs what the environment is missing (CR-68).</summary>
    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanFix))]
    private async Task FixAsync(EnvironmentListItem? item, CancellationToken cancellationToken)
    {
        if (item?.Fix is not { } fix)
        {
            return;
        }

        string? reason;
        IsBusy = true;
        About(item.Id);

        try
        {
            using var showing = item.Showing(fix.Doing);
            reason = await _fixes.ApplyAsync(fix, activity => item.Status = activity, cancellationToken).ConfigureAwait(true);
        }
        finally
        {
            IsBusy = false;
        }

        await LoadAsync(CancellationToken.None).ConfigureAwait(true);

        if (reason is { Length: > 0 })
        {
            _subject = item.Id;
            StatusMessage = reason;
        }
    }

    /// <summary>Runs one activation control and re-reads the list from the machine.</summary>
    /// <remarks>
    /// <para>
    /// Shared because the two differ only in which member they call. The reload afterwards is
    /// not a convenience: CR-46(b) contains a failure rather than rolling it back, so a
    /// partial activation leaves some services running and some not, and the only truthful
    /// account of which is the one the machine gives when asked again.
    /// </para>
    /// <para>
    /// It reloads after a failure too. That is the case where the difference matters most —
    /// a refusal is exactly when a user needs to see what state the Environment is actually in.
    /// </para>
    /// </remarks>
    private async Task ControlAsync(
        EnvironmentListItem? item,
        string activity,
        Func<EnvironmentId, CancellationToken, Task<OperationResult>> control,
        string fallback,
        CancellationToken cancellationToken)
    {
        if ((item ?? Selected) is not { } environment)
        {
            return;
        }

        IsBusy = true;
        About(environment.Id);

        try
        {
            OperationResult result;

            using (environment.Showing(activity))
            {
                result = await control(environment.Id, cancellationToken).ConfigureAwait(true);
            }

            if (!result.IsSuccess)
            {
                StatusMessage = OperationText.Describe(result, fallback);
            }
        }
        catch (OperationCanceledException)
        {
            // The user stopped it. Whatever had already started is still running, and the
            // reload below is what says so.
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "An environment control did not complete for {Environment}", environment.Id.Value);
            StatusMessage = fallback;
        }
        finally
        {
            IsBusy = false;
        }

        var message = StatusMessage;

        await LoadAsync(CancellationToken.None).ConfigureAwait(true);

        // LoadAsync clears the message before it reads. Put back what the control reported,
        // or a refusal would vanish in the refresh that was meant to explain it — but only
        // when it reported something. Restoring an empty message after a successful control
        // would erase the reason the reload itself failed, and leave the user reading a stale
        // list that looks freshly confirmed.
        if (message.Length > 0)
        {
            StatusMessage = string.Empty;
            _subject = environment.Id;
            StatusMessage = message;
        }
    }

    /// <summary>What each of an Environment's supplied services is doing, right now.</summary>
    /// <remarks>
    /// A Package whose state cannot be read is left out rather than reported as stopped. An
    /// empty list means "nothing was observed", which the Environment Manager answers as a
    /// validation-only status — and not knowing is a better answer than a confident wrong one.
    /// </remarks>
    private async Task<IReadOnlyList<ServiceState>> ObserveAsync(
        DevelopmentEnvironment environment,
        CancellationToken cancellationToken)
    {
        var states = new List<ServiceState>();

        foreach (var supply in environment.Supplies)
        {
            var running = await _supplied
                .IsRunningAsync(supply.PackageId, supply.Version, cancellationToken)
                .ConfigureAwait(true);

            if (running.IsSuccess)
            {
                states.Add(new ServiceState { PackageId = supply.PackageId, IsRunning = running.Value });
            }
        }

        return states;
    }

    /// <summary>The names of the Projects that run on each Environment.</summary>
    private async Task<Dictionary<EnvironmentId, List<string>>> UsersAsync(CancellationToken cancellationToken)
    {
        var users = new Dictionary<EnvironmentId, List<string>>();

        foreach (var project in await _projects.ListAsync(cancellationToken).ConfigureAwait(true))
        {
            var assigned = await _projects.AssignedEnvironmentAsync(project.Id, cancellationToken).ConfigureAwait(true);

            if (assigned.Value is not { } environment)
            {
                continue;
            }

            if (!users.TryGetValue(environment, out var names))
            {
                users[environment] = names = [];
            }

            names.Add(project.Name);
        }

        return users;
    }

    /// <summary>Fills the form's list, and returns what every known Package is called.</summary>
    private async Task<Dictionary<PackageId, string>> ReadAvailablePackagesAsync(CancellationToken cancellationToken)
    {
        // Put back below, because reading again must not empty a form somebody is filling in.
        var (chosen, version) = (SelectedSupplyPackage?.PackageId, SelectedSupplyVersion);
        var names = new Dictionary<PackageId, string>();

        AvailablePackages.Clear();

        var catalog = await _catalog.ReadAsync(cancellationToken).ConfigureAwait(true);
        var installed = (await _versions.AllInstalledAsync(cancellationToken).ConfigureAwait(true))
            .ToLookup(record => record.PackageId, record => record.Version);

        foreach (var summary in catalog.Value ?? [])
        {
            names[summary.PackageId] = summary.Name;

            if (!installed.Contains(summary.PackageId))
            {
                continue;
            }

            AvailablePackages.Add(new AvailablePackageOption(
                summary.PackageId,
                summary.Name,
                [.. installed[summary.PackageId]]));
        }

        SelectedSupplyPackage = AvailablePackages.FirstOrDefault(option => option.PackageId == chosen);

        if (version is not null && SelectedSupplyPackage?.Versions.Contains(version) is true)
        {
            SelectedSupplyVersion = version;
        }

        return names;
    }
}

/// <summary>An installed Package a new Environment may supply, with its installed versions.</summary>
public sealed record AvailablePackageOption(PackageId PackageId, string Name, IReadOnlyList<string> Versions)
{
    /// <summary>What a screen reader says of it.</summary>
    public override string ToString() => Name;
}

/// <summary>One Package staged to be supplied by the Environment being created.</summary>
public sealed record PendingSupplyItem(PackageId PackageId, string Name, string Version)
{
    public string Display => $"{Name} {Version}";
}
