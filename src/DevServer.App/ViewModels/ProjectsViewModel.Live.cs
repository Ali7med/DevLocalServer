using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevServer.App.Presentation;
using DevServer.App.Resources;
using DevServer.App.Services;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.EnvironmentManager;
using DevServer.Core.Modules.ProjectManager;
using DevServer.Core.Results;
using Microsoft.Extensions.Logging;

namespace DevServer.App.ViewModels;

/// <summary>What the page shows, and how it keeps up with what goes on without it (CR-88).</summary>
public sealed partial class ProjectsViewModel
{
    private readonly LiveProjects _live;
    private readonly IProjectTypeSource _types;
    private readonly IPackageIndexSource _packages;

    private Dictionary<string, ProjectTypeMarks> _kinds = new(StringComparer.Ordinal);
    private Dictionary<PackageId, string> _packageNames = [];
    private Dictionary<EnvironmentId, IReadOnlyList<SuppliedPackage>> _supplies = [];

    /// <summary>The jobs that were running when they were looked at last.</summary>
    private HashSet<Guid> _jobs = [];

    /// <summary>Whether the list may be out of date: something ended that this page did not begin.</summary>
    private bool _isStale;

    private bool _isLooking;

    /// <summary>The Project to open as soon as it is on the list.</summary>
    private ProjectId? _toOpen;

    /// <summary>Whether it is opened because another one was asked for while it is being made.</summary>
    private bool _isInTheWay;

    // ----- one thing at a time -----------------------------------------------------------

    /// <summary>What has the page for itself now.</summary>
    public ProjectsMode Mode =>
        New.IsOpen ? ProjectsMode.New
        : IsAdding ? ProjectsMode.Folder
        : Import.IsOpen && !IsImportAside ? ProjectsMode.Import
        : Selected is not null ? ProjectsMode.Project
        : ProjectsMode.List;

    /// <summary>Whether the user went back to the list while projects are still being brought over.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Mode))]
    private bool isImportAside;

    partial void OnIsAddingChanged(bool value) => OnPropertyChanged(nameof(Mode));

    /// <summary>Opens a Project's own page.</summary>
    [RelayCommand]
    private void Open(ProjectListItem? item)
    {
        if (item is not null)
        {
            Selected = item;
        }
    }

    /// <summary>Opens a Project's own page once the list has it. For another page that leads here.</summary>
    internal void OpenWhenListed(ProjectId project)
    {
        _toOpen = project;
        OpenListed();
    }

    private void OpenListed()
    {
        if (_toOpen is { } wanted && Projects.FirstOrDefault(row => row.Id == wanted) is { } row)
        {
            _toOpen = null;
            Selected = row;

            if (_isInTheWay && row.Making is { } making)
            {
                making.Note = Strings.Projects_Making_OneAtATime;
            }

            _isInTheWay = false;
        }
    }

    /// <summary>
    /// One is made at a time. Whoever asks for another one meanwhile is shown how far the first one is: the form
    /// would be in use, and closing it would look like stopping what it makes.
    /// </summary>
    private bool ShowTheOneBeingMade()
    {
        if (New is not { IsWorking: true, Begun: { } project })
        {
            return false;
        }

        _isInTheWay = true;
        OpenWhenListed(project);
        return true;
    }

    /// <summary>One step back: out of a form, or out of a Project's page.</summary>
    [RelayCommand]
    private void Back()
    {
        switch (Mode)
        {
            case ProjectsMode.Import when Import.IsWorking:
                IsImportAside = true;
                break;

            case ProjectsMode.New or ProjectsMode.Folder or ProjectsMode.Import:
                CloseForms();
                break;

            default:
                About(null);
                Selected = null;
                break;
        }
    }

    // ----- the forms, which can be at work for minutes -----------------------------------

    /// <summary>Uses these forms from now on, and hears what they say.</summary>
    private void Use(NewProjectViewModel newProject, ImportViewModel import)
    {
        (New, Import) = (newProject, import);
        New.Began += OnNewBegan;
        New.Created += OnNewCreated;
        New.Failed += OnNewFailed;
        New.PropertyChanged += OnFormChanged;
        Import.Imported += OnImported;
        Import.PropertyChanged += OnFormChanged;

        OnPropertyChanged(nameof(New));
        OnPropertyChanged(nameof(Import));
        OnPropertyChanged(nameof(Mode));
    }

