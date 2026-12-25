using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using DevServer.App.Presentation;
using DevServer.App.Resources;
using DevServer.App.Services;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using Microsoft.Extensions.Logging;

namespace DevServer.App.ViewModels;

/// <summary>
/// The settings of one Package as the user fills them in: the fields, what is wrong with them, and the switches of
/// what is turned on one by one (CR-62), which write into a field and are saved, undone and carried on like it.
/// </summary>
/// <remarks>
/// It is given a Package, then what an installation of it uses, and says <see cref="Changed"/> when what may be done
/// with it can be different. It starts nothing: the operations are the page's.
/// </remarks>
public sealed partial class PackageSettingsForm : ObservableObject
{
    private readonly IPackageOperationPlanner _planner;
    private readonly IDeclaredRuntimeAddressSource _runtimeAddresses;
    private readonly IRuntimeAddresses _runtimes;
    private readonly IFreePorts _ports;
    private readonly IPackageModules _modules;
    private readonly IDialogService _dialogs;
    private readonly ILogger<PackageSettingsForm> _log;

    /// <summary>Counts the Packages that were shown, so that an answer that comes late is not put into another one.</summary>
    private int _shown;

    /// <param name="runtimeAddresses">What an installed runtime is suggested at.</param>
    /// <param name="runtimes">Where the installed runtimes answer, to choose one instead of typing it.</param>
    /// <param name="modules">The parts of an installation that are turned on one by one.</param>
    /// <param name="dialogs">Asked whether a folder is there.</param>
    public PackageSettingsForm(
        IPackageOperationPlanner planner,
        IDeclaredRuntimeAddressSource runtimeAddresses,
        IRuntimeAddresses runtimes,
        IFreePorts ports,
        IPackageModules modules,
        IDialogService dialogs,
        ILogger<PackageSettingsForm> log)
    {
        _planner = planner;
        _runtimeAddresses = runtimeAddresses;
        _runtimes = runtimes;
        _ports = ports;
        _modules = modules;
        _dialogs = dialogs;
        _log = log;
    }

    /// <summary>What the fields or the switches allow may be different.</summary>
    public event EventHandler? Changed;

    /// <summary>The installation the fields are about. Its own ports are nobody else's. Null before one is there.</summary>
    public InstallationRecord? Record { get; set; }

    /// <summary>The reading of the addresses to choose from, while it runs.</summary>
    internal Task ShowingChoices { get; private set; } = Task.CompletedTask;

    /// <summary>The question who has the port that was typed, while it runs.</summary>
    internal Task CheckingPort { get; private set; } = Task.CompletedTask;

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

    /// <summary>Whether a field says something else than what the installation is using.</summary>
    public bool HasChanges => RequiredValues.Any(value => value.IsChanged);

    /// <summary>Whether nothing in the fields is known to be unusable.</summary>
    public bool AreValuesUsable => RequiredValues.All(value => !value.HasProblem);

