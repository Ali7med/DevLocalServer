using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevServer.App.Presentation;
using DevServer.App.Resources;
using DevServer.App.Services;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.ProjectManager;
using DevServer.Core.Results;
using Microsoft.Extensions.Logging;

namespace DevServer.App.ViewModels;

/// <summary>
/// From a folder to its open site: chosen in Windows' own window or dropped on this one, recognised, added, started and
/// opened. Its name and its kind can be changed afterwards, so nothing has to be filled in before.
/// </summary>
public sealed partial class ProjectsViewModel
{
    /// <summary>What a Project is called whose kind is none that this application knows.</summary>
    private const string OtherType = "other";

    /// <summary>More than this, and the names are a number.</summary>
    private const int MostNamed = 12;

    /// <summary>
    /// Folders that came while something else was going on here, together as they came. They are opened when that is over,
    /// one lot after the other.
    /// </summary>
    private readonly Queue<IReadOnlyList<string>> _folders = [];

    /// <summary>Whether a folder is being opened, which goes on after it was added: it is started and its site opened.</summary>
    private bool _isOpening;

    /// <summary>What is pressed here and works in several steps, between which the page looks free.</summary>
    private IAsyncRelayCommand[] _works = [];

    /// <summary>Whether something else can begin. <see cref="IsIdle"/> is true for a moment in the middle of a work too.</summary>
    private bool IsFree => IsIdle && !_isOpening && !_works.Any(work => work.IsRunning);