    private void LetGo()
    {
        New.Began -= OnNewBegan;
        New.Created -= OnNewCreated;
        New.Failed -= OnNewFailed;
        New.PropertyChanged -= OnFormChanged;
        Import.Imported -= OnImported;
        Import.PropertyChanged -= OnFormChanged;
    }

    /// <summary>Takes over the forms of the page that was here before, when there is something to them.</summary>
    /// <remarks>Only the Projects page does: the overview has a list of Projects too, and no forms.</remarks>
    public void AttachForms()
    {
        if (_live.Forms is not { } kept)
        {
            return;
        }

        _live.Forms = null;

        // Work goes before a form that was opened on the way here, and that before one that has nothing to do.
        if (kept.AreWorking || !New.IsOpen)
        {
            var isAskedForAnother = New.IsOpen;
            kept.LetGo();
            LetGo();
            Use(kept.New, kept.Import);
            IsImportAside = Import.IsWorking;

            if (isAskedForAnother && !ShowTheOneBeingMade())
            {
                New.OpenCommand.Execute(null);
            }
        }
    }

    /// <summary>Leaves the forms to the next page while they are at work.</summary>
    public void DetachForms()
    {
        if (New.IsWorking || Import.IsWorking)
        {
            _live.Forms = new ProjectForms(New, Import, LetGo);
        }
    }

