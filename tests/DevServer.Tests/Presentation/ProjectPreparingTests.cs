using CommunityToolkit.Mvvm.ComponentModel;
using DevServer.App.Resources;
using DevServer.App.Services;
using DevServer.App.ViewModels;
using DevServer.Core.Abstractions;
using DevServer.Core.Capabilities;
using DevServer.Core.Domain;
using DevServer.Core.Modules.EnvironmentManager;
using DevServer.Core.Modules.ProjectManager;
using DevServer.Core.Results;
using DevServer.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DevServer.Tests.Presentation;

/// <summary>What the Projects page says about a project that came from elsewhere, and what its button does.</summary>
public sealed class ProjectPreparingTests
{
    private readonly FakeProjectOperations _projects = new();
    private readonly FakeDialogService _dialogs = new() { ConfirmResult = true };
    private readonly FakeProjectBlueprints _blueprints = new();
    private readonly Preparation _preparation = new();
    private readonly FakeProjectEnvironmentSetup _setup = new() { Outcome = new ProjectEnvironmentOutcome { EnvironmentName = "PHP 8.5" } };

    private static ProjectReadiness Lacking(params ProjectNeed[] needs) => new() { IsKnown = true, Needs = needs };

    private static readonly ProjectNeed Vendor = new(ProjectNeedKind.Folder, "vendor");

    private readonly FakeApprovalService _approval;

    public ProjectPreparingTests() => _approval = new FakeApprovalService(() => _dialogs.ConfirmResult);

    private ProjectsViewModel Page(INavigationService? navigation = null, LiveProjects? live = null) => ProjectsViewModelTests.Screen(
        _projects, dialogs: _dialogs, setup: _setup, blueprints: _blueprints, preparation: _preparation, navigation: navigation, live: live, approval: _approval);

    private async Task<(ProjectsViewModel Page, ProjectListItem Row)> OpenedAsync(INavigationService? navigation = null)
    {
        var project = ProjectsViewModelTests.SampleProject();
        _projects.With(project);
        await _projects.AssignEnvironmentAsync(project.Id, EnvironmentId.New());
        var page = Page(navigation);
        await page.LoadCommand.ExecuteAsync(null);
        page.OpenCommand.Execute(page.Projects[0]);
        return (page, page.Projects[0]);
    }

    private async Task<ProjectListItem> AddAsync(ProjectsViewModel page)
    {
        await page.LoadCommand.ExecuteAsync(null);
        page.NewProjectName = "shop";
        page.NewProjectLocation = @"D:\work\shop";
        page.NewProjectType = "sample-type";
        await page.RegisterCommand.ExecuteAsync(null);
        return Assert.Single(page.Projects);
    }

    [Fact]
    public async Task A_folder_that_lacks_something_is_not_called_ready_and_says_what()
    {
        _preparation.Said = Lacking(Vendor, new ProjectNeed(ProjectNeedKind.Settings, ".env"));

        var row = await AddAsync(Page());

        Assert.Equal((true, true, Strings.Projects_Prepare), (row.IsNotReady, row.CanBuild, row.BuildText));
        Assert.Equal(2, row.Needs.Count);
        Assert.Contains("vendor", row.Needs[0]);
        Assert.Equal((string.Empty, string.Empty), (row.Notice, row.Failure));
    }

    [Fact]
    public async Task What_has_to_be_installed_is_part_of_that_and_not_said_twice()
    {
        _setup.Outcome = new ProjectEnvironmentOutcome { Missing = [["nginx", "Apache"]] };
        _preparation.Said = Lacking(new ProjectNeed(ProjectNeedKind.Package, "nginx"));

        var row = await AddAsync(Page());

        Assert.Contains("nginx", Assert.Single(row.Needs));
        Assert.Empty(row.Failure);
    }