    /// <summary>
    /// Rebuilds the fields a Package asks the user to fill in, with what its declaration suggests.
    /// </summary>
    /// <param name="installed">
    /// Every Package that is installed, and not only the listed ones: a search for the web server hides the
    /// PHP it needs (CR-75).
    /// </param>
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
    public void Show(PackageId? packageId, IReadOnlyCollection<PackageId> installed)
    {
        // What was still being read is about the Package before this one.
        _shown++;
        Record = null;

        foreach (var previous in RequiredValues)
        {
            previous.PropertyChanged -= OnRequiredValueChanged;
        }

        RequiredValues.Clear();
        ClearModules();
        NeedsDataDirectory = false;

        if (packageId is { } id)
        {
            // CR-39: the cross-package addresses to offer, keyed by the placeholder each
            // fills. An installed dependency that declares a service (a web server's PHP)
            // yields 127.0.0.1:{its port}; anything absent yields nothing, so the field stays
            // empty and the CR-29b refusal applies until the developer supplies it. This stays a
            // projection over declarations plus the installed set, performing no IO of its own.
            var offered = _runtimeAddresses.Offered(id, installed);

            foreach (var operation in Enum.GetValues<PackageOperation>())
            {
                var required = _planner.RequiredValues(id, operation);

                if (required.Value is not { } values)
                {
                    continue;
                }

                NeedsDataDirectory |= values.RequiresDataDirectory;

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
                        Kind = value.Setting.Kind,
                        Place = value.Setting.Place,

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
    public bool NeedsDataDirectory { get; private set; }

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

            if (field.Kind == DeclaredValueKind.Modules)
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
        Changed?.Invoke(this, EventArgs.Empty);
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
    public async Task ChooseFreePortsAsync(IReadOnlyList<PackageValue> values, CancellationToken cancellationToken)
    {
        var fields = values
            .Where(value => value.Kind == DeclaredValueKind.Port && IsPort(value.Text.Trim()))
            .ToArray();

        var chosen = await _ports
            .ChooseAsync(
                [.. fields.Select(field => new WantedPort(int.Parse(field.Text.Trim(), CultureInfo.InvariantCulture), field.Text == field.Suggestion))],
                cancellationToken)
            .ConfigureAwait(true);

        foreach (var (field, port) in fields.Zip(chosen))
        {
            field.Text = port.ToString(CultureInfo.InvariantCulture);
        }
    }

    /// <summary>What the user has decided, keyed as the plan requests carry it.</summary>
    /// <remarks>
    /// From the fields as they were when the button was pressed: choosing another Package while
    /// the operation runs replaces them with that one's. Blank entries
    /// are dropped rather than passed as empty text: an empty value is not a decision, and
    /// the planner treats a name it does not hold and a name holding nothing identically
    /// (CR-29b) — which is what keeps the two from having to be checked separately.
    /// </remarks>
    public static IReadOnlyDictionary<string, string> Supplied(IReadOnlyList<PackageValue> values)
    {
        var supplied = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var value in values.Where(value => value.IsSupplied))
        {
            supplied[value.Name] = value.Text.Trim();
        }

        return supplied;
    }

    /// <summary>Fills the fields with what the installed version is using.</summary>
    /// <remarks>
    /// Over the declaration's suggestion, not only where there is none: a repair renders
    /// what these fields hold, and a suggested port would replace the one in use.
    /// </remarks>
    public void ShowInstalled(PackageConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        foreach (var field in RequiredValues)
        {
            if (configuration.Values.TryGetValue(field.Name, out var value) && !string.IsNullOrWhiteSpace(value))
            {
                field.Applied = value;
                field.Text = value;
            }
            else if (field.Kind == DeclaredValueKind.Modules)
            {
                // Installed before there were switches: what is on is what was always on.
                field.Applied = field.Suggestion;
            }
        }
    }

    /// <summary>Goes back to what is in use, or to the suggestion where nothing is.</summary>
    public void Undo()
    {
        foreach (var field in RequiredValues)
        {
            field.Text = field.Applied ?? field.Suggestion ?? string.Empty;
        }
    }

    /// <summary>What is wrong with a field, as far as can be told from the field itself.</summary>
    private void Check(PackageValue field)
    {
        var text = field.Text.Trim();

        // An empty one is said once for the whole form, not in red on a form nobody has filled in yet.
        field.Problem = text.Length == 0 ? string.Empty : field.Kind switch
        {
            DeclaredValueKind.Port when !IsPort(text) => Strings.Packages_Value_Port_Invalid,
            DeclaredValueKind.Folder when !_dialogs.FolderExists(text) => Strings.Packages_Value_Folder_Missing,
            DeclaredValueKind.Address when !IsAddress(text) => Strings.Packages_Value_Address_Invalid,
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

        if (field.Kind != DeclaredValueKind.Port || field.HasProblem || text.Length == 0 ||
            text == (field.Applied ?? field.Suggestion))
        {
            return;
        }

        try
        {
            var port = int.Parse(text, CultureInfo.InvariantCulture);
            var holder = await _ports.HolderAsync(port, Record).ConfigureAwait(true);

            // The answer is about what was typed then; by now there may be another digit.
            if (holder is not null && field.Text.Trim() == text)
            {
                field.Warning = Strings.Format(
                    nameof(Strings.Packages_Value_Port_Taken), holder.Name ?? Strings.Packages_Value_Port_Someone);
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
        if (fields.FirstOrDefault(field => field.Kind == DeclaredValueKind.Address) is not { } field)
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

    private PackageValue? ModulesField => RequiredValues.FirstOrDefault(value => value.Kind == DeclaredValueKind.Modules);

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

    /// <summary>Reads which parts an installation has, and puts the switches there.</summary>
    public async Task ShowModulesAsync(InstallationRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);

        var shown = _shown;
        PackageModules? read = null;

        try
        {
            read = await _modules.ReadAsync(record).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "The modules of {PackageId} could not be read", record.PackageId.Value);
        }

        if (shown != _shown || read is null)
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
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The ones that are on and not there yet.</summary>
    public IReadOnlyCollection<string> ModulesToFetch() =>
        [.. Additions.Where(module => module.NeedsFetch).Select(module => module.Name)];
}
