using DevServer.App.Resources;
using DevServer.App.Services;
using DevServer.App.ViewModels;
using DevServer.Core.Abstractions;
using DevServer.Core.Capabilities;
using DevServer.Core.Domain;
using DevServer.Core.Modules.ProjectManager;
using DevServer.Core.Results;
using DevServer.Tests.Support;
using Xunit;

namespace DevServer.Tests.Presentation;

/// <summary>
/// The Projects page as one thing at a time, and how it keeps up with what goes on without it (CR-88).
/// </summary>
public sealed class ProjectPageTests : IDisposable
{
    private readonly TestTime _time = new();
    private readonly ProjectActivity _activity;
    private readonly LiveProjects _live;
    private readonly FakeProjectOperations _projects = new() { FilesGo = true };
    private readonly FakeProjectCreator _creator = new();
    private readonly FakeDialogService _dialogs = new() { ConfirmResult = true };

    /// <summary>How the making ends, whenever the test says so.</summary>
    private TaskCompletionSource<OperationResult<NewProject>> _ends = new();

    public ProjectPageTests()
    {
        _activity = new ProjectActivity(_time);
        _live = new LiveProjects(_activity, null, _time);
    }

    public void Dispose() => _live.Dispose();

    /// <summary>What is posted is done at once, as if the user interface had nothing else to do.</summary>
    private sealed class AtOnce : SynchronizationContext
    {
        public override void Post(SendOrPostCallback d, object? state) => d(state);
    }

    private Project Add(string name)
    {
        var project = ProjectsViewModelTests.SampleProject(name);
        _projects.With(project);
        _projects.AssignEnvironmentAsync(project.Id, EnvironmentId.New());
        return project;
    }

    private ProjectsViewModel Page(
        FakeProjectSites? sites = null, FakeProjectProcesses? processes = null, FakeProjectEnvironmentSetup? setup = null,
        FakePackageIndexSource? packages = null, FakeEnvironmentOperations? environments = null, FakeProjectImporter? importer = null)
    {
        SynchronizationContext.SetSynchronizationContext(new AtOnce());
        _creator.Making = MakeAsync;

        return ProjectsViewModelTests.Screen(
            _projects, environments, _dialogs, sites, setup, creator: _creator, processes: processes, importer: importer, live: _live, packages: packages);
    }

    /// <summary>A page that is on the screen, as its view brings it there.</summary>
    private static async Task<ProjectsViewModel> ShownAsync(ProjectsViewModel page)
    {
        page.AttachForms();
        page.Attach();
        await page.LoadCommand.ExecuteAsync(null);
        return page;
    }

    /// <summary>The page is left, as its view leaves it.</summary>
    private static void Leave(ProjectsViewModel page)
    {
        page.Detach();
        page.DetachForms();
    }

    /// <summary>What the real one does with everybody else, without its programs.</summary>
    private async Task<OperationResult<NewProject>> MakeAsync(
        NewProjectRequest request, IProgress<NewProjectProgress>? progress, CancellationToken cancellationToken)
    {
        using var job = _activity.Begin(ProjectJobKind.Make, request.Name, cancellationToken: cancellationToken);
        job.Reaches(ProjectJobStep.Preparing);

        var project = Add(request.Name);
        job.Concerns(project.Id);
        _projects.Unfinished.Add(project.Id);
        progress?.Report(new NewProjectProgress(NewProjectStage.Preparing, Project: project.Id));
        job.Reaches(ProjectJobStep.Files);

        _ends = new TaskCompletionSource<OperationResult<NewProject>>();
        using var stopping = job.Token.Register(() => _ends.TrySetResult(OperationResult<NewProject>.Cancelled()));
        var ended = await _ends.Task;

        if (!ended.IsSuccess)
        {
            job.Reaches(ProjectJobStep.TakingAway);
            _projects.TakeAway(project.Id);
            return ended;
        }

        _projects.Unfinished.Remove(project.Id);
        return OperationResult<NewProject>.Success(new NewProject { Project = project });
    }

    private void Finish() => _ends.SetResult(OperationResult<NewProject>.Success(new NewProject()));

    private void Fail() => _ends.SetResult(OperationResult<NewProject>.Failure(Problem.Error(ProblemCodes.ProjectWorkFailed, "npm", "no network")));

    private static Task CreateAsync(ProjectsViewModel page, string name)
    {
        page.ShowNewCommand.Execute(null);
        page.New.Name = name;
        return page.New.CreateCommand.ExecuteAsync(null);
    }