    [Fact]
    public async Task Ready_is_said_when_it_is_and_what_is_not_known_is_said_too()
    {
        var page = Page();
        Assert.Equal(Strings.Format(nameof(Strings.Projects_AddedAndStarted), "shop", "PHP 8.5"), (await AddAsync(page)).Notice);

        _projects.TakeAway(page.Projects[0].Id);
        _preparation.Said = new ProjectReadiness { IsKnown = false };
        Assert.Equal(Strings.Format(nameof(Strings.Projects_Added_Unknown), "shop", "PHP 8.5"), (await AddAsync(page)).Notice);

        _projects.TakeAway(page.Projects[0].Id);
        _preparation.Said = new ProjectReadiness { IsKnown = true, Unseen = [new ProjectNeed(ProjectNeedKind.DatabaseUnseen, "orders", CanBeBrought: false)] };
        var row = await AddAsync(page);
        Assert.Contains("orders", row.Notice);
        Assert.False(row.IsNotReady);
    }

    [Fact]
    public async Task Prepare_asks_whether_the_project_is_trusted_and_then_starts_it()
    {
        var pnpm = new ProjectNeed(ProjectNeedKind.Program, "pnpm", CanBeBrought: false, "npm install --global pnpm");
        _preparation.Said = Lacking(Vendor, pnpm);
        var (page, row) = await OpenedAsync();
        _dialogs.ConfirmResult = false;

        await page.BuildCommand.ExecuteAsync(row);
        Assert.Equal(0, _preparation.Prepared);

        // One question for everything it does, and it promises nothing it cannot do.
        var question = Assert.Single(_approval.Bundles);
        Assert.Equal(("ProjectPrepare", row.Name), (question.PurposeCode, question.Subject));
        Assert.Contains(question.Notes, note => note.Contains("vendor", StringComparison.Ordinal));
        Assert.DoesNotContain(question.Notes, note => note.Contains("pnpm", StringComparison.Ordinal));
        Assert.Empty(_dialogs.Questions);

        _dialogs.ConfirmResult = true;
        _preparation.Result = OperationResult<BlueprintOutcome>.Success(new BlueprintOutcome { EnvironmentName = "PHP 8.5", DatabaseMade = "orders" });
        await page.BuildCommand.ExecuteAsync(row);

        Assert.Equal((1, 0), (_preparation.Prepared, _blueprints.Built));
        Assert.Equal((true, false, false), (row.IsRunning, row.IsNotReady, row.IsBuilding));
        Assert.Contains("orders", row.Notice);
    }

    [Fact]
    public async Task What_only_the_user_can_bring_stays_on_the_page_and_nothing_is_started()
    {
        var pnpm = new ProjectNeed(ProjectNeedKind.Program, "pnpm", CanBeBrought: false, "npm install --global pnpm");
        _preparation.Said = Lacking(Vendor, pnpm);
        _preparation.After = Lacking(pnpm);
        var (page, row) = await OpenedAsync();

        await page.BuildCommand.ExecuteAsync(row);

        Assert.Equal((false, true, false), (row.IsRunning, row.IsNotReady, row.CanBuild));
        Assert.Contains("npm install --global pnpm", Assert.Single(row.Needs));
        Assert.False(page.BuildCommand.CanExecute(row));

        // It can be started all the same: the user may know better.
        Assert.True(page.StartCommand.CanExecute(row));
    }

    [Fact]
    public async Task A_failure_shows_the_programs_last_words_and_the_button_stays()
    {
        _preparation.Said = Lacking(Vendor);
        _preparation.Result = OperationResult<BlueprintOutcome>.Failure(Problem.Error(ProblemCodes.ProjectWorkFailed, "composer", "first\nno network"));
        var (page, row) = await OpenedAsync();

        await page.BuildCommand.ExecuteAsync(row);

        Assert.Contains("composer", row.Failure);
        Assert.Contains("no network", row.Failure);
        Assert.True(page.BuildCommand.CanExecute(row));
    }

    [Fact]
    public async Task One_with_a_file_that_is_met_is_prepared_as_any_other()
    {
        _blueprints.Blueprint = new ProjectBlueprint { Packages = [] };
        _blueprints.IsMet = true;
        _preparation.Said = Lacking(Vendor);
        var (page, row) = await OpenedAsync();

        Assert.Equal(Strings.Projects_Prepare, row.BuildText);
        await page.BuildCommand.ExecuteAsync(row);
        Assert.Equal((1, 0), (_preparation.Prepared, _blueprints.Built));

        _blueprints.IsMet = false;
        await page.LoadCommand.ExecuteAsync(null);
        Assert.Equal(Strings.Projects_Blueprint_Build, page.Projects[0].BuildText);
        await page.BuildCommand.ExecuteAsync(page.Projects[0]);
        Assert.Equal((1, 1), (_preparation.Prepared, _blueprints.Built));
    }

