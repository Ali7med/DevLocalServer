using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevServer.App.Presentation;
using DevServer.App.Resources;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.EnvironmentManager;
using DevServer.Core.Modules.PackageManager;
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
public sealed partial class EnvironmentsViewModel : ObservableObject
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

    private readonly ILogger<EnvironmentsViewModel> _log;

    public EnvironmentsViewModel(
        IEnvironmentOperations environments,
        IVersionManager versions,
        IPackageIndexSource catalog,
        ISuppliedServiceControl supplied,
        ILogger<EnvironmentsViewModel> log)
    {
        _environments = environments;
        _versions = versions;
        _catalog = catalog;
        _supplied = supplied;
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
    [NotifyCanExecuteChangedFor(nameof(DeactivateCommand))]
    private bool isLoading;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    [NotifyCanExecuteChangedFor(nameof(LoadCommand))]
    [NotifyCanExecuteChangedFor(nameof(CreateCommand))]
    [NotifyCanExecuteChangedFor(nameof(ActivateCommand))]
    [NotifyCanExecuteChangedFor(nameof(DeactivateCommand))]
    private bool isBusy;

    [ObservableProperty]
    private bool hasLoaded;

    [ObservableProperty]
    private bool isEmpty;

    [ObservableProperty]
    private string statusMessage = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ActivateCommand))]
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

    private bool CanCreate => IsIdle && !string.IsNullOrWhiteSpace(NewName);

    /// <summary>Whether there is an Environment to act on and nothing else in flight.</summary>
    /// <remarks>
    /// Deliberately not narrowed by the row's status. Activation refuses an Environment that
    /// does not validate as Ready, and it refuses it with a reason the user can read and act
    /// on — a disabled button would say only that the application will not, which is the
    /// silence `07` exists to prevent.
    /// </remarks>
    private bool CanControlSelected => IsIdle && Selected is not null;

    private bool CanAddSupply =>
        SelectedSupplyPackage is not null
        && !string.IsNullOrEmpty(SelectedSupplyVersion)
        && !PendingSupplies.Any(s => s.PackageId == SelectedSupplyPackage.PackageId);

    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(IsIdle))]
    private async Task LoadAsync(CancellationToken cancellationToken)
    {
        IsLoading = true;
        StatusMessage = string.Empty;

        try
        {
            await ReadAvailablePackagesAsync(cancellationToken).ConfigureAwait(true);

            var environments = await _environments.ListAsync(cancellationToken).ConfigureAwait(true);
            var selectedId = Selected?.Id;

            Environments.Clear();

            foreach (var environment in environments.OrderBy(e => e.Name, StringComparer.Ordinal))
            {
                var item = new EnvironmentListItem(environment);

                var report = await _environments
                    .StatusAsync(
                        new EnvironmentStatusRequest
                        {
                            EnvironmentId = environment.Id,
                            ServiceStates = await ObserveAsync(environment, cancellationToken)
                                .ConfigureAwait(true),
                        },
                        cancellationToken)
                    .ConfigureAwait(true);

                item.Apply(report);
                Environments.Add(item);
            }

            Selected = Environments.FirstOrDefault(e => e.Id == selectedId) ?? Environments.FirstOrDefault();
            IsEmpty = Environments.Count == 0;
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

    [RelayCommand(CanExecute = nameof(CanAddSupply))]
    private void AddSupply()
    {
        if (SelectedSupplyPackage is not { } package || SelectedSupplyVersion is not { } version)
        {
            return;
        }

        PendingSupplies.Add(new PendingSupplyItem(package.PackageId, package.Name, version));
        SelectedSupplyVersion = null;

        // The collection carries no change notification a command can subscribe to, and
        // CanAddSupply reads it directly (no duplicate Package supplied twice) — told
        // explicitly here and after Remove/Clear below, rather than left to go stale.
        AddSupplyCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand]
    private void RemoveSupply(PendingSupplyItem? item)
    {
        if (item is not null)
        {
            PendingSupplies.Remove(item);
            AddSupplyCommand.NotifyCanExecuteChanged();
        }
    }

    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanCreate))]
    private async Task CreateAsync(CancellationToken cancellationToken)
    {
        IsBusy = true;
        StatusMessage = string.Empty;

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

            NewName = string.Empty;
            PendingSupplies.Clear();
            AddSupplyCommand.NotifyCanExecuteChanged();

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

    /// <summary>Starts everything the selected Environment supplies, because a user asked.</summary>
    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanControlSelected))]
    private Task ActivateAsync(CancellationToken cancellationToken) =>
        ControlAsync(
            (id, token) => _environments.ActivateAsync(id, token),
            Strings.Environments_ActivateFailed,
            cancellationToken);

    /// <summary>Stops everything it supplies, in the reverse of the order they started.</summary>
    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanControlSelected))]
    private Task DeactivateAsync(CancellationToken cancellationToken) =>
        ControlAsync(
            (id, token) => _environments.DeactivateAsync(id, token),
            Strings.Environments_DeactivateFailed,
            cancellationToken);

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
        Func<EnvironmentId, CancellationToken, Task<OperationResult>> control,
        string fallback,
        CancellationToken cancellationToken)
    {
        if (Selected is not { } environment)
        {
            return;
        }

        IsBusy = true;
        StatusMessage = string.Empty;

        try
        {
            var result = await control(environment.Id, cancellationToken).ConfigureAwait(true);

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

    private async Task ReadAvailablePackagesAsync(CancellationToken cancellationToken)
    {
        AvailablePackages.Clear();

        var catalog = await _catalog.ReadAsync(cancellationToken).ConfigureAwait(true);

        foreach (var summary in catalog.Value ?? [])
        {
            var installed = await _versions.InstalledAsync(summary.PackageId, cancellationToken)
                .ConfigureAwait(true);

            if (installed.Count == 0)
            {
                continue;
            }

            AvailablePackages.Add(new AvailablePackageOption(
                summary.PackageId,
                summary.Name,
                [.. installed.Select(record => record.Version)]));
        }
    }
}

/// <summary>An installed Package a new Environment may supply, with its installed versions.</summary>
public sealed record AvailablePackageOption(PackageId PackageId, string Name, IReadOnlyList<string> Versions);

/// <summary>One Package staged to be supplied by the Environment being created.</summary>
public sealed record PendingSupplyItem(PackageId PackageId, string Name, string Version)
{
    public string Display => $"{Name} {Version}";
}