    // ----- one thing at a time ---------------------------------------------------------

    [Fact]
    public async Task Each_thing_has_the_page_for_itself_and_back_leads_to_the_list()
    {
        Add("shop");
        var page = await ShownAsync(Page());
        Assert.Equal((ProjectsMode.List, null), (page.Mode, page.Selected));

        page.OpenCommand.Execute(page.Projects[0]);
        Assert.Equal(ProjectsMode.Project, page.Mode);
        page.BackCommand.Execute(null);
        Assert.Equal((ProjectsMode.List, null), (page.Mode, page.Selected));

        foreach (var (show, mode) in new[]
        {
            (page.ShowNewCommand, ProjectsMode.New), ((System.Windows.Input.ICommand)page.ShowAddingCommand, ProjectsMode.Folder), (page.ShowImportCommand, ProjectsMode.Import),
        })
        {
            // Also from a project's own page, and out of another form.
            page.OpenCommand.Execute(page.Projects[0]);
            page.ShowAddingCommand.Execute(null);
            show.Execute(null);
            Assert.Equal(mode, page.Mode);

            page.BackCommand.Execute(null);
            Assert.Equal(ProjectsMode.List, page.Mode);
        }
    }

    [Fact]
    public async Task What_was_said_on_a_projects_page_is_over_when_it_is_left()
    {
        Add("shop");
        _projects.StartRefusal = Problem.Error(ProblemCodes.ServicePortInUse);
        var page = await ShownAsync(Page());
        page.OpenCommand.Execute(page.Projects[0]);
        await page.StartCommand.ExecuteAsync(null);
        Assert.NotEmpty(page.Selected!.Failure);

        page.BackCommand.Execute(null);
        Assert.Empty(page.Projects[0].Failure);
    }

    // ----- one that is being made ------------------------------------------------------

    [Fact]
    public async Task A_page_that_is_opened_later_shows_what_is_being_made_and_offers_nothing_that_needs_it_finished()
    {
        // What a user met: the page was opened again while a Project was made, called it stopped and offered to
        // start it. Its program said that there was no application there (CR-88).
        var project = Add("shop");
        var job = _activity.Begin(ProjectJobKind.Make, "shop");
        job.Concerns(project.Id);
        _projects.Unfinished.Add(project.Id);
        job.Reaches(ProjectJobStep.Preparing);
        _time.Now += TimeSpan.FromSeconds(2);
        job.Reaches(ProjectJobStep.Files, "npm install");
        _time.Now += TimeSpan.FromSeconds(60);

        var page = await ShownAsync(Page(new FakeProjectSites { Addresses = { [project.Id] = new Uri("https://shop.test/") } }));
        var row = Assert.Single(page.Projects);

        Assert.Equal((true, false, false, false), (row.IsMaking, row.IsUnfinished, row.IsReady, row.CanBeStarted));
        Assert.Equal(Strings.Format(nameof(Strings.Projects_Making_Status), row.Making!.Elapsed), row.Status);
        Assert.Equal((Strings.Projects_Step_Files, "npm install"), (row.Making.Now, row.Making.Detail));

        page.OpenCommand.Execute(row);
        System.Windows.Input.ICommand[] useless =
        [
            page.StartCommand, page.StopCommand, page.RestartCommand, page.ShareCommand, page.OpenSiteCommand, page.OpenTerminalCommand,
            page.SaveBlueprintCommand, page.BuildCommand, page.RemoveCommand, page.VerifyCommand, page.AssignEnvironmentCommand,
            page.ChoosePublicFolderCommand, page.FindPublicFolderCommand, page.MakeAgainCommand, page.RemoveUnfinishedCommand,
        ];
        Assert.All(useless, command => Assert.False(command.CanExecute(row)));
        Assert.True(page.StopMakingCommand.CanExecute(row));

        // It goes on while somebody looks at it.
        var elapsed = row.Making.Elapsed;
        _time.Pass(TimeSpan.FromSeconds(1));
        Assert.NotEqual(elapsed, row.Making.Elapsed);

        _projects.Unfinished.Remove(project.Id);
        job.Dispose();
        Assert.Same(row, page.Selected);
        Assert.Equal((null, true, true), (row.Making, row.IsReady, row.CanBeStarted));
        Assert.True(page.StartCommand.CanExecute(row));
    }