    private void OnFormChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(NewProjectViewModel.IsOpen))
        {
            OnPropertyChanged(nameof(Mode));
        }
        else if (ReferenceEquals(sender, New) && e.PropertyName is nameof(NewProjectViewModel.IsWorking))
        {
            MakeAgainCommand.NotifyCanExecuteChanged();
        }
        else if (ReferenceEquals(sender, Import) && e.PropertyName is nameof(ImportViewModel.IsWorking) &&
                 !Import.IsWorking && Mode is ProjectsMode.List)
        {
            // What came of it is said in the form. Whoever is looking at something else finds it on the list.
            IsImportAside = false;
        }
    }

    /// <summary>The Project is on the list now, and its own page says how far it is.</summary>
    private async void OnNewBegan(object? sender, ProjectId project)
    {
        _toOpen = project;

        if (IsIdle)
        {
            await ReadAsync(CancellationToken.None).ConfigureAwait(true);
        }
    }

    private async void OnNewCreated(object? sender, NewProject made) => await ShowNewAsync(made).ConfigureAwait(true);

    /// <summary>The form opens again with the reason, unless the user is busy with something else here.</summary>
    private void OnNewFailed(object? sender, string reason)
    {
        if (Mode is ProjectsMode.List || (Mode is ProjectsMode.Project && Selected?.Id == New.Begun))
        {
            Selected = null;
            New.IsOpen = true;
            return;
        }

        About(null);
        StatusMessage = Strings.Format(nameof(Strings.NewProject_FailedElsewhere), New.Name.Trim(), reason);
    }

    private async void OnImported(object? sender, EventArgs e) => await LoadAsync(CancellationToken.None).ConfigureAwait(true);

    [RelayCommand]
    private void ShowImportAgain() => IsImportAside = false;

    // ----- what goes on without this page ------------------------------------------------

    private void OnJobsChanged(object? sender, EventArgs e)
    {
        ShowJobs();

        var running = _live.Current.Select(job => job.Id).ToHashSet();

        _isStale |= !_jobs.IsSubsetOf(running) ||
            _live.Current.Any(job => job.Project is { } project && Projects.All(row => row.Id != project));
        _jobs = running;

        if (_isStale && IsIdle && HasLoaded)
        {
            _ = ReadAsync(CancellationToken.None);
        }
    }

    /// <summary>Says on each row what is being done with that Project, whoever asked for it.</summary>
    private void ShowJobs()
    {
        var changed = false;

        foreach (var row in Projects)
        {
            changed |= row.Show(_live.Of(row.Id), _live.Now, TakesLong(row.Type));
        }

        if (changed)
        {
            TellCommands();
        }
    }

    private void TellCommands()
    {
        StartCommand.NotifyCanExecuteChanged();
        StopCommand.NotifyCanExecuteChanged();
        RestartCommand.NotifyCanExecuteChanged();
        ShareCommand.NotifyCanExecuteChanged();
        SaveBlueprintCommand.NotifyCanExecuteChanged();
        BuildCommand.NotifyCanExecuteChanged();
        OpenTerminalCommand.NotifyCanExecuteChanged();
        OpenSiteCommand.NotifyCanExecuteChanged();
        RemoveCommand.NotifyCanExecuteChanged();
        AssignEnvironmentCommand.NotifyCanExecuteChanged();
        VerifyCommand.NotifyCanExecuteChanged();
        SaveProjectConfigurationCommand.NotifyCanExecuteChanged();
        StopMakingCommand.NotifyCanExecuteChanged();
        MakeAgainCommand.NotifyCanExecuteChanged();
        RemoveUnfinishedCommand.NotifyCanExecuteChanged();
    }

    /// <summary>
    /// Looks again while the page is open, and changes only what is different: a Project that crashed, or one
    /// that another page, another window or an AI tool started, stopped, added or removed.
    /// </summary>
    internal async Task LookAgainAsync()
    {
        if (!IsIdle || !HasLoaded || _isLooking)
        {
            return;
        }

        _isLooking = true;

        try
        {
            var rows = Projects.ToArray();
            var (listed, reports, addresses) = await Task.Run(SeeAsync).ConfigureAwait(true);

            // Something was pressed, or the list was read again, while the machine was asked.
            if (!IsIdle || !Projects.SequenceEqual(rows))
            {
                return;
            }

            if (_isStale || !listed.SetEquals(rows.Select(row => row.Id)))
            {
                await ReadAsync(CancellationToken.None).ConfigureAwait(true);
                return;
            }

            foreach (var row in rows)
            {
                row.Address = addresses.GetValueOrDefault(row.Id);

                if (row is { IsReady: true, IsAtWork: false } && reports.GetValueOrDefault(row.Id) is { } report && row.IsNews(report))
                {
                    row.ApplyStatus(report);

                    // It runs, so what kept it from running is no longer true.
                    if (row.IsRunning && _subject == row.Id && StatusMessage.Length > 0)
                    {
                        About(null);
                    }
                }
            }

            Summarise();
            await Processes.LookAgainAsync(Selected is { IsRunning: true }).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            // Nobody asked for this look, so nobody is told that it failed.
            _log.LogWarning(ex, "The projects could not be looked at");
        }
        finally
        {
            _isLooking = false;
        }
    }

    private async Task<(HashSet<ProjectId> Listed, Dictionary<ProjectId, ProjectReport> Reports, IReadOnlyDictionary<ProjectId, Uri> Addresses)> SeeAsync()
    {
        var reports = new Dictionary<ProjectId, ProjectReport>();
        var listed = (await _projects.ListAsync().ConfigureAwait(false)).Select(project => project.Id).ToHashSet();

        foreach (var project in listed)
        {
            if ((await _projects.StatusAsync(project).ConfigureAwait(false)).Value is { } report)
            {
                reports[project] = report;
            }
        }

        return (listed, reports, await _sites.AddressesAsync().ConfigureAwait(false));
    }

    // ----- making one --------------------------------------------------------------------

    private bool TakesLong(string type) => _kinds.GetValueOrDefault(type)?.Create?.Fetch.Any(work => work.Patience is not null) == true;

    private static bool CanStopMaking(ProjectListItem? item) => item is { Making.CanStop: true };

    /// <summary>Stops it, whichever page began it. What is there of a new one is removed, so that is asked first.</summary>
    [RelayCommand(CanExecute = nameof(CanStopMaking))]
    private void StopMaking(ProjectListItem? item)
    {
        if (item?.Making is { } making &&
            (!making.IsNew || _dialogs.Confirm(
                Strings.Format(nameof(Strings.Projects_Making_Stop_Title), item.Name),
                Strings.Projects_Making_Stop_Message,
                Strings.Projects_Making_Stop,
                Strings.Projects_Making_Stop_No)))
        {
            _live.Stop(making.JobId);
        }
    }

    private bool IsLeftUnfinished(ProjectListItem? item) => IsIdle && item is { IsUnfinished: true };

    /// <summary>Not while another one is made: what is left of this one would be gone, and nothing new would come.</summary>
    private bool CanMakeAgain(ProjectListItem? item) => IsLeftUnfinished(item) && !New.IsWorking;

    /// <summary>Removes what DevServer left when it was closed too early, and begins again with the same answers.</summary>
    [RelayCommand(CanExecute = nameof(CanMakeAgain))]
    private async Task MakeAgainAsync(ProjectListItem? item)
    {
        if (item is null || !ProjectType.TryCreate(item.Type, out var type) || Path.GetDirectoryName(item.Location) is not { } parent)
        {
            return;
        }

        if (await TakeAwayAsync(item).ConfigureAwait(true))
        {
            await New.MakeAsync(type.Value, item.Name, parent).ConfigureAwait(true);
        }
    }

    [RelayCommand(CanExecute = nameof(IsLeftUnfinished))]
    private Task RemoveUnfinishedAsync(ProjectListItem? item) => item is null ? Task.CompletedTask : TakeAwayAsync(item);

    /// <summary>With its files, which the removal asks about itself.</summary>
    private async Task<bool> TakeAwayAsync(ProjectListItem project)
    {
        IsBusy = true;
        About(project.Id);
        var isGone = false;

        try
        {
            // What a compiler left takes a while to delete.
            using var showing = project.Showing(Strings.Projects_TakingAway);
            var report = await _projects
                .RemoveAsync(new RemoveProjectRequest { ProjectId = project.Id, AsksUser = true }, CancellationToken.None)
                .ConfigureAwait(true);

            // Nothing can be made in its place while its folder is there, which the user may have wanted to keep.
            isGone = report.ProjectFilesDeleted;

            if (!report.Result.IsSuccess && !report.Result.IsCancelled)
            {
                _subject = null;
                StatusMessage = OperationText.Describe(report.Result, Strings.Projects_RemoveFailed);
            }
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Project {Project} could not be removed", project.Id.Value);
            StatusMessage = Strings.Projects_RemoveFailed;
        }
        finally
        {
            IsBusy = false;
        }

        await ReadAsync(CancellationToken.None).ConfigureAwait(true);

        return isGone;
    }

    // ----- what it runs on ---------------------------------------------------------------

    /// <summary>Everything the open Project runs on, each with the versions it could have instead.</summary>
    public ObservableCollection<ProjectPartItem> Parts { get; } = [];

    [ObservableProperty]
    private bool hasParts;

    private void ShowParts(ProjectListItem? project)
    {
        IReadOnlyList<SuppliedPackage> supplies =
            project?.AssignedEnvironmentId is { } environment && _supplies.TryGetValue(environment, out var supplied) ? supplied : [];

        Parts.Clear();

        foreach (var part in supplies)
        {
            var choice = Runtimes.FirstOrDefault(runtime => runtime.PackageId == part.PackageId);

            Parts.Add(new ProjectPartItem(
                part.PackageId.Value,
                _packageNames.GetValueOrDefault(part.PackageId) ?? choice?.Name ?? part.PackageId.Value,
                part.Version,
                choice is { Versions.Count: > 1 } ? choice : null));
        }

        // What its code could use and does not have yet.
        foreach (var choice in Runtimes.Where(runtime => supplies.All(part => part.PackageId != runtime.PackageId)))
        {
            Parts.Add(new ProjectPartItem(choice.PackageId.Value, choice.Name, choice.Current, choice));
        }

        HasParts = Parts.Count > 0;
    }

    /// <summary>The names people know kinds and Packages by. They do not change while DevServer runs.</summary>
    private async Task ReadNamesAsync(CancellationToken cancellationToken)
    {
        if (_kinds.Count == 0)
        {
            _kinds = ((await _types.ReadAsync(cancellationToken).ConfigureAwait(true)).Value ?? [])
                .ToDictionary(kind => kind.Type.Value, StringComparer.Ordinal);
        }

        if (_packageNames.Count == 0)
        {
            _packageNames = ((await _packages.ReadAsync(cancellationToken).ConfigureAwait(true)).Value ?? [])
                .ToDictionary(package => package.PackageId, package => package.Name);
        }
    }

    [RelayCommand]
    private void CopyAddress(ProjectListItem? item)
    {
        if (item is { HasAddress: true })
        {
            _dialogs.Copy(item.AddressText);
        }
    }

    /// <summary>What the program said that ended, all of it.</summary>
    [RelayCommand]
    private void OpenFailureLog(ProjectListItem? item)
    {
        if (item is { FailedProcess.Length: > 0 })
        {
            Processes.OpenLogOf(item.FailedProcess);
        }
    }
}
