using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevServer.App.Presentation;
using DevServer.App.Resources;
using DevServer.App.Services;
using DevServer.Core.Abstractions;
using DevServer.Core.Results;
using Microsoft.Extensions.Logging;

namespace DevServer.App.ViewModels;

/// <summary>The form that brings sites and databases over from another tool (CR-67).</summary>
/// <remarks>A part of the Projects page, like the one that makes a new Project.</remarks>
public sealed partial class ImportViewModel : ObservableObject
{
    /// <summary>One site can have thousands of links. The log names them all.</summary>
    private const int MostNames = 5;

    private readonly IProjectImporter _importer;
    private readonly IApplicationSettingsService _settings;
    private readonly IDialogService _dialogs;
    private readonly IFixes _fixes;
    private readonly ILogger<ImportViewModel> _log;

    public ImportViewModel(
        IProjectImporter importer,
        IApplicationSettingsService settings,
        IDialogService dialogs,
        IFixes fixes,
        ILogger<ImportViewModel> log)
    {
        _importer = importer;
        _settings = settings;
        _dialogs = dialogs;
        _fixes = fixes;
        _log = log;
    }

    /// <summary>Raised on the user interface's thread when something was brought over.</summary>
    public event EventHandler? Imported;

    /// <summary>The tools found on this computer, and any folder the user chose.</summary>
    public ObservableCollection<ImportSourceItem> Sources { get; } = [];

    public ObservableCollection<ImportChoice> Sites { get; } = [];

    public ObservableCollection<ImportChoice> Databases { get; } = [];

    /// <summary>What happened to each thing, once it is over.</summary>
    public ObservableCollection<string> Results { get; } = [];

