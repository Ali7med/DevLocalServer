using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevServer.App.Presentation;
using DevServer.App.Resources;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.PackageManager;
using DevServer.Core.Modules.ServiceManager;
using Microsoft.Extensions.Logging;

namespace DevServer.App.ViewModels;

/// <summary>What the details of one Package hold: where things are, and its settings (CR-59).</summary>
public sealed partial class PackagesViewModel
{
    /// <summary>The addresses, folders and files of the selected installation.</summary>
    public ObservableCollection<PackagePlace> Places { get; } = [];

    public bool HasPlaces => Places.Count > 0;

    public bool HasPackageConfigurationMessage => PackageConfigurationMessage.Length > 0;

    /// <summary>Whether there is more than one installed version to choose between.</summary>
    public bool HasSeveralInstalled => SelectedPackage is { InstalledVersions.Count: > 1 };

    /// <summary>Whether to look for a copy: pointless once there is one.</summary>
    public bool OffersDiscovery => SelectedPackage is { HasShownVersion: false };

    /// <summary>Whether its name can be typed in a terminal at all. A page has none.</summary>
    public bool ShowTerminal => HasInstalledSelection && !HasPage;

    public string UpdateButtonText => SelectedPackage is { HasUpdateVersion: true } package
        ? Strings.Format(nameof(Strings.Packages_Update_To), $"\u2066{package.UpdateVersion}\u2069")
        : Strings.Packages_Update;

    public string NextLineButtonText => SelectedPackage is { HasNextLine: true } package
        ? Strings.Format(nameof(Strings.Packages_NextLine_Install), package.NextLineVersion)
        : string.Empty;

    /// <summary>Which Projects an update takes along, said before it is pressed. Empty when none.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUpdateProjects))]
    private string updateProjectsText = string.Empty;

    public bool HasUpdateProjects => UpdateProjectsText.Length > 0;

    /// <summary>Whether the list of versions is open: it is the way in to a first installation.</summary>
    [ObservableProperty]
    private bool showVersions;

    /// <summary>Whether a field says something else than what the installation is using.</summary>
    public bool HasChanges => HasInstalledSelection && _form.HasChanges;

    private InstallationRecord? _record;

    /// <summary>The reading of the selected installation, while it runs.</summary>
    internal Task ShowingDetails { get; private set; } = Task.CompletedTask;

    /// <inheritdoc cref="PackageSettingsForm.ShowingChoices"/>
    internal Task ShowingChoices => _form.ShowingChoices;

    /// <inheritdoc cref="PackageSettingsForm.CheckingPort"/>
    internal Task CheckingPort => _form.CheckingPort;

    /// <summary>The reading of the Projects an update takes along, while it runs.</summary>
    internal Task ShowingProjects { get; private set; } = Task.CompletedTask;

    private async Task ShowProjectsAsync(PackageListItem? row)
    {
        const int MostNames = 3;

        UpdateProjectsText = string.Empty;

        if (row is not { IsUpdateAvailable: true, HasUpdateVersion: true, HasUpdateFromVersion: true })
        {
            return;
        }

        try
        {
            var projects = await _projects.WouldMoveAsync(row.PackageId, row.UpdateFromVersion, row.UpdateVersion).ConfigureAwait(true);

            if (projects.Count == 0 || !ReferenceEquals(row, SelectedPackage))
            {
                return;
            }

            var names = string.Join(", ", projects.Take(MostNames));

            UpdateProjectsText = Strings.Format(
                nameof(Strings.Packages_Update_Projects),
                projects.Count > MostNames
                    ? Strings.Format(nameof(Strings.Packages_Update_Projects_More), names, projects.Count - MostNames)
                    : names);
        }
        catch (Exception ex)
        {
            // Said again after the update, by what really moved.
            _log.LogWarning(ex, "The projects on {PackageId} could not be read", row.PackageId.Value);
        }
    }