    [Fact]
    public async Task One_that_was_cut_short_cannot_be_started_and_is_never_made_again()
    {
        var project = ProjectsViewModelTests.SampleProject();
        _projects.With(project);
        _projects.HalfPrepared.Add(project.Id);
        _preparation.Said = Lacking(new ProjectNeed(ProjectNeedKind.Interrupted, "shop"));
        var page = Page();

        await page.LoadCommand.ExecuteAsync(null);

        var row = page.Projects[0];
        Assert.Equal((false, true, false, true), (row.IsUnfinished, row.IsReady, row.CanBeStarted, row.CanBuild));
        Assert.False(page.StartCommand.CanExecute(row));
        Assert.False(page.MakeAgainCommand.CanExecute(row));
        Assert.True(page.BuildCommand.CanExecute(row));
    }

    [Fact]
    public async Task What_the_user_brings_in_a_terminal_is_noticed()
    {
        _preparation.Said = Lacking(Vendor);
        var (page, row) = await OpenedAsync();

        await page.LookAgainAsync();
        Assert.True(row.IsNotReady);

        _preparation.Said = Lacking();
        await page.LookAgainAsync();
        Assert.False(page.Projects[0].IsNotReady);
    }

    // ----- what looking costs ----------------------------------------------------------------

    private Project[] With(int count) => [.. Enumerable.Range(1, count).Select(number =>
    {
        var project = ProjectsViewModelTests.SampleProject($"shop {number}");
        _projects.With(project);
        return project;
    })];

    [Fact]
    public async Task Only_what_can_be_seen_is_looked_at_and_the_rest_when_it_is()
    {
        var projects = With(8);
        _preparation.Said = Lacking(Vendor);
        var page = Page();
        page.Sees([]);

        await page.LoadCommand.ExecuteAsync(null);
        Assert.Equal((8, 0), (page.Projects.Count, _preparation.Looked.Count));

        page.Sees([page.Projects[0], page.Projects[1]]);
        await page.Looking;
        Assert.Equal([projects[0].Id, projects[1].Id], _preparation.Looked.ToHashSet());
        Assert.Equal([true, true, false], page.Projects.Take(3).Select(row => row.IsNotReady));

        // Scrolled by one: what was looked at is not looked at again.
        page.Sees([page.Projects[1], page.Projects[2]]);
        await page.Looking;
        Assert.Equal(3, _preparation.Looked.Count);

        // Its own page shows one, and covers the list.
        page.OpenCommand.Execute(page.Projects[7]);
        page.Sees([]);
        await page.Looking;
        Assert.Equal((4, projects[7].Id), (_preparation.Looked.Count, _preparation.Looked[3]));

        // Nothing changed, so nothing is asked, and the open one that lacks something costs no more than its files.
        page.BackCommand.Execute(null);
        page.Sees([page.Projects[0]]);
        await page.LookAgainAsync();
        Assert.Equal(4, _preparation.Looked.Count);
        Assert.Equal(1, _preparation.Forgotten);
    }

    [Fact]
    public async Task A_few_are_looked_at_at_a_time_and_the_list_does_not_wait_for_them()
    {
        With(9);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _preparation.Waits = () => gate.Task;
        var page = Page();

        var loading = page.LoadCommand.ExecuteAsync(null);
        await Task.Run(async () =>
        {
            while (_preparation.AtOnce < ProjectsViewModel.MostLooks)
            {
                await Task.Delay(5);
            }
        }).WaitAsync(TimeSpan.FromSeconds(30));

        Assert.Equal((9, true, true), (page.Projects.Count, page.IsIdle, page.HasLoaded));
        gate.SetResult();
        await loading;
        Assert.Equal((9, ProjectsViewModel.MostLooks), (_preparation.Looked.Count, _preparation.AtOnce));
    }