    [ObservableProperty]
    private bool isOpen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSource))]
    [NotifyPropertyChangedFor(nameof(HasSites))]
    [NotifyPropertyChangedFor(nameof(HasDatabases))]
    [NotifyCanExecuteChangedFor(nameof(ImportCommand))]
    private ImportSourceItem? source;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ImportCommand))]
    private string parent = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEdit))]
    [NotifyCanExecuteChangedFor(nameof(ImportCommand))]
    [NotifyCanExecuteChangedFor(nameof(CloseCommand))]
    private bool isWorking;

    [ObservableProperty]
    private string activity = string.Empty;

    /// <summary>Why there is nothing to choose, or why nothing could be done.</summary>
    [ObservableProperty]
    private string message = string.Empty;

    /// <summary>What can be done about <see cref="Message"/>, or null (CR-68).</summary>
    [ObservableProperty]
    private FixItem? fix;

    public bool CanEdit => !IsWorking;

    public bool HasSource => Source is not null;

    public bool HasSites => Sites.Count > 0;

    public bool HasDatabases => Databases.Count > 0;

    private bool CanImport =>
        !IsWorking && Source is not null && !string.IsNullOrWhiteSpace(Parent) &&
        Sites.Concat(Databases).Any(choice => choice.IsChosen);

    [RelayCommand]
    private async Task OpenAsync()
    {
        IsOpen = true;
        Results.Clear();
        Message = Strings.Import_Looking;

        if (Parent.Length == 0)
        {
            Parent = NewProjectViewModel.UsualFolder(_settings);
        }

        try
        {
            var found = await _importer.FindAsync().ConfigureAwait(true);

            Sources.Clear();

            foreach (var tool in found)
            {
                Sources.Add(new ImportSourceItem(tool));
            }

            Choose(Sources.FirstOrDefault());
            Message = Sources.Count == 0 ? Strings.Import_NoneFound : string.Empty;
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "The other tools could not be looked for");
            Message = Strings.Import_NoneFound;
        }
    }

    [RelayCommand(CanExecute = nameof(CanEdit))]
    private void Close()
    {
        IsOpen = false;
        Message = string.Empty;
        Fix = null;
        Results.Clear();
    }

    [RelayCommand]
    private void Choose(ImportSourceItem? item)
    {
        foreach (var other in Sources)
        {
            other.IsChosen = ReferenceEquals(other, item);
        }

        Sites.Clear();
        Databases.Clear();

        foreach (var site in item?.Source.Sites ?? [])
        {
            Sites.Add(new ImportChoice(
                site.Name,
                site.Type?.Name ?? Strings.Import_SiteUnknown,
                canChoose: site.Type is not null,
                Changed));
        }

        foreach (var database in item?.Source.Databases ?? [])
        {
            Databases.Add(new ImportChoice(database, string.Empty, canChoose: true, Changed));
        }

        Source = item;
        OnPropertyChanged(nameof(HasSites));
        OnPropertyChanged(nameof(HasDatabases));
        Changed();
    }

    private void Changed() => ImportCommand.NotifyCanExecuteChanged();

    [RelayCommand]
    private async Task ChooseToolFolderAsync()
    {
        if (_dialogs.PickFolder(Strings.Import_Tool_Title, Source?.Source.Tool.Folder) is not { } folder)
        {
            return;
        }

        if (await _importer.LookAsync(folder).ConfigureAwait(true) is not { } found)
        {
            Message = Strings.Import_NotATool;
            return;
        }

        var item = Sources.FirstOrDefault(known => string.Equals(known.Source.Tool.Folder, found.Tool.Folder, StringComparison.OrdinalIgnoreCase));

        if (item is null)
        {
            item = new ImportSourceItem(found);
            Sources.Add(item);
        }

        Message = string.Empty;
        Choose(item);
    }

    [RelayCommand]
    private void Browse()
    {
        if (_dialogs.PickFolder(Strings.Import_Parent_Title, Parent) is { } chosen)
        {
            Parent = chosen;
        }
    }

    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanImport))]
    private async Task ImportAsync(CancellationToken cancellationToken)
    {
        if (Source?.Source is not { } from)
        {
            return;
        }

        IsWorking = true;
        Message = string.Empty;
        Fix = null;
        Results.Clear();
        Activity = Strings.Import_Working;
        var brought = false;

        try
        {
            var result = await _importer.ImportAsync(
                new ImportRequest
                {
                    Source = from,
                    Sites = [.. from.Sites.Where((_, index) => Sites[index].IsChosen)],
                    Databases = [.. Databases.Where(choice => choice.IsChosen).Select(choice => choice.Name)],
                    Parent = Parent.Trim(),
                },
                new Progress<ImportProgress>(Show),
                cancellationToken).ConfigureAwait(true);

            if (result.Value is { } report)
            {
                Say(report);
                Fix = report.MissingServer.Count > 0 ? await _fixes.ForMissingAsync([report.MissingServer]).ConfigureAwait(true) : null;
                brought = report.Sites.Count + report.Databases.Count > 0;
            }
            else if (!result.IsCancelled)
            {
                Message = OperationText.Describe(result, Strings.Import_Failed);
            }
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "The import from {Tool} did not complete", from.Tool.Name);
            Message = Strings.Import_Failed;
        }
        finally
        {
            IsWorking = false;
            Activity = string.Empty;
        }

        if (brought)
        {
            // Chosen once is enough: pressed again, everything would come a second time.
            foreach (var choice in Sites.Concat(Databases))
            {
                choice.IsChosen = false;
            }

            Imported?.Invoke(this, EventArgs.Empty);
        }
    }

    private void Say(ImportReport report)
    {
        if (report.MissingServer.Count > 0)
        {
            Message = Strings.Format(nameof(Strings.Import_NeedsServer), string.Join(Strings.Projects_NeedsPackages_Or, report.MissingServer));
            return;
        }

        foreach (var site in report.Sites)
        {
            Results.Add(Strings.Format(
                site.KnowsDatabase ? nameof(Strings.Import_SiteDone) : nameof(Strings.Import_SiteDoneCheck), site.Project.Name));
        }

        foreach (var database in report.Databases)
        {
            Results.Add(Strings.Format(nameof(Strings.Import_DatabaseDone), database.Original, database.Name, report.Server ?? string.Empty));
        }

        foreach (var missing in report.LeftOut)
        {
            Results.Add(Strings.Format(
                missing.Kind switch
                {
                    ImportOmissionKind.Folders => nameof(Strings.Import_LeftOut_Folders),
                    ImportOmissionKind.Links => nameof(Strings.Import_LeftOut_Links),
                    ImportOmissionKind.Events => nameof(Strings.Import_LeftOut_Events),
                    ImportOmissionKind.EventsUnknown => nameof(Strings.Import_LeftOut_EventsUnknown),
                    _ => nameof(Strings.Import_LeftOut_Options),
                },
                missing.Name, missing.Items.Count, Names(missing.Items)));
        }

        foreach (var failure in report.Failures)
        {
            Results.Add(Strings.Format(
                nameof(Strings.Import_ItemFailed), failure.Name,
                failure.Problems.Count > 0 ? ProblemText.Describe(failure.Problems[0]) : Strings.Import_Failed));
        }
    }

    private static string Names(IReadOnlyList<string> items)
    {
        var first = string.Join(", ", items.Take(MostNames));

        return items.Count > MostNames
            ? Strings.Format(nameof(Strings.Import_LeftOut_More), first, items.Count - MostNames)
            : first;
    }

    /// <summary>Installs what is missing, and goes on.</summary>
    internal async Task FixAsync(CancellationToken cancellationToken)
    {
        if (Fix is not { } chosen)
        {
            return;
        }

        IsWorking = true;
        Message = string.Empty;
        Activity = chosen.Doing;
        string? reason;

        try
        {
            reason = await _fixes.ApplyAsync(chosen, activity => Activity = activity, cancellationToken).ConfigureAwait(true);
        }
        finally
        {
            IsWorking = false;
            Activity = string.Empty;
        }

        if (reason is null)
        {
            Fix = null;
            await ImportAsync(cancellationToken).ConfigureAwait(true);
        }
        else
        {
            Message = reason;
        }
    }

    private void Show(ImportProgress progress)
    {
        if (IsWorking)
        {
            Activity = progress.Stage switch
            {
                ImportStage.Database => Strings.Format(nameof(Strings.Import_Stage_Database), progress.Name ?? string.Empty),
                ImportStage.Site when progress.Detail is { } files => Strings.Format(nameof(Strings.Import_Stage_SiteFiles), progress.Name ?? string.Empty, files),
                ImportStage.Site => Strings.Format(nameof(Strings.Import_Stage_Site), progress.Name ?? string.Empty),
                _ => Strings.Import_Stage_Reading,
            };
        }
    }
}

/// <summary>One tool to bring things from.</summary>
public sealed partial class ImportSourceItem(ImportSource source) : ObservableObject
{
    public ImportSource Source { get; } = source;

    public string Name { get; } = source.Tool.Name;

    public string Folder { get; } = source.Tool.Folder;

    [ObservableProperty]
    private bool isChosen;
}

/// <summary>A site or a database to bring over, or not.</summary>
public sealed partial class ImportChoice : ObservableObject
{
    private readonly Action _changed;

    public ImportChoice(string name, string detail, bool canChoose, Action changed)
    {
        Name = name;
        Detail = detail;
        CanChoose = canChoose;
        isChosen = canChoose;
        _changed = changed;
    }

    public string Name { get; }

    public string Detail { get; }

    public bool CanChoose { get; }

    [ObservableProperty]
    private bool isChosen;

    partial void OnIsChosenChanged(bool value) => _changed();
}
