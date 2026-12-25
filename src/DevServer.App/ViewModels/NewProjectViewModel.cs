using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevServer.App.Presentation;
using DevServer.App.Resources;
using DevServer.App.Services;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.EnvironmentManager;
using DevServer.Core.Results;
using Microsoft.Extensions.Logging;

namespace DevServer.App.ViewModels;

/// <summary>The form that makes a new Project, and what it says while it does (CR-65).</summary>
/// <remarks>
/// A part of the Projects page. It makes the Project; the page shows it, starts it and opens it.
/// </remarks>
public sealed partial class NewProjectViewModel : ObservableObject
{
    private const string DefaultFolder = "Sites";

    private readonly IProjectCreator _creator;
    private readonly IApplicationSettingsService _settings;
    private readonly IDialogService _dialogs;
    private readonly IFixes _fixes;
    private readonly ILogger<NewProjectViewModel> _log;
    private readonly IPackageInstaller? _installer;
    private readonly IApprovalService? _approval;

    /// <summary>What the chosen kind lacks here, and what of it would be installed.</summary>
    private NewProjectNeeds _needs = new([]);
    private IReadOnlyList<ApprovalItem> _missing = [];
    private IReadOnlyList<ApprovalItem> _withDatabase = [];
    private int _lookup;

    public NewProjectViewModel(
        IProjectCreator creator,
        IApplicationSettingsService settings,
        IDialogService dialogs,
        IFixes fixes,
        ILogger<NewProjectViewModel> log,
        IPackageInstaller? installer = null,
        IApprovalService? approval = null)
    {
        _installer = installer;
        _approval = approval;
        _creator = creator;
        _settings = settings;
        _dialogs = dialogs;
        _fixes = fixes;
        _log = log;
    }

    /// <summary>
    /// Raised when the Project is on the list, though not much of it is there yet. From then on it is shown
    /// there how far it is, and this form is out of the way (CR-88).
    /// </summary>
    public event EventHandler<ProjectId>? Began;

    /// <summary>Raised on the user interface's thread once a Project is complete.</summary>
    public event EventHandler<NewProject>? Created;

    /// <summary>Raised with the reason when it could not be made after <see cref="Began"/>.</summary>
    public event EventHandler<string>? Failed;

    /// <summary>The Project that is being made or was made last, or null until it is on the list.</summary>
    public ProjectId? Begun { get; private set; }

    public ObservableCollection<ProjectKindItem> Kinds { get; } = [];

