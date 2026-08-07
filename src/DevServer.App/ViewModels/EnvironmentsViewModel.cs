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
using Microsoft.Extensions.Logging;

namespace DevServer.App.ViewModels;

/// <summary>Defines, lists and validates Development Environments (T-304; `05`).</summary>
/// <remarks>
/// Creation only — <see cref="IEnvironmentOperations"/> has no member that edits or removes
/// one once made, and this screen invents neither. Activation stays off this screen too: it
/// is refused everywhere in this build (T-309), so a button for it would only ever show a
/// refusal.
/// </remarks>
public sealed partial class EnvironmentsViewModel : ObservableObject
{
    private readonly IEnvironmentOperations _environments;
    private readonly IVersionManager _versions;
    private readonly IPackageIndexSource _catalog;
    private readonly ILogger<EnvironmentsViewModel> _log;

    public EnvironmentsViewModel(
        IEnvironmentOperations environments,
        IVersionManager versions,
        IPackageIndexSource catalog,
        ILogger<EnvironmentsViewModel> log)
    {
        _environments = environments;
        _versions = versions;
        _catalog = catalog;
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
    private bool isLoading;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    [NotifyCanExecuteChangedFor(nameof(LoadCommand))]
    [NotifyCanExecuteChangedFor(nameof(CreateCommand))]
    private bool isBusy;

    [ObservableProperty]
    private bool hasLoaded;

    [ObservableProperty]
    private bool isEmpty;

    [ObservableProperty]
    private string statusMessage = string.Empty;

    [ObservableProperty]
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
                var report = await _environments.ValidateAsync(environment.Id, cancellationToken)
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