    private void ShowPlaces()
    {
        Places.Clear();

        if (_record is { } record && SelectedPackage is { } package)
        {
            if (HasPageAddress)
            {
                Add(
                    Strings.Packages_Place_Address,
                    PageAddress,
                    PackagePlaceKind.Page,
                    PackageText.AddressHint(
                        package.PackageId.Value,
                        _loadedPackageConfiguration?.Values.GetValueOrDefault(PortName) ?? string.Empty,
                        _loadedPackageConfiguration?.Values.GetValueOrDefault(PackageText.Key) ?? string.Empty));
            }

            if (_loadedPackageConfiguration?.Values.GetValueOrDefault(PortName) is { Length: > 0 } port)
            {
                if (package.Type == PackageType.WebServer)
                {
                    Add(
                        Strings.Packages_Place_Address,
                        port == "80" ? "http://localhost/" : $"http://localhost:{port}/",
                        PackagePlaceKind.Server);
                }
                else if (!HasPage)
                {
                    Add(
                        Strings.Packages_Place_Address,
                        $"127.0.0.1:{port}",
                        PackagePlaceKind.Text,
                        PackageText.AddressHint(package.PackageId.Value, port));
                }
            }

            foreach (var field in RequiredValues.Where(field => field.Place is not null))
            {
                if (_loadedPackageConfiguration?.Values.GetValueOrDefault(field.Name) is { Length: > 0 } other)
                {
                    Add(
                        PackageText.Place(field.Place!) is { Length: > 0 } label ? label : field.Label,
                        $"127.0.0.1:{other}",
                        PackagePlaceKind.Text,
                        PackageText.PlaceHint(field.Place!, other));
                }
            }

            foreach (var file in _settingsFiles.Among(_planner.SettingsFiles(record)))
            {
                Add(Strings.Packages_Place_SettingsFile, file, PackagePlaceKind.File, Strings.Packages_Place_SettingsFile_Hint);
            }

            if (record.DataDirectory is { Length: > 0 } data)
            {
                Add(Strings.Packages_Place_Data, data, PackagePlaceKind.Folder);
            }

            Add(Strings.Packages_Field_InstallPath, record.InstallRoot, PackagePlaceKind.Folder);
        }

        OnPropertyChanged(nameof(HasPlaces));

        void Add(string label, string value, PackagePlaceKind kind, string hint = "") =>
            Places.Add(new PackagePlace { Label = label, Value = value, Kind = kind, Hint = hint });
    }

    [RelayCommand(IncludeCancelCommand = true)]
    private async Task OpenPlaceAsync(PackagePlace? place, CancellationToken cancellationToken)
    {
        switch (place?.Kind)
        {
            case PackagePlaceKind.Page when OpenPageCommand.CanExecute(null):
                await OpenPageCommand.ExecuteAsync(null).ConfigureAwait(true);
                break;

            case PackagePlaceKind.Server when IsIdle && _record is { } record:
                await OpenServerAsync(record, new Uri(place.Value), cancellationToken).ConfigureAwait(true);
                break;

            case PackagePlaceKind.Folder:
                Say(_dialogs.OpenFolder(place.Value), place.Value);
                break;

            case PackagePlaceKind.File:
                Say(_dialogs.OpenTextFile(place.Value), place.Value);
                break;
        }
    }

    private Task OpenServerAsync(InstallationRecord record, Uri address, CancellationToken cancellationToken)
    {
        var subject = SubjectOf(record, _loadedPackageConfiguration?.Values);

        return RunAsync(
            async token =>
            {
                var started = await StartAsync(subject, token).ConfigureAwait(true);

                if (!started.IsRunning)
                {
                    return PackageOperationOutcome.Refused("Packages_Outcome_Open_Refused", started.Problems);
                }

                _dialogs.OpenPage(address);
                return null;
            },
            cancellationToken,
            refreshAfter: false);
    }

    [RelayCommand]
    private void Copy(CopyableItem? item)
    {
        if (item is not null && _dialogs.Copy(item.CopyText))
        {
            _ = item.ShowCopiedAsync();
        }
    }

    [RelayCommand]
    private void BrowseValue(PackageValue? field)
    {
        if (field is not null && _dialogs.PickFolder(field.Label, field.Text) is { } chosen)
        {
            field.Text = chosen;
        }
    }

    [RelayCommand]
    private void OpenValue(PackageValue? field)
    {
        if (field is not null)
        {
            Say(_dialogs.OpenFolder(field.Text.Trim()), field.Text);
        }
    }

    [RelayCommand]
    private static void UseChoice(PackageValueChoice? choice)
    {
        if (choice is not null)
        {
            choice.Field.Text = choice.Value;
        }
    }

