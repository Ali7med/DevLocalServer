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
    public bool HasChanges => HasInstalledSelection && RequiredValues.Any(value => value.IsChanged);

    /// <summary>Whether nothing in the fields is known to be unusable.</summary>
    private bool AreValuesUsable => RequiredValues.All(value => !value.HasProblem);

    private InstallationRecord? _record;

    /// <summary>The reading of the selected installation, while it runs.</summary>
    internal Task ShowingDetails { get; private set; } = Task.CompletedTask;

    internal Task ShowingChoices { get; private set; } = Task.CompletedTask;

    internal Task CheckingPort { get; private set; } = Task.CompletedTask;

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

            if (_loadedPackageConfiguration?.Values.GetValueOrDefault(PackageText.MailPort) is { Length: > 0 } mail)
            {
                Add(
                    Strings.Packages_Place_Mail,
                    $"127.0.0.1:{mail}",
                    PackagePlaceKind.Text,
                    Strings.Format(nameof(Strings.Packages_Place_Mail_Hint), mail));
            }

            if (_loadedPackageConfiguration?.Values.GetValueOrDefault(PackageText.FilesPort) is { Length: > 0 } files)
            {
                Add(
                    Strings.Packages_Place_Files,
                    $"127.0.0.1:{files}",
                    PackagePlaceKind.Text,
                    Strings.Format(nameof(Strings.Packages_Place_Files_Hint), files));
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

    /// <summary>What is wrong with a field, as far as can be told from the field itself.</summary>
    private void Check(PackageValue field)
    {
        var text = field.Text.Trim();

        // An empty one is said once for the whole form, not in red on a form nobody has filled in yet.
        field.Problem = text.Length == 0 ? string.Empty : field.Kind switch
        {
            PackageValueKind.Port when !IsPort(text) => Strings.Packages_Value_Port_Invalid,
            PackageValueKind.Folder when !_dialogs.FolderExists(text) => Strings.Packages_Value_Folder_Missing,
            PackageValueKind.Address when !IsAddress(text) => Strings.Packages_Value_Address_Invalid,
            _ => string.Empty,
        };
    }

    private static bool IsPort(string text) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var port) && port is > 0 and <= 65535;

    private static bool IsAddress(string text) =>
        text.LastIndexOf(':') is > 0 and var colon && IsPort(text[(colon + 1)..]) &&
        Uri.CheckHostName(text[..colon]) != UriHostNameType.Unknown;

    /// <summary>
    /// Says who else has a port the user typed. A warning: two web servers on one port are fine as
    /// long as they are not started together, and that is the user's to decide.
    /// </summary>
    private async Task WarnAboutPortAsync(PackageValue field)
    {
        field.Warning = string.Empty;

        var text = field.Text.Trim();

        if (field.Kind != PackageValueKind.Port || field.HasProblem || text.Length == 0 ||
            text == (field.Applied ?? field.Suggestion))
        {
            return;
        }

        try
        {
            var port = int.Parse(text, CultureInfo.InvariantCulture);
            var owners = await PortOwnersAsync(_record, CancellationToken.None).ConfigureAwait(true);

            var holder = owners.GetValueOrDefault(port) ??
                (await _ports.IsInUseAsync(port).ConfigureAwait(true)
                    ? await _ports.DescribeListenerAsync(port).ConfigureAwait(true) ?? Strings.Packages_Value_Port_Someone
                    : null);

            // The answer is about what was typed then; by now there may be another digit.
            if (holder is not null && field.Text.Trim() == text)
            {
                field.Warning = Strings.Format(nameof(Strings.Packages_Value_Port_Taken), holder);
            }
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "Who has the port could not be established");
        }
    }

    /// <summary>Offers what is installed, so that an address is picked and not remembered.</summary>
    private async Task ShowChoicesAsync(PackageId packageId, IReadOnlyList<PackageValue> fields)
    {
        if (fields.FirstOrDefault(field => field.Kind == PackageValueKind.Address) is not { } field)
        {
            return;
        }

        try
        {
            foreach (var runtime in await _runtimes.ForAsync(packageId).ConfigureAwait(true))
            {
                field.Choices.Add(new PackageValueChoice(field, runtime.Name, runtime.Address));
            }
        }
        catch (Exception ex)
        {
            // The field can still be typed into.
            _log.LogWarning(ex, "The installed runtimes for {PackageId} could not be read", packageId.Value);
        }
    }

    private bool CanSaveSettings => IsIdle && HasChanges && AreValuesSupplied && AreValuesUsable;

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
        ApplySettingsAsync(ModulesToFetch(), cancellationToken);

    private Task ApplySettingsAsync(IReadOnlyCollection<string> modules, CancellationToken cancellationToken)
    {
        if (_record is not { } record)
        {
            return Task.CompletedTask;
        }

        var values = SuppliedValues([.. RequiredValues]);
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
    private void UndoSettings()
    {
        foreach (var field in RequiredValues)
        {
            field.Text = field.Applied ?? field.Suggestion ?? string.Empty;
        }
    }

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

        var names = new List<string>();

        foreach (var row in InstalledRows.ToArray())
        {
            foreach (var record in await _versions.InstalledAsync(row.PackageId, cancellationToken).ConfigureAwait(true))
            {
                var read = await _configuration
                    .ReadAsync(record.PackageId, record.Version, record.InstallRoot, cancellationToken)
                    .ConfigureAwait(true);

                if (read.Value?.Values.Values.Contains($"127.0.0.1:{old}") == true)
                {
                    names.Add($"{row.Name} {record.Version}");
                }
            }
        }

        return names;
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