    [Fact]
    public async Task What_the_form_begins_is_shown_on_its_own_page_and_then_started_and_opened()
    {
        var sites = new FakeProjectSites();
        var page = await ShownAsync(Page(sites));

        var making = CreateAsync(page, "shop");
        Assert.Equal((ProjectsMode.Project, "shop", true), (page.Mode, page.Selected?.Name, page.Selected?.IsMaking));
        Assert.Empty(_projects.Operations);

        sites.Addresses[page.Selected!.Id] = new Uri("https://shop.test/");
        Finish();
        await making;

        Assert.Equal((ProjectsMode.Project, "shop", true, false), (page.Mode, page.Selected?.Name, page.Selected?.IsRunning, page.Selected?.IsMaking));
        Assert.Equal(new Uri("https://shop.test/"), Assert.Single(_dialogs.OpenedPages));
        Assert.Single(_projects.Operations);
    }

    [Fact]
    public async Task Whoever_went_on_with_something_else_is_left_there()
    {
        Add("blog");
        var page = await ShownAsync(Page());
        var making = CreateAsync(page, "shop");
        page.BackCommand.Execute(null);
        page.OpenCommand.Execute(page.Projects.Single(row => row.Name == "blog"));

        Finish();
        await making;

        Assert.Equal("blog", page.Selected?.Name);
        Assert.True(page.Projects.Single(row => row.Name == "shop").IsRunning);
    }