    private void Say(bool opened, string path) =>
        StatusMessage = opened ? string.Empty : Strings.Format(nameof(Strings.Common_FolderMissing), path);

    private bool CanSaveSettings => IsIdle && HasChanges && AreValuesSupplied && _form.AreValuesUsable;

    /// <summary>
    /// Writes the settings into the server's own files, and restarts it if it was running.
    /// </summary>
    /// <remarks>
    /// The same operation as a repair, without the program: it is asked for, protected by a restore
    /// point and undone when it fails. Saving used to write only this application's copy, so the
    /// screen showed a port the server was not using.
    /// </remarks>
    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanSaveSettings))]
    private Task SaveSettingsAsync(CancellationToken cancellationToken) =>
        ApplySettingsAsync(_form.ModulesToFetch(), cancellationToken);

    private bool CanFetchModule => IsIdle && AreValuesSupplied && _form.AreValuesUsable;

    /// <summary>Replaces a downloaded module with its newer version.</summary>
    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanFetchModule))]
    private Task FetchModuleAsync(PackageModuleItem? module, CancellationToken cancellationToken) =>
        module is null
            ? Task.CompletedTask
            : ApplySettingsAsync([.. _form.ModulesToFetch(), module.Name], cancellationToken);

    private Task ApplySettingsAsync(IReadOnlyCollection<string> modules, CancellationToken cancellationToken)
    {
        if (_record is not { } record)
        {
            return Task.CompletedTask;
        }

        var values = PackageSettingsForm.Supplied(RequiredValues);
        var before = _loadedPackageConfiguration?.Values;

        return RunAsync(
            async token =>
            {
                var planned = _planner.PlanRepair(new RepairPlanRequest
                {
                    InstallationRecord = record,
                    SuppliedValues = values,
                    SettingsOnly = true,
                    ModulesToFetch = modules,
                });

                if (planned.Value is not { } request)
                {
                    return PackageOperationOutcome.Refused("Packages_Outcome_Settings_Refused", planned.Problems);
                }

                var wasRunning = (await _services
                    .StatusAsync(SubjectOf(record, before), token)
                    .ConfigureAwait(true)).IsRunning;

                var report = await _packages.RepairAsync(request, token).ConfigureAwait(true);

                if (report.Result.IsCancelled)
                {
                    return null;
                }

                if (!report.Result.IsSuccess)
                {
                    return PackageOperationOutcome.Refused("Packages_Outcome_Settings_Refused", report.Result.Problems);
                }

                // Saved, so there is nothing left to stop: only a server that was running and has to
                // run again.
                var restarted = wasRunning
                    ? await StartAsync(SubjectOf(record, values), CancellationToken.None).ConfigureAwait(true)
                    : null;

                return PackageOperationOutcome.Configured(
                    restarted,
                    await StillUsingAsync(before, values, CancellationToken.None).ConfigureAwait(true));
            },
            cancellationToken);
    }

    private bool CanUndoSettings => IsIdle && HasChanges;

    [RelayCommand(CanExecute = nameof(CanUndoSettings))]
    private void UndoSettings() => _form.Undo();

    /// <summary>The installations that hand work to the address this one has just left.</summary>
    private async Task<IReadOnlyList<string>> StillUsingAsync(
        IReadOnlyDictionary<string, string>? before,
        IReadOnlyDictionary<string, string> after,
        CancellationToken cancellationToken)
    {
        if (before?.GetValueOrDefault(PortName) is not { Length: > 0 } old || old == after.GetValueOrDefault(PortName))
        {
            return [];
        }

        return
        [
            .. (await _installed.ListAsync(cancellationToken).ConfigureAwait(true))
                .Where(entry => entry.Subject.ConfigurationValues.Values.Contains($"127.0.0.1:{old}"))
                .Select(entry => entry.Title),
        ];
    }

    private Task<ServiceReport> StartAsync(ServiceSubject subject, CancellationToken cancellationToken) =>
        _services.StartAsync(
            new ServiceStartRequest { Subject = subject, RequestedBy = ServiceRequester.Person }, cancellationToken);

    private static ServiceSubject SubjectOf(InstallationRecord record, IReadOnlyDictionary<string, string>? values) => new()
    {
        Installation = record,
        ConfigurationValues = values ?? new Dictionary<string, string>(StringComparer.Ordinal),
    };
}