    private void FollowWorks()
    {
        _works =
        [
            BuildCommand, StartCommand, StopCommand, RestartCommand, FixCommand, FixSiteCommand, RegisterCommand, RemoveCommand,
            SaveIdentityCommand, ShareCommand, StopSharingCommand, MakeAgainCommand, RemoveUnfinishedCommand,
        ];

        foreach (var work in _works)
        {
            work.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(IAsyncRelayCommand.IsRunning))
                {
                    OpenWaiting();
                }
            };
        }
    }

    /// <summary>The opening of folders that had to wait, while it goes on.</summary>
    internal Task OpeningFolders { get; private set; } = Task.CompletedTask;

    partial void OnIsBusyChanged(bool value) => OpenWaiting();

    partial void OnIsLoadingChanged(bool value) => OpenWaiting();

    private void OpenWaiting()
    {
        if (!IsFree)
        {
            return;
        }

        if (_folders.TryDequeue(out var waiting))
        {
            OpeningFolders = OpenFoldersAsync(waiting);
        }
        else if (_toStart is { } wanted && Selected is { } open && open.Id == wanted)
        {
            _toStart = null;

            if (StartCommand.CanExecute(open))
            {
                StartCommand.Execute(open);
            }
        }
    }

    // ----- the program its code is written in ----------------------------------------------

    private readonly ProjectEditor? _editor;
    private readonly LatestProjects? _latest;

    /// <summary>What the button does, with the name of the program. Empty when there is none here, and then there is no button.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasEditor))]
    private string editorText = string.Empty;

    public bool HasEditor => EditorText.Length > 0;

    private async Task LookForEditorAsync(CancellationToken cancellationToken)
    {
        if (_editor is { } editor)
        {
            await editor.LookAsync(cancellationToken).ConfigureAwait(true);
            EditorText = editor.Current is { } found ? Strings.Format(nameof(Strings.Projects_OpenEditor_In), found.Name) : string.Empty;
        }
    }

    /// <summary>Opens a Project's folder in the program the user writes code in.</summary>
    [RelayCommand]
    private void OpenEditor(ProjectListItem? item)
    {
        if ((item ?? Selected) is not { } project || _editor is not { } editor)
        {
            return;
        }

        About(project.Id);
        _latest?.Used(project.Id);

        if (!editor.Open(project.Location))
        {
            StatusMessage = Directory.Exists(project.Location)
                ? Strings.Projects_EditorFailed
                : Strings.Format(nameof(Strings.Common_FolderMissing), project.Location);
        }
    }

    /// <summary>Opens a folder as a Project. Without one, Windows' own window asks for it, and closing that changes nothing.</summary>
    [RelayCommand]
    private Task OpenFolderAsync(string? folder)
    {
        folder ??= _dialogs.PickFolder(Strings.Projects_Browse_Title);

        return folder is null ? Task.CompletedTask : OpenFoldersAsync([folder]);
    }

    /// <summary>Opens what was chosen, or what was dropped on the window.</summary>
    internal async Task OpenFoldersAsync(IReadOnlyList<string> folders)
    {
        if (!IsFree)
        {
            _folders.Enqueue(folders);
            SayTheyWait();
            return;
        }

        _isOpening = true;

        try
        {
            if (!HasLoaded)
            {
                await ReadAsync(CancellationToken.None).ConfigureAwait(true);
            }

            // What was typed in another form stays in it.
            New.IsOpen = false;
            CancelAdding();
            Selected = null;

            if (folders is [var only])
            {
                await OpenOneAsync(only).ConfigureAwait(true);
            }
            else
            {
                var known = new List<ProjectTypeIdentification>();

                foreach (var folder in folders)
                {
                    known.Add(await _projects.IdentifyTypeAsync(folder).ConfigureAwait(true));
                }

                await AddAllAsync([.. known.Where(found => found.Type is not null && RowOf(found.Location) is null)]).ConfigureAwait(true);
            }
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "A folder could not be opened as a project");
            StatusMessage = Strings.Projects_RegisterFailed;
        }
        finally
        {
            _isOpening = false;
        }

        OpenWaiting();
    }

    /// <summary>Preparing a project takes minutes, and a folder that was let go of here would seem to have gone nowhere.</summary>
    private void SayTheyWait()
    {
        // Reading the list is over before anybody has read this.
        if (!IsBusy && !_isOpening)
        {
            return;
        }

        var text = Strings.Format(
            nameof(Strings.Projects_FolderWaits), string.Join(Strings.Install_Comma, _folders.SelectMany(waiting => waiting).Select(folder => $"\u200E{FolderNameOf(folder)}\u200E")));

        // Beside what is going on, whose own messages come later and take its place.
        if (Selected is { Making: { } making })
        {
            making.Note = text;
        }
        else if (Selected is { } open)
        {
            open.Notice = text;
        }
        else
        {
            PageNotice = text;
        }
    }

    private async Task OpenOneAsync(string folder)
    {
        if (RowOf(folder) is { } listed)
        {
            Selected = listed;
            return;
        }

        // Such as the folder with the first page of a project that is here: as a project of its own it would not run.
        if (Projects.FirstOrDefault(row => IsInside(folder, row.Location)) is { } around)
        {
            switch (_dialogs.Choose(new DialogContent(
                Strings.Format(nameof(Strings.Projects_Inside_Title), around.Name),
                Strings.Format(nameof(Strings.Projects_Inside_Message), $"\u200E{FolderNameOf(folder)}\u200E", around.Name),
                Strings.Format(nameof(Strings.Projects_Inside_Open), around.Name),
                Strings.Common_Cancel,
                IsDestructive: false,
                AlternativeLabel: Strings.Projects_Inside_Add)).Answer)
            {
                case DialogAnswer.Confirmed:
                    Selected = around;
                    return;

                case DialogAnswer.Alternative:
                    break;

                default:
                    return;
            }
        }

        var found = await _projects.IdentifyTypeAsync(folder).ConfigureAwait(true);

        if (found.Type is { } type)
        {
            await AddAsync(new ProjectRegistrationRequest { Name = FolderNameOf(folder), Location = folder, Type = type }, CancellationToken.None)
                .ConfigureAwait(true);
            return;
        }

        if (!found.RequiresManualSelection)
        {
            StatusMessage = found.Problems.Count > 0 ? ProblemText.Describe(found.Problems[0]) : Strings.Projects_RegisterFailed;
            return;
        }

        // No project itself. It may be the folder that holds them all.
        if (await _projects.FindInsideAsync(folder).ConfigureAwait(true) is { Count: > 0 } inside)
        {
            await AddAllAsync(inside).ConfigureAwait(true);
            return;
        }

        // Nobody can tell what it is but the user.
        ShowAdding();
        NewProjectLocation = folder;
    }

    private static bool IsInside(string folder, string project) =>
        folder.StartsWith(project.TrimEnd('\\', '/') + '\\', StringComparison.OrdinalIgnoreCase) && folder.TrimEnd('\\', '/').Length > project.TrimEnd('\\', '/').Length;

    private ProjectListItem? RowOf(string folder) => Projects.FirstOrDefault(row =>
        string.Equals(row.Location.TrimEnd('\\', '/'), folder.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase));

    /// <summary>Adds several, after asking. None is started: ten at once is not what somebody wants who shows where their projects are.</summary>
    private async Task AddAllAsync(IReadOnlyList<ProjectTypeIdentification> found)
    {
        if (found.Count == 0)
        {
            StatusMessage = Strings.Projects_AddAll_None;
            return;
        }

        var names = found.Take(MostNamed).Select(project => $"• \u200E{FolderNameOf(project.Location)}\u200E ({project.TypeName})").ToList();

        if (found.Count > MostNamed)
        {
            names.Add(Strings.Format(nameof(Strings.Projects_AddAll_More), found.Count - MostNamed));
        }

        if (!_dialogs.Ask(new DialogContent(
            Strings.Projects_AddAll_Title,
            $"{string.Join(Environment.NewLine, names)}{Environment.NewLine}{Environment.NewLine}{Strings.Projects_AddAll_Message}",
            Strings.Format(nameof(Strings.Projects_AddAll_Confirm), found.Count),
            Strings.Common_Cancel,
            IsDestructive: false)))
        {
            return;
        }

        IsBusy = true;
        About(null);
        var (added, failed) = (0, string.Empty);

        try
        {
            foreach (var project in found)
            {
                var result = await _projects.RegisterAsync(new ProjectRegistrationRequest
                {
                    Name = FolderNameOf(project.Location), Location = project.Location, Type = project.Type!.Value,
                }).ConfigureAwait(true);

                if (result.Value is not { } registered)
                {
                    failed = result.Problems.Count > 0 ? ProblemText.Describe(result.Problems[0]) : Strings.Projects_RegisterFailed;
                    continue;
                }

                added++;

                // One that says what it runs on is given that when it is prepared.
                if (await _blueprints.ReadAsync(registered.Location, CancellationToken.None).ConfigureAwait(true) is null)
                {
                    await _setup.SetUpAsync(registered.Id).ConfigureAwait(true);
                }
            }
        }
        finally
        {
            IsBusy = false;
        }

        await LoadAsync(CancellationToken.None).ConfigureAwait(true);
        NoticeMessage = added > 0 ? Strings.Format(nameof(Strings.Projects_AddAll_Done), added) : string.Empty;
        StatusMessage = failed;
    }

    /// <summary>
    /// Adds a Project, gives it what it runs on, starts it and opens its site. One that lacks something here is only
    /// shown, with the button that brings it.
    /// </summary>
    /// <returns>Whether it is on the list now.</returns>
    private async Task<bool> AddAsync(ProjectRegistrationRequest request, CancellationToken cancellationToken)
    {
        IsBusy = true;
        About(null);
        ProjectListItem? ready = null;
        string? environment = null;

        try
        {
            var result = await _projects.RegisterAsync(request, cancellationToken).ConfigureAwait(true);

            if (result.Value is not { } project)
            {
                StatusMessage = result.Problems.Count > 0
                    ? ProblemText.Describe(result.Problems[0])
                    : Strings.Projects_RegisterFailed;

                return false;
            }

            ClearForm();
            IsAdding = false;

            // One that says what it runs on is not given something else first.
            if (await _blueprints.ReadAsync(project.Location, cancellationToken).ConfigureAwait(true) is { Packages.Count: > 0 } described)
            {
                await LoadAsync(cancellationToken).ConfigureAwait(true);

                Selected = Projects.FirstOrDefault(p => p.Id == project.Id);
                _subject = project.Id;
                NoticeMessage = Strings.Format(nameof(Strings.Projects_Blueprint_Found), Listing(described));
                return true;
            }

            var setUp = await _setup.SetUpAsync(project.Id, cancellationToken).ConfigureAwait(true);

            await LoadAsync(cancellationToken).ConfigureAwait(true);

            Selected = Projects.FirstOrDefault(p => p.Id == project.Id);
            await Looking.ConfigureAwait(true);

            // What has to be installed is among what it lacks, and brought with the rest.
            if (setUp.IsSuccess && Selected is { CanBuild: true })
            {
                return true;
            }

            environment = setUp.Value is { Missing.Count: 0 } ? setUp.Value.EnvironmentName : null;
            ready = Selected is { IsNotReady: false, Readiness: null or { IsKnown: true } } && environment is not null ? Selected : null;

            if (ready is null)
            {
                await ReportAsync(project.Id, project.Name, setUp).ConfigureAwait(true);
            }
        }
        catch (OperationCanceledException)
        {
            // The user stopped it.
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "A project could not be registered");
            StatusMessage = Strings.Projects_RegisterFailed;
        }
        finally
        {
            IsBusy = false;
        }

        if (ready is not null)
        {
            await StartAndOpenAsync(ready, cancellationToken).ConfigureAwait(true);

            // What the start itself has to say goes first.
            if (StatusMessage.Length == 0 && NoticeMessage.Length == 0)
            {
                // A server that was off could not be asked before. What nobody could look at even now is said.
                var unseen = Projects.FirstOrDefault(row => row.Id == ready.Id)?.Readiness?.Unseen ?? [];
                _subject = ready.Id;
                NoticeMessage = string.Join(' ', unseen
                    .Select(ReadinessText.Describe)
                    .Prepend(Strings.Format(nameof(Strings.Projects_AddedAndStarted), ready.Name, environment)));
            }
        }

        return true;
    }

    /// <summary>Starts a Project and shows its site, for one that has just come here.</summary>
    private async Task StartAndOpenAsync(ProjectListItem row, CancellationToken cancellationToken)
    {
        await StartAsync(row, cancellationToken).ConfigureAwait(true);

        // Read again, because starting reads the list again. Its database may be missing, which only shows now that
        // the server runs, and its first page would be an error.
        if (await LookedAtAsync(row.Id).ConfigureAwait(true) is { IsRunning: true, IsNotReady: false, Address: { } address })
        {
            _dialogs.OpenPage(address);
        }
    }

    // ----- its name and its kind, which can be changed at any time -------------------------

    /// <summary>The kinds by the names people know, and "Other" at the end.</summary>
    public ObservableCollection<KindChoice> KindChoices { get; } = [];

    private void ShowKinds()
    {
        KindChoice[] kinds = [.. _kinds.Values.Select(kind => new KindChoice(kind.Type.Value, kind.Name)), new KindChoice(OtherType, Strings.Projects_Kind_Other)];

        if (!kinds.SequenceEqual(KindChoices))
        {
            KindChoices.Clear();
            kinds.ToList().ForEach(KindChoices.Add);
            OnPropertyChanged(nameof(NewKind));
        }
    }

    /// <summary>The kind in the list, or "Other" for one that is in none.</summary>
    private KindChoice? ChoiceOf(string type) => type.Length == 0 ? null
        : KindChoices.FirstOrDefault(kind => kind.Type == type) ?? KindChoices.LastOrDefault();

    /// <summary>What the form that adds a folder will say it is.</summary>
    public KindChoice? NewKind
    {
        get => ChoiceOf(NewProjectType);
        set => NewProjectType = value?.Type ?? NewProjectType;
    }

    partial void OnNewProjectTypeChanged(string value) => OnPropertyChanged(nameof(NewKind));

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OffersIdentity))]
    [NotifyCanExecuteChangedFor(nameof(SaveIdentityCommand))]
    private string editedName = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OffersIdentity))]
    [NotifyCanExecuteChangedFor(nameof(SaveIdentityCommand))]
    private KindChoice? editedKind;

    /// <summary>Whether another name or another kind stands there than the Project has.</summary>
    public bool OffersIdentity => Selected is { } project && EditedName.Trim().Length > 0 &&
        (EditedName.Trim() != project.Name || (EditedKind is not null && EditedKind != ChoiceOf(project.Type)));

    private bool CanSaveIdentity => CanActOnSelected && OffersIdentity;

    /// <summary>What the fields show is the open Project's. While it stays the same one, what is being typed is not touched.</summary>
    private void ShowIdentity(ProjectListItem? project)
    {
        (EditedName, EditedKind) = (project?.Name ?? string.Empty, project is null ? null : ChoiceOf(project.Type));
        OnPropertyChanged(nameof(OffersIdentity));
    }

    /// <summary>
    /// Gives it the name and the kind that were typed. Another kind can run on something else, and one that runs is
    /// started again, because its address follows from its name.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanSaveIdentity))]
    private async Task SaveIdentityAsync()
    {
        if (Selected is not { } project)
        {
            return;
        }

        // The kind of one that was typed long ago is kept as long as "Other" stays chosen.
        var isOtherKind = EditedKind is { } chosen && chosen != ChoiceOf(project.Type);

        if (!ProjectType.TryCreate(isOtherKind ? EditedKind!.Type : project.Type, out var type))
        {
            return;
        }

        var wasRunning = project.IsRunning;
        OperationResult? changed = null;
        OperationResult<ProjectEnvironmentOutcome>? setUp = null;
        IsBusy = true;
        About(project.Id);

        try
        {
            using var showing = project.Showing(Strings.Projects_Changing);

            if (wasRunning)
            {
                // By its old name, or its old address would go on answering.
                await _sharing.StopAsync(project.Id).ConfigureAwait(true);
                await _projects.StopAsync(project.Id).ConfigureAwait(true);
            }

            changed = await _projects.ChangeAsync(project.Id, EditedName.Trim(), type.Value).ConfigureAwait(true);

            if (changed.IsSuccess && isOtherKind)
            {
                setUp = await _setup.ChooseAgainAsync(project.Id).ConfigureAwait(true);
            }
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "{Project} could not be changed", project.Id.Value);
        }
        finally
        {
            IsBusy = false;
        }

        await LoadAsync(CancellationToken.None).ConfigureAwait(true);
        _subject = project.Id;

        if (changed is not { IsSuccess: true })
        {
            StatusMessage = changed is null ? Strings.Projects_ChangeFailed : OperationText.Describe(changed, Strings.Projects_ChangeFailed);
        }
        else if (setUp is { Value: not { Missing.Count: 0 } })
        {
            await ReportAsync(project.Id, EditedName.Trim(), setUp).ConfigureAwait(true);
        }

        if (wasRunning && StatusMessage.Length == 0 && Projects.FirstOrDefault(row => row.Id == project.Id) is { } row)
        {
            await StartAsync(row, CancellationToken.None).ConfigureAwait(true);
        }
    }
}

/// <summary>One kind of Project in a list.</summary>
public sealed record KindChoice(string Type, string Name)
{
    /// <summary>What a list without a template, and a screen reader, says for it.</summary>
    public override string ToString() => Name;
}
