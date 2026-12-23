using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevServer.App.Resources;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using Microsoft.Extensions.Logging;

namespace DevServer.App.ViewModels;

/// <summary>
/// The parts of a Package that are turned on one by one (CR-62). They are one of its settings: the
/// switches write the field, and the field is saved, undone and carried on like every other.
/// </summary>
public sealed partial class PackagesViewModel
{
    /// <summary>The ones that came with it, or that the user added.</summary>
    public ObservableCollection<PackageModuleItem> Modules { get; } = [];

    /// <summary>The ones this application can download, shown first and by their own name.</summary>
    public ObservableCollection<PackageModuleItem> Additions { get; } = [];

    public bool HasModules => Modules.Count > 0;

    public bool HasAdditions => Additions.Count > 0;

    public string ModulesHeading => Strings.Format(
        nameof(Strings.Packages_Modules_Count), Modules.Count(module => module.IsOn), Modules.Count);

    [ObservableProperty]
    private bool showModules;

    private PackageValue? ModulesField => RequiredValues.FirstOrDefault(value => value.Kind == PackageValueKind.Modules);

    private IEnumerable<PackageModuleItem> EveryModule => Additions.Concat(Modules);

    private bool _writingModules;

    private void ClearModules()
    {
        foreach (var module in EveryModule)
        {
            module.PropertyChanged -= OnModuleChanged;
        }

        Modules.Clear();
        Additions.Clear();
        RaiseModulesChanged();
    }

    private async Task ShowModulesAsync(InstallationRecord record, int generation)
    {
        PackageModules? read = null;

        try
        {
            read = await _modules.ReadAsync(record).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "The modules of {PackageId} could not be read", record.PackageId.Value);
        }

        if (generation != _packageConfigurationGeneration || read is null)
        {
            return;
        }

        ClearModules();

        foreach (var module in read.Modules)
        {
            var item = new PackageModuleItem(module);
            item.PropertyChanged += OnModuleChanged;
            (module.Addition is null ? Modules : Additions).Add(item);
        }

        ReadModulesField();
        RaiseModulesChanged();
    }

    /// <summary>Moves the switches to what the field says.</summary>
    private void ReadModulesField()
    {
        if (_writingModules || ModulesField is not { } field)
        {
            return;
        }

        var on = ModuleList.Parse(field.Text);

        _writingModules = true;

        foreach (var module in EveryModule)
        {
            module.IsOn = module.IsSetByUser || on.Contains(module.Name, StringComparer.OrdinalIgnoreCase);
        }

        _writingModules = false;
        OnPropertyChanged(nameof(ModulesHeading));
    }

    private void OnModuleChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(PackageModuleItem.IsOn) || _writingModules ||
            sender is not PackageModuleItem module || ModulesField is not { } field)
        {
            return;
        }

        // The order is kept, and so is a name this version does not have: another one may.
        var names = ModuleList.Parse(field.Text)
            .Where(name => !string.Equals(name, module.Name, StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (module.IsOn)
        {
            // Back to its own place, so that switching one off and on again changes nothing.
            var before = ModuleList.Parse(field.Applied);
            var place = IndexIn(before, module.Name);
            var at = place < 0 ? -1 : names.FindIndex(name => IndexIn(before, name) > place);

            names.Insert(at < 0 ? names.Count : at, module.Name);
        }

        _writingModules = true;
        field.Text = ModuleList.Format(names);
        _writingModules = false;

        OnPropertyChanged(nameof(ModulesHeading));

        static int IndexIn(IReadOnlyList<string> list, string name)
        {
            for (var index = 0; index < list.Count; index++)
            {
                if (string.Equals(list[index], name, StringComparison.OrdinalIgnoreCase))
                {
                    return index;
                }
            }

            return -1;
        }
    }

    private void RaiseModulesChanged()
    {
        OnPropertyChanged(nameof(HasModules));
        OnPropertyChanged(nameof(HasAdditions));
        OnPropertyChanged(nameof(ModulesHeading));
        FetchModuleCommand.NotifyCanExecuteChanged();
    }

    /// <summary>The ones that are on and not there yet.</summary>
    private IReadOnlyCollection<string> ModulesToFetch() =>
        [.. Additions.Where(module => module.NeedsFetch).Select(module => module.Name)];

    private bool CanFetchModule => IsIdle && AreValuesSupplied && AreValuesUsable;

    /// <summary>Replaces a downloaded module with its newer version.</summary>
    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanFetchModule))]
    private Task FetchModuleAsync(PackageModuleItem? module, CancellationToken cancellationToken) =>
        module is null
            ? Task.CompletedTask
            : ApplySettingsAsync([.. ModulesToFetch(), module.Name], cancellationToken);
}