    [Fact]
    public async Task A_failure_opens_the_form_again_with_what_was_typed_and_the_reason()
    {
        var page = await ShownAsync(Page());
        var making = CreateAsync(page, "shop");

        Fail();
        await making;

        Assert.Equal((ProjectsMode.New, "shop"), (page.Mode, page.New.Name));
        Assert.Equal((Strings.NewProject_ProgramFailed, "no network"), (page.New.Failure, page.New.FailureDetail));
        Assert.Empty(page.Projects);

        // Somebody who is doing something else here is told, and not taken there.
        var again = page.New.CreateCommand.ExecuteAsync(null);
        page.ShowAddingCommand.Execute(null);
        Fail();
        await again;
        Assert.Equal(ProjectsMode.Folder, page.Mode);
        Assert.Equal(Strings.Format(nameof(Strings.NewProject_FailedElsewhere), "shop", Strings.Get("Problem_ProjectWorkFailed")), page.StatusMessage);

        // And finds it all in the form.
        page.ShowNewCommand.Execute(null);
        Assert.Equal(("shop", "no network"), (page.New.Name, page.New.FailureDetail));
        page.BackCommand.Execute(null);
        page.ShowNewCommand.Execute(null);
        Assert.Equal((string.Empty, string.Empty, string.Empty), (page.New.Name, page.New.Failure, page.New.FailureDetail));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_next_page_takes_over_what_the_one_before_it_began(bool succeeds)
    {
        var sites = new FakeProjectSites();
        var first = await ShownAsync(Page(sites));
        var making = CreateAsync(first, "shop");
        sites.Addresses[first.Selected!.Id] = new Uri("https://shop.test/");
        Leave(first);

        var second = await ShownAsync(Page(sites));
        Assert.Same(first.New, second.New);
        Assert.Null(_live.Forms);
        Assert.Equal((ProjectsMode.List, true), (second.Mode, Assert.Single(second.Projects).IsMaking));

        if (succeeds)
        {
            Finish();
            await making;

            // Once, and not by both of them.
            Assert.Single(_projects.Operations);
            Assert.Single(_dialogs.OpenedPages);
            Assert.True(second.Projects[0].IsRunning);
        }
        else
        {
            second.OpenCommand.Execute(second.Projects[0]);
            Fail();
            await making;
            Assert.Equal((ProjectsMode.New, "no network"), (second.Mode, second.New.FailureDetail));
        }
    }

    [Fact]
    public async Task It_is_started_and_opened_while_no_page_shows_it()
    {
        var sites = new FakeProjectSites();
        var page = await ShownAsync(Page(sites));
        var making = CreateAsync(page, "shop");
        sites.Addresses[page.Selected!.Id] = new Uri("https://shop.test/");
        Leave(page);

        Finish();
        await making;

        Assert.Single(_projects.Operations);
        Assert.Single(_dialogs.OpenedPages);

        // What is left of the form has nothing to say any more.
        var next = Page(sites);
        next.ShowNewCommand.Execute(null);
        next.AttachForms();
        Assert.Equal(ProjectsMode.New, next.Mode);
        Assert.NotSame(page.New, next.New);
    }

    [Fact]
    public async Task Asking_for_another_one_meanwhile_shows_the_first_and_says_why()
    {
        // The form is in use. Its cancel button would have stopped what it makes, without a question.
        var page = await ShownAsync(Page());
        var making = CreateAsync(page, "shop");
        page.BackCommand.Execute(null);

        await page.ShowNewCommand.ExecuteAsync(null);
        Assert.Equal((ProjectsMode.Project, "shop"), (page.Mode, page.Selected?.Name));
        Assert.Equal(Strings.Projects_Making_OneAtATime, page.Selected!.Making!.Note);

        // The same from the overview, which opens a page of its own for it.
        Leave(page);
        var next = Page();
        next.ShowNewCommand.Execute(null);
        await ShownAsync(next);
        Assert.Equal((ProjectsMode.Project, "shop"), (next.Mode, next.Selected?.Name));
        Assert.Equal(Strings.Projects_Making_OneAtATime, next.Selected!.Making!.Note);

        Finish();
        await making;
    }

    [Fact]
    public async Task Stopping_it_is_asked_about_and_then_nothing_of_it_is_left()
    {
        var page = await ShownAsync(Page());
        var making = CreateAsync(page, "shop");
        var row = page.Selected!;

        _dialogs.ConfirmResult = false;
        page.StopMakingCommand.Execute(row);
        Assert.False(making.IsCompleted);
        Assert.Contains("shop", Assert.Single(_dialogs.Questions));

        _dialogs.ConfirmResult = true;
        page.StopMakingCommand.Execute(row);
        await making;

        Assert.Empty(page.Projects);
        Assert.Equal((ProjectsMode.List, null, string.Empty), (page.Mode, page.Selected, page.StatusMessage));
        Assert.Empty(_projects.Operations);
    }

    // ----- one that was never finished -------------------------------------------------

    [Fact]
    public async Task One_that_was_left_unfinished_is_made_again_with_the_same_answers()
    {
        var left = Add("shop") with { Type = _creator.Kinds[1].Type };
        _projects.TakeAway(left.Id);
        _projects.With(left);
        _projects.Unfinished.Add(left.Id);
        var page = await ShownAsync(Page());
        var row = page.Projects[0];

        Assert.Equal((true, false, Strings.Projects_Unfinished_Status), (row.IsUnfinished, row.CanBeStarted, row.Status));
        Assert.False(page.StartCommand.CanExecute(row));
        Assert.True(page.RemoveUnfinishedCommand.CanExecute(row));

        page.OpenCommand.Execute(row);
        var making = page.MakeAgainCommand.ExecuteAsync(row);

        Assert.Equal(("shop", @"D:\work", left.Type), (_creator.Asked!.Name, _creator.Asked.Parent, _creator.Asked.Type));
        Assert.Equal((ProjectsMode.Project, true), (page.Mode, page.Selected?.IsMaking));
        Assert.NotEqual(left.Id, page.Selected!.Id);

        Finish();
        await making;
        Assert.True(Assert.Single(page.Projects).IsRunning);
    }

    [Fact]
    public async Task Nothing_is_made_again_before_what_is_left_is_gone()
    {
        var left = Add("shop");
        _projects.Unfinished.Add(left.Id);
        _projects.RemoveCancelled = true;
        var page = await ShownAsync(Page());

        await page.MakeAgainCommand.ExecuteAsync(page.Projects[0]);
        Assert.Null(_creator.Asked);
        Assert.Equal(Strings.Projects_Unfinished_Status, Assert.Single(page.Projects).Status);

        // The user keeps the files: only its row goes, and its folder is not taken for a new one.
        _projects.RemoveCancelled = false;
        _projects.FilesGo = false;
        await page.MakeAgainCommand.ExecuteAsync(page.Projects[0]);
        Assert.Null(_creator.Asked);
        Assert.Equal((0, string.Empty), (page.Projects.Count, page.StatusMessage));
        _projects.FilesGo = true;
        _projects.With(left);
        await page.LoadCommand.ExecuteAsync(null);

        // Nor while another one is made: this one would be gone, and nothing would come.
        var making = CreateAsync(page, "blog");
        var row = page.Projects.Single(entry => entry.Name == "shop");
        Assert.False(page.MakeAgainCommand.CanExecute(row));
        Finish();
        await making;
        Assert.True(page.MakeAgainCommand.CanExecute(row));

        // A kind that is no longer offered is left to the user, and never taken for another one.
        _projects.RemoveCancelled = false;
        await page.MakeAgainCommand.ExecuteAsync(row);
        Assert.Equal(("blog", ProjectsMode.New, "shop", null), (_creator.Asked!.Name, page.Mode, page.New.Name, page.New.Kind));
    }

    [Fact]
    public async Task One_that_was_left_unfinished_can_be_removed()
    {
        _projects.Unfinished.Add(Add("shop").Id);
        var page = await ShownAsync(Page());
        page.OpenCommand.Execute(page.Projects[0]);

        await page.RemoveUnfinishedCommand.ExecuteAsync(page.Selected);

        Assert.Equal((ProjectsMode.List, true), (page.Mode, page.IsEmpty));
    }

    // ----- what others do --------------------------------------------------------------

    [Fact]
    public async Task What_another_page_starts_is_shown_and_cannot_be_started_twice()
    {
        var project = Add("shop");
        var page = await ShownAsync(Page());
        var row = page.Projects[0];

        using (_activity.Begin(ProjectJobKind.Start, "shop", project.Id))
        {
            Assert.Equal((true, Strings.Services_Starting, false), (row.IsAtWork, row.Status, page.StartCommand.CanExecute(row)));
            _projects.Elsewhere(project.Id, running: true);
        }

        Assert.Equal((false, true, true), (row.IsAtWork, row.IsRunning, page.StopCommand.CanExecute(row)));
    }

    [Fact]
    public async Task A_look_follows_what_others_did_and_takes_back_a_failure_that_is_over()
    {
        var shop = Add("shop");
        _projects.StartRefusal = Problem.Error(ProblemCodes.ProjectProcessFailed, "app", "no application found");
        var page = await ShownAsync(Page());
        page.OpenCommand.Execute(page.Projects[0]);
        await page.StartCommand.ExecuteAsync(null);
        var row = page.Selected!;
        Assert.Contains("no application found", row.Failure);

        // Still true.
        await page.LookAgainAsync();
        Assert.Contains("no application found", row.Failure);

        _projects.Elsewhere(shop.Id, running: true);
        await page.LookAgainAsync();
        Assert.Equal((true, string.Empty, row), (row.IsRunning, row.Failure, page.Selected));
        Assert.Equal(Strings.Format(nameof(Strings.Services_Summary), 1, 1), page.Summary);

        _projects.Elsewhere(shop.Id, running: false);
        Add("blog");
        await page.LookAgainAsync();
        await page.LookAgainAsync();
        Assert.Equal((false, 2, row), (row.IsRunning, page.Projects.Count, page.Selected));

        _projects.TakeAway(shop.Id);
        await page.LookAgainAsync();
        Assert.Equal(("blog", ProjectsMode.List), (Assert.Single(page.Projects).Name, page.Mode));
    }

    [Fact]
    public async Task A_look_changes_nothing_that_the_user_is_changing()
    {
        var project = Add("shop");
        var environments = new FakeEnvironmentOperations();
        var used = (await environments.CreateAsync(new() { Name = "in use" })).Value!;
        await environments.CreateAsync(new() { Name = "other" });
        await _projects.AssignEnvironmentAsync(project.Id, used.Id);
        var processes = new FakeProjectProcesses { Processes = { new ProjectProcess { Id = "app", Command = "npm run dev", IsOn = true } }, Port = 5173 };
        var page = await ShownAsync(Page(environments: environments, processes: processes));
        page.OpenCommand.Execute(page.Projects[0]);
        await page.ShowingProcesses;

        page.SelectedEnvironmentToAssign = page.AvailableEnvironments.Single(option => option.Name == "other");
        page.Processes.EditCommand.Execute(page.Processes.Items[0]);
        page.Processes.Items[0].Text = "npm run other";
        page.Processes.Port = "5200";

        // Read again as a whole, because another page did something.
        _projects.Elsewhere(project.Id, running: true);
        _activity.Begin(ProjectJobKind.Restart, "shop", project.Id).Dispose();
        await page.ShowingProcesses;

        Assert.True(page.Selected!.IsRunning);
        Assert.Equal("other", page.SelectedEnvironmentToAssign?.Name);
        Assert.True(page.OffersEnvironment);
        Assert.Equal((true, "npm run other", "5200"), (page.Processes.Items[0].IsEditing, page.Processes.Items[0].Text, page.Processes.Port));
    }

    // ----- a project's own page --------------------------------------------------------

    [Fact]
    public async Task What_it_runs_on_is_listed_by_name_with_the_versions_to_choose_from()
    {
        var project = Add("shop");
        var environments = new FakeEnvironmentOperations().With(new()
        {
            Id = EnvironmentId.New(), Name = "All", CreatedAt = DateTimeOffset.UnixEpoch,
            Supplies = [new() { PackageId = Id("runtime"), Version = "8.5" }, new() { PackageId = Id("web"), Version = "1.0" }],
        });
        await _projects.AssignEnvironmentAsync(project.Id, environments.Created[0].Id);
        var setup = new FakeProjectEnvironmentSetup
        {
            Runtime = new ProjectRuntime { PackageId = Id("runtime"), Name = "Runtime", Version = "8.5", Installed = ["8.5", "8.4"] },
            Unused = new ProjectRuntime { PackageId = Id("node"), Name = "Node", Version = null, Installed = ["24"] },
        };
        var packages = new FakePackageIndexSource { Packages = [FakePackageIndexSource.Summary("web") with { Name = "The Web Server" }] };
        var page = await ShownAsync(Page(setup: setup, packages: packages, environments: environments));

        page.OpenCommand.Execute(page.Projects[0]);

        Assert.True(page.HasParts);
        Assert.Equal(
            [("runtime", "Runtime", "8.5", true), ("web", "The Web Server", "1.0", false), ("node", "Node", Strings.Projects_Runtime_None, true)],
            page.Parts.Select(part => (part.IconKey, part.Name, part.Version, part.HasChoice)));

        page.Parts[0].Choice!.Version = "8.4";
        await page.ChangingRuntime;
        Assert.Equal(["runtime 8.4"], setup.Used);
    }

    [Fact]
    public async Task The_log_of_a_program_that_ended_is_one_press_away()
    {
        Add("shop");
        _projects.StartNotice = Problem.Error(ProblemCodes.ProjectProcessFailed, "app", "it did not compile");
        var processes = new FakeProjectProcesses { Processes = { new ProjectProcess { Id = "app", Command = "npm run dev", IsOn = true } } };
        var page = await ShownAsync(Page(processes: processes));
        page.OpenCommand.Execute(page.Projects[0]);
        await page.StartCommand.ExecuteAsync(null);
        await page.ShowingProcesses;

        var row = page.Selected!;
        Assert.Contains("it did not compile", row.Failure);
        Assert.True(row.HasLog);
        page.OpenFailureLogCommand.Execute(row);
        Assert.Contains(ServiceName.ForProject(row.Id, "app").Value, Assert.Single(_dialogs.OpenedFiles));

        // Another failure has none.
        _projects.StartNotice = null;
        _projects.StartRefusal = Problem.Error(ProblemCodes.ServicePortInUse);
        await page.StartCommand.ExecuteAsync(row);
        Assert.NotEmpty(row.Failure);
        Assert.False(row.HasLog);
    }

    [Fact]
    public async Task The_address_is_copied()
    {
        var project = Add("shop");
        var page = await ShownAsync(Page(new FakeProjectSites { Addresses = { [project.Id] = new Uri("https://shop.test:8444/") } }));

        page.CopyAddressCommand.Execute(page.Projects[0]);

        Assert.Equal("https://shop.test:8444/", Assert.Single(_dialogs.Copied));
    }

    // ----- bringing them over ----------------------------------------------------------

    [Fact]
    public async Task What_is_being_brought_over_can_be_put_aside_and_found_again()
    {
        var importing = new TaskCompletionSource<OperationResult<ImportReport>>();
        var importer = new FakeProjectImporter { Importing = importing.Task };
        importer.Found.Add(ImportViewModelTests.Source("Old", @"C:\old"));
        var page = await ShownAsync(Page(importer: importer));
        await page.ShowImportCommand.ExecuteAsync(null);
        var working = page.Import.ImportCommand.ExecuteAsync(null);

        page.BackCommand.Execute(null);
        Assert.Equal((ProjectsMode.List, true), (page.Mode, page.IsImportAside));

        // Also by the page that comes after this one.
        Leave(page);
        var next = await ShownAsync(Page());
        Assert.Equal((ProjectsMode.List, true), (next.Mode, next.IsImportAside));
        next.ShowImportAgainCommand.Execute(null);
        Assert.Equal(ProjectsMode.Import, next.Mode);
        next.BackCommand.Execute(null);

        // What came of it is said in the form, which is shown to whoever is not doing anything else.
        importing.SetResult(OperationResult<ImportReport>.Success(new ImportReport()));
        await working;
        Assert.Equal((ProjectsMode.Import, false), (next.Mode, next.IsImportAside));
    }

    private static PackageId Id(string value) => PackageId.TryCreate(value, out var id) ? id.Value : default;
}
