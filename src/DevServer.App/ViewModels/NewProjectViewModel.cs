using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevServer.App.Presentation;
using DevServer.App.Resources;
using DevServer.App.Services;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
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

    public NewProjectViewModel(
        IProjectCreator creator,
        IApplicationSettingsService settings,
        IDialogService dialogs,
        IFixes fixes,
        ILogger<NewProjectViewModel> log)
    {
        _creator = creator;
        _settings = settings;
        _dialogs = dialogs;
        _fixes = fixes;
        _log = log;
    }

    /// <summary>Raised on the user interface's thread once a Project is complete.</summary>
    public event EventHandler<NewProject>? Created;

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

    /// <summary>What can be done about <see cref="Failure"/>, or null (CR-68).</summary>
    [ObservableProperty]
    private FixItem? fix;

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

        if (Parent.Length == 0)
        {
            Parent = UsualFolder(_settings);
        }
    }

    /// <summary>Where the last Project went, or a folder of the user's own before there is one.</summary>
    internal static string UsualFolder(IApplicationSettingsService settings) => settings.Current.ProjectsFolder is { Length: > 0 } last
        ? last
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), DefaultFolder);

    [RelayCommand(CanExecute = nameof(CanEdit))]
    private void Close()
    {
        IsOpen = false;
        Name = string.Empty;
        Failure = string.Empty;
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
        Failure = string.Empty;
        Fix = null;
        Activity = Strings.NewProject_Stage_Preparing;
        ActivityDetail = string.Empty;

        NewProject? made = null;

        try
        {
            var result = await _creator.CreateAsync(
                new NewProjectRequest { Name = Name.Trim(), Parent = Parent.Trim(), Type = chosen.Type },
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
            else if (!result.IsCancelled)
            {
                Failure = OperationText.Describe(result, Strings.NewProject_Failed);
            }
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "A new {Kind} project could not be made", chosen.Type.Value);
            Failure = Strings.NewProject_Failed;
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
    }

    /// <summary>Installs what is missing, and goes on.</summary>
    internal async Task FixAsync(CancellationToken cancellationToken)
    {
        if (Fix is not { } chosen)
        {
            return;
        }

        IsWorking = true;
        Failure = string.Empty;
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

    /// <summary>Whether making one is said to take minutes before it is begun.</summary>
    public bool TakesLong { get; } = takesLong;

    [ObservableProperty]
    private bool isChosen;
}