    [Fact]
    public async Task Started_by_somebody_else_it_is_looked_at_again()
    {
        var project = With(2)[0];
        var page = Page();
        await page.LoadCommand.ExecuteAsync(null);
        await page.LookAgainAsync();
        Assert.Equal(2, _preparation.Looked.Count);

        _projects.Elsewhere(project.Id, running: true);
        await page.LookAgainAsync();

        Assert.Equal(3, _preparation.Looked.Count);
        Assert.Equal(project.Id, _preparation.Looked[2]);
    }

    [Fact]
    public async Task Its_logs_open_on_the_Logs_page()
    {
        var logs = new LogsViewModel(
            new Files(), new InstalledServices(new FakePackageIndexSource(), new FakeVersionManager(), new FakePackageConfigurationStore()),
            _projects, new FakeProjectProcesses(), _dialogs,
            NullLogger<LogsViewModel>.Instance, new Written());
        var (page, row) = await OpenedAsync(new LeadsTo(logs));
        _projects.With(ProjectsViewModelTests.SampleProject("other"));

        page.OpenLogsCommand.Execute(row);
        await logs.LoadCommand.ExecuteAsync(null);

        Assert.Equal((row.Id, 2), (logs.Selected!.Project!.Id, logs.Sources.Count));
    }

    internal sealed class Preparation : IProjectPreparation
    {
        public Task<IReadOnlyList<WantedPackage>> PackagesAsync(ProjectId projectId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Packages);

        /// <summary>The programs it would install.</summary>
        public IReadOnlyList<WantedPackage> Packages { get; set; } = [];

        public ProjectReadiness Said { get; set; } = Lacking();

        /// <summary>What is still missing once it was prepared.</summary>
        public ProjectReadiness After { get; set; } = Lacking();

        public int Prepared { get; private set; }

        public OperationResult<BlueprintOutcome> Result { get; set; } =
            OperationResult<BlueprintOutcome>.Success(new BlueprintOutcome { EnvironmentName = "PHP 8.5" });

        public int Forgotten { get; private set; }

        public List<ProjectId> Looked { get; } = [];

        /// <summary>What a look waits for.</summary>
        public Func<Task>? Waits { get; set; }

        /// <summary>The most looks that went on at once.</summary>
        public int AtOnce { get; private set; }

        private int _now;

        public void Forget() => Forgotten++;

        public Task<OperationResult> MakeTablesAsync(
            ProjectId projectId, IProgress<BlueprintProgress>? progress = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public async Task<ProjectReadiness> LookAsync(ProjectId projectId, CancellationToken cancellationToken = default)
        {
            lock (Looked)
            {
                Looked.Add(projectId);
                AtOnce = Math.Max(AtOnce, ++_now);
            }

            if (Waits is { } waits)
            {
                await waits();
            }

            Interlocked.Decrement(ref _now);
            return Said;
        }

        public Task<OperationResult<BlueprintOutcome>> PrepareAsync(
            ProjectId projectId, IProgress<BlueprintProgress>? progress = null, CancellationToken cancellationToken = default)
        {
            Prepared++;
            Said = Result.IsSuccess ? After : Said;
            return Task.FromResult(Result);
        }
    }

    private sealed class Written : IProjectLogs
    {
        public Task<IReadOnlyList<ProjectLog>> OfAsync(Project project, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ProjectLog>>([new ProjectLog { Name = "a.log", Set = "a.log", Path = $@"D:\{project.Name}\a.log" }]);

        public Task<OperationResult> TurnOnAsync(Project project, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class Files : ILogFiles
    {
        public Task<IReadOnlyList<LogFile>> OfAsync(InstallationRecord record, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<LogFile>>([]);

        public LogFile OfService(ServiceName name) => new(LogKind.Service, name.Value);

        public Task<LogFile?> OwnAsync(CancellationToken cancellationToken = default) => Task.FromResult<LogFile?>(null);

        public Task<LogTail?> ReadAsync(string path, long from = 0, CancellationToken cancellationToken = default) => Task.FromResult<LogTail?>(null);

        public LogStamp? StampOf(string path) => null;
    }

    private sealed class LeadsTo(ObservableObject page) : INavigationService
    {
        public ObservableObject? Current { get; private set; }

        public event EventHandler<ObservableObject>? Navigated;

        public void NavigateTo(Type viewModelType)
        {
            Assert.Equal(page.GetType(), viewModelType);
            Current = page;
            Navigated?.Invoke(this, page);
        }
    }
}