    [ObservableProperty]
    private bool isOpen;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CreateCommand))]
    private ProjectKindItem? kind;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CreateCommand))]
    private string name = string.Empty;

    /// <summary>The folder the Project's own is made in.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CreateCommand))]
    private string parent = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEdit))]
    [NotifyCanExecuteChangedFor(nameof(CreateCommand))]
    [NotifyCanExecuteChangedFor(nameof(CloseCommand))]
    private bool isWorking;

    /// <summary>What is being done, in this application's words.</summary>
    [ObservableProperty]
    private string activity = string.Empty;

    /// <summary>The last line of the program at work, so that a long wait does not look like a hang.</summary>
    [ObservableProperty]
    private string activityDetail = string.Empty;

    [ObservableProperty]
    private string failure = string.Empty;

    /// <summary>What the program that failed said last, or empty. The reason is in there more often than not (CR-88).</summary>
    [ObservableProperty]
    private string failureDetail = string.Empty;

    /// <summary>What can be done about <see cref="Failure"/>, or null (CR-68).</summary>
    [ObservableProperty]
    private FixItem? fix;

    // ----- what comes with it, said before anything is pressed ---------------------------

    /// <summary>What will be installed for it, with versions and size. Empty when everything is here.</summary>
    [ObservableProperty]
    private string installs = string.Empty;

    /// <summary>The database it can be made with or without, when none is installed. Empty for no choice.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OffersDatabase))]
    private string databaseText = string.Empty;

    public bool OffersDatabase => DatabaseText.Length > 0;

    [ObservableProperty]
    private bool wantsDatabase = true;

    /// <summary>The database servers it can keep its data in, when there is more than one (CR-107).</summary>
    public ObservableCollection<DatabaseChoice> Databases { get; } = [];

    public bool HasDatabaseChoice => Databases.Count > 1 || Databases.Any(choice => choice.Module is not null);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DatabaseNote))]
    private DatabaseChoice? database;

    /// <summary>What has to be fetched for the chosen one.</summary>
    public string DatabaseNote => Database is { Module: { } module } chosen
        ? Strings.Format(nameof(Strings.NewProject_DatabaseModule), $"\u200E{chosen.Name}\u200E", $"\u200E{module}\u200E")
        : string.Empty;

    private void ShowDatabases(IReadOnlyList<DatabaseChoice> choices)
    {
        var before = Database?.Server;
        Databases.Clear();

        foreach (var choice in choices)
        {
            Databases.Add(choice);
        }

        // Without a choice it is the first one that needs nothing, as it always was.
        Database = Databases.FirstOrDefault(choice => choice.Server == before) ?? Databases.FirstOrDefault(choice => choice.Module is null);
        OnPropertyChanged(nameof(HasDatabaseChoice));
    }

    /// <summary>What the button does: it installs first when something is missing.</summary>
    [ObservableProperty]
    private string createText = Strings.NewProject_Create;

    /// <summary>The look for what the chosen kind lacks, while it goes on.</summary>
    internal Task LookingUp { get; private set; } = Task.CompletedTask;

    partial void OnKindChanged(ProjectKindItem? value) => LookingUp = LookUpAsync(value);

    partial void OnWantsDatabaseChanged(bool value)
    {
        // One or the other: a server that is installed for it would stand there unused.
        if (value && OffersDatabase && Database is { Module: not null })
        {
            Database = null;
        }

        ShowNeeds();
    }

    partial void OnDatabaseChanged(DatabaseChoice? value)
    {
        if (value is { Module: not null } && OffersDatabase)
        {
            WantsDatabase = false;
        }
    }

    /// <summary>What it would install now, the database with it when that was chosen.</summary>
    private IReadOnlyList<ApprovalItem> Wanted => OffersDatabase && WantsDatabase ? _withDatabase : _missing;

    private async Task LookUpAsync(ProjectKindItem? kind)
    {
        var lookup = ++_lookup;
        (_needs, _missing, _withDatabase) = (new NewProjectNeeds([]), [], []);
        DatabaseText = string.Empty;
        ShowNeeds();

        if (kind is null || _installer is not { } installer)
        {
            ShowDatabases([]);
            return;
        }

        try
        {
            var needs = await _creator.NeedsAsync(kind.Type).ConfigureAwait(true);
            var missing = await installer.PreviewAsync(needs.Missing).ConfigureAwait(true);
            var both = needs.Database is { } database
                ? await installer.PreviewAsync([.. needs.Missing, database]).ConfigureAwait(true)
                : missing;

            if (lookup != _lookup)
            {
                return;
            }

            // One that cannot be had is said when it is asked for, with what can be done about it.
            (_needs, _missing, _withDatabase) = (needs, missing.Value ?? [], both.Value ?? []);
            ShowDatabases(needs.Choices);
            DatabaseText = needs.Database is not null && _withDatabase.Count > _missing.Count
                ? Strings.Format(nameof(Strings.NewProject_WithDatabase), $"\u200E{_withDatabase[^1].Name}\u200E")
                : string.Empty;
        }
        catch (Exception ex)
        {
            // It can be made all the same, and what is missing is asked for then.
            _log.LogError(ex, "What a {Kind} project needs could not be looked up", kind.Type.Value);
        }

        if (lookup == _lookup)
        {
            ShowNeeds();
        }
    }

    private void ShowNeeds()
    {
        Installs = InstallText.Describe(Wanted);
        CreateText = Wanted.Count > 0 ? Strings.NewProject_InstallAndCreate : Strings.NewProject_Create;
    }

    /// <summary>
    /// Installs what is missing, after one question for all of it. False when it is not there afterwards, and then the
    /// form says why, or nothing when the user said no.
    /// </summary>
    private async Task<bool> BringAsync(CancellationToken cancellationToken)
    {
        // The look may still be going on, and what it says is what is asked.
        await LookingUp.ConfigureAwait(true);

        if (_installer is not { } installer || _approval is not { } approval || Wanted is not { Count: > 0 } items)
        {
            return true;
        }

        using var approved = await approval
            .RequestTogetherAsync(new ApprovalBundle { PurposeCode = "NewProject", Subject = Name.Trim(), Items = items }, cancellationToken)
            .ConfigureAwait(true);

        if (approved is null)
        {
            return false;
        }

        var installed = await installer.InstallAsync(
            [.. _needs.Missing, .. OffersDatabase && WantsDatabase && _needs.Database is { } database ? [database] : Array.Empty<WantedPackage>()],
            new Progress<InstallProgress>(progress =>
            {
                // Reports arrive through a queue, and the last ones after the work is over.
                if (IsWorking)
                {
                    Activity = Fixes.Describe(progress);
                }
            }),
            cancellationToken).ConfigureAwait(true);

        if (!installed.IsSuccess && !installed.IsCancelled)
        {
            Failure = OperationText.Describe(installed, Strings.NewProject_Failed);
        }

        // Also after a part of it: what is there now is not named again.
        LookingUp = LookUpAsync(Kind);

        return installed.IsSuccess;
    }

    /// <summary>Only what is another one than would be taken anyway, so that nothing is different for whoever chose nothing.</summary>
    private SuppliedPackage? Chosen() => Database is { } wanted && wanted != Databases.FirstOrDefault(choice => choice.Module is null) ? wanted.Server : null;

    public bool CanEdit => !IsWorking;

    private bool CanCreate =>
        !IsWorking && Kind is not null && !string.IsNullOrWhiteSpace(Name) && !string.IsNullOrWhiteSpace(Parent);

    [RelayCommand]
    private async Task OpenAsync()
    {
        IsOpen = true;

        if (Kinds.Count == 0)
        {
            foreach (var type in await _creator.KindsAsync().ConfigureAwait(true))
            {
                Kinds.Add(new ProjectKindItem(type.Type, type.Name, type.Create?.Fetch.Any(work => work.Patience is not null) == true));
            }

            Choose(Kinds.FirstOrDefault());
        }
        else
        {
            // Something may have been installed or removed since.
            LookingUp = LookUpAsync(Kind);
        }

        if (Parent.Length == 0)
        {
            Parent = UsualFolder(_settings);
        }
    }

    /// <summary>Where the last Project went, or a folder of the user's own before there is one.</summary>
    internal static string UsualFolder(IApplicationSettingsService settings) => settings.Current.ProjectsFolder is { Length: > 0 } last
        ? last
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), DefaultFolder);

    /// <summary>Makes one with answers that are known already. The form stays open when the kind is no longer one of them.</summary>
    internal async Task MakeAsync(ProjectType type, string name, string parent)
    {
        await OpenAsync().ConfigureAwait(true);
        Choose(Kinds.FirstOrDefault(known => known.Type == type));
        (Name, Parent) = (name, parent);

        if (CreateCommand.CanExecute(null))
        {
            await CreateCommand.ExecuteAsync(null).ConfigureAwait(true);
        }
    }

    [RelayCommand(CanExecute = nameof(CanEdit))]
    private void Close()
    {
        IsOpen = false;
        Name = string.Empty;
        Failure = FailureDetail = string.Empty;
        Fix = null;
    }

    [RelayCommand]
    private void Choose(ProjectKindItem? item)
    {
        Kind = item;

        foreach (var other in Kinds)
        {
            other.IsChosen = ReferenceEquals(other, item);
        }
    }

    [RelayCommand]
    private void Browse()
    {
        if (_dialogs.PickFolder(Strings.NewProject_Browse_Title, Parent) is { } chosen)
        {
            Parent = chosen;
        }
    }

    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanCreate))]
    private async Task CreateAsync(CancellationToken cancellationToken)
    {
        if (Kind is not { } chosen)
        {
            return;
        }

        IsWorking = true;
        Failure = FailureDetail = string.Empty;
        Fix = null;
        Activity = Strings.NewProject_Stage_Preparing;
        ActivityDetail = string.Empty;
        Begun = null;

        NewProject? made = null;
        var isStopped = false;
        var reason = string.Empty;

        try
        {
            if (!await BringAsync(cancellationToken).ConfigureAwait(true))
            {
                return;
            }

            Activity = Strings.NewProject_Stage_Preparing;
            var result = await _creator.CreateAsync(
                new NewProjectRequest { Name = Name.Trim(), Parent = Parent.Trim(), Type = chosen.Type, Database = Chosen() },
                new Progress<NewProjectProgress>(Show),
                cancellationToken).ConfigureAwait(true);

            if (result.Value is { Missing.Count: > 0 } incomplete)
            {
                Fix = await _fixes.ForMissingAsync(incomplete.Missing).ConfigureAwait(true);
                Failure = Strings.Format(
                    nameof(Strings.NewProject_NeedsPackages), chosen.Name, ProjectsViewModel.Alternatives(incomplete.Missing));
            }
            else if (result.Value is { Project: not null } complete)
            {
                made = complete;
            }
            else if (result.IsCancelled)
            {
                isStopped = true;
            }
            else
            {
                Failure = reason = OperationText.Describe(result, Strings.NewProject_Failed);

                if (result.Problems.FirstOrDefault(problem => problem.Code == ProblemCodes.ProjectWorkFailed)?.Detail is { Length: > 0 } said)
                {
                    (Failure, FailureDetail) = (Strings.NewProject_ProgramFailed, said);
                }
            }
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "A new {Kind} project could not be made", chosen.Type.Value);
            Failure = reason = Strings.NewProject_Failed;
        }
        finally
        {
            IsWorking = false;
            Activity = string.Empty;
            ActivityDetail = string.Empty;
        }

        if (made is not null)
        {
            var parentFolder = Parent.Trim();
            await _settings.UpdateAsync(current => current with { ProjectsFolder = parentFolder }, CancellationToken.None).ConfigureAwait(true);

            Close();
            Created?.Invoke(this, made);
        }
        else if (Begun is not null && isStopped)
        {
            // Stopped where it was shown, which was not here.
            Close();
        }
        else if (Begun is not null)
        {
            Failed?.Invoke(this, reason);
        }
    }

    /// <summary>Installs what is missing, and goes on.</summary>
    internal async Task FixAsync(CancellationToken cancellationToken)
    {
        if (Fix is not { } chosen)
        {
            return;
        }

        IsWorking = true;
        Failure = FailureDetail = string.Empty;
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
            await CreateAsync(cancellationToken).ConfigureAwait(true);
        }
        else
        {
            Failure = reason;
        }
    }

    private void Show(NewProjectProgress progress)
    {
        // Reports arrive through a queue, and the last ones after the work is over.
        if (!IsWorking)
        {
            return;
        }

        if (progress.Project is { } project)
        {
            Begun = project;
            IsOpen = false;
            Began?.Invoke(this, project);
            return;
        }

        Activity = progress.Stage switch
        {
            NewProjectStage.Files => Strings.NewProject_Stage_Files,
            NewProjectStage.Database => Strings.NewProject_Stage_Database,
            NewProjectStage.Finishing => Strings.NewProject_Stage_Finishing,
            _ => Strings.NewProject_Stage_Preparing,
        };

        ActivityDetail = progress.Detail ?? string.Empty;
    }
}

/// <summary>A kind of Project to choose.</summary>
public sealed partial class ProjectKindItem(ProjectType type, string name, bool takesLong = false) : ObservableObject
{
    public ProjectType Type { get; } = type;

    public string Name { get; } = name;

    /// <summary>Which mark stands for it.</summary>
    public string IconKey { get; } = type.Value;

    /// <summary>One line about it, or empty for a kind nobody wrote one for.</summary>
    public string Description { get; } = ProjectText.KindDescription(type);

    /// <summary>Whether making one is said to take minutes before it is begun.</summary>
    public bool TakesLong { get; } = takesLong;

    [ObservableProperty]
    private bool isChosen;
}
