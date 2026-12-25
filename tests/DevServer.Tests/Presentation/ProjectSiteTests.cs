using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using DevServer.App.Presentation;
using DevServer.App.Resources;
using DevServer.App.Services;
using DevServer.App.ViewModels;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.EnvironmentManager;
using DevServer.Core.Modules.ServiceManager;
using DevServer.Core.Results;
using DevServer.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DevServer.Tests.Presentation;

/// <summary>What the page of a project says about its first page, when it is asked for, and what the button beside it does.</summary>
public sealed class ProjectSiteTests
{
    private readonly FakeProjectOperations _projects = new();
    private readonly FakeProjectSites _sites = new();
    private readonly FakeDialogService _dialogs = new() { ConfirmResult = true };
    private readonly FakeProjectEnvironmentSetup _setup = new();
    private readonly FakeFixes _fixes = new();
    private readonly FakeApplicationSettingsService _settings = new();
    private readonly Preparation _preparation = new();
    private readonly Check _check = new();
    private readonly Goes _navigation = new();
    private SiteChecks _checks = null!;
    private readonly FakeApprovalService _approval;

    public ProjectSiteTests() => _approval = new FakeApprovalService(() => _dialogs.ConfirmResult);

    private static SiteFinding Answering => new() { State = SiteState.Answers, Status = 200, Milliseconds = 120 };

    private static SiteFinding Failing(SiteRemedy? remedy, string cause = "tables") =>
        new() { State = SiteState.Fails, Status = 500, Cause = cause, Name = "orders", Remedy = remedy };

    private async Task<(ProjectsViewModel Page, ProjectListItem Row)> OpenedAsync(bool running = false)
    {
        var project = ProjectsViewModelTests.SampleProject();
        _projects.With(project);
        _sites.Addresses[project.Id] = new Uri("http://shop.localhost/");
        await _projects.AssignEnvironmentAsync(project.Id, EnvironmentId.New());
        _projects.Elsewhere(project.Id, running);
        _checks ??= new SiteChecks(_check, _settings, NullLogger<SiteChecks>.Instance);
        var page = ProjectsViewModelTests.Screen(
            _projects, dialogs: _dialogs, sites: _sites, setup: _setup, fixes: _fixes, preparation: _preparation, navigation: _navigation, checks: _checks, approval: _approval);
        page.Attach();
        await page.LoadCommand.ExecuteAsync(null);
        page.OpenCommand.Execute(page.Projects[0]);
        await page.Looking;
        return (page, page.Projects[0]);
    }

    [Fact]
    public async Task After_a_start_the_first_page_is_asked_for_once_and_its_time_is_said()
    {
        _check.Finding = Answering;
        var (page, row) = await OpenedAsync();
        Assert.False(row.HasSite);

        await page.StartCommand.ExecuteAsync(row);
        await page.CheckingSite;

        Assert.Equal((1, "Answers in 120 ms.", false, false), (_check.Asked.Count, row.SiteText, row.IsSiteWrong, row.HasSiteRemedy));
        Assert.Empty(row.SiteWarning);

        // Looking at it again asks for nothing.
        await page.LoadCommand.ExecuteAsync(null);
        await page.LookAgainAsync();
        Assert.Equal((1, "Answers in 120 ms."), (_check.Asked.Count, row.SiteText));

        // A new start is a new page. One that was stopped has none.
        await page.RestartCommand.ExecuteAsync(row);
        await page.CheckingSite;
        Assert.Equal(2, _check.Asked.Count);
        await page.StopCommand.ExecuteAsync(row);
        Assert.False(row.HasSite);
    }

    /// <summary>However a project comes to run, its first page is asked for, and not a second time.</summary>
    [Fact]
    public async Task A_folder_that_is_opened_and_a_project_that_is_renamed_are_asked_once_for_each_start()
    {
        const string folder = @"D:\work\blog";
        _check.Finding = Answering;
        var (page, _) = await OpenedAsync();
        _projects.Recognises[folder] = ("laravel", "Laravel");
        _setup.Outcome = new ProjectEnvironmentOutcome { EnvironmentName = "PHP 8.6.1" };
        _projects.OnRegistered = project => _sites.Addresses[project.Id] = new Uri("http://blog.localhost/");

        await page.OpenFoldersAsync([folder]);
        await page.CheckingSite;
        var row = page.Selected!;
        Assert.Equal(("blog", true, "Answers in 120 ms."), (row.Name, row.IsRunning, row.SiteText));
        Assert.Equal([row.Id], _check.Asked);

        // Its address is another one now, so what was said about the old one goes.
        page.EditedName = "diary";
        await page.SaveIdentityCommand.ExecuteAsync(null);
        await page.CheckingSite;
        Assert.Equal(("diary", "Answers in 120 ms."), (page.Selected!.Name, page.Selected.SiteText));
        Assert.Equal([row.Id, row.Id], _check.Asked);

        // The one the user looked at before was never started.
        Assert.False(page.Projects.Single(other => other.Id != row.Id).HasSite);
    }

    [Fact]
    public async Task A_project_that_is_prepared_is_asked_once_when_it_runs()
    {
        _check.Finding = Answering;
        _preparation.Said = new ProjectReadiness { IsKnown = true, Needs = [new ProjectNeed(ProjectNeedKind.Folder, "vendor")] };
        var (page, row) = await OpenedAsync();

        await page.BuildCommand.ExecuteAsync(row);
        await page.CheckingSite;

        Assert.Equal((1, true, 1), (_preparation.Prepared, page.Selected!.IsRunning, _check.Asked.Count));
    }

    [Fact]
    public async Task Left_out_in_the_settings_it_is_asked_for_only_by_the_button()
    {
        await _settings.UpdateAsync(current => current with { ChecksSites = false });
        _check.Finding = Answering;
        var (page, row) = await OpenedAsync();

        await page.StartCommand.ExecuteAsync(row);
        await page.CheckingSite;
        Assert.Empty(_check.Asked);
        Assert.True(page.CheckSiteCommand.CanExecute(row));

        await page.CheckSiteCommand.ExecuteAsync(row);
        Assert.Equal((1, true), (_check.Asked.Count, row.HasSite));
    }

    [Fact]
    public async Task A_project_that_lacks_something_or_does_not_start_is_not_asked()
    {
        _preparation.Said = new ProjectReadiness { IsKnown = true, Needs = [new ProjectNeed(ProjectNeedKind.Folder, "vendor")] };
        var (page, row) = await OpenedAsync();
        await page.StartCommand.ExecuteAsync(row);
        await page.CheckingSite;
        Assert.True(row.IsRunning);
        Assert.Empty(_check.Asked);

        await page.StopCommand.ExecuteAsync(row);
        _preparation.Said = new ProjectReadiness { IsKnown = true };
        _projects.StartRefusal = Problem.Error(ProblemCodes.ServicePortInUse);
        await page.StartCommand.ExecuteAsync(row);
        await page.CheckingSite;
        Assert.Empty(_check.Asked);
        Assert.False(page.CheckSiteCommand.CanExecute(row));
    }

    [Fact]
    public async Task While_it_is_asked_everything_else_goes_on_and_the_next_page_sees_it()
    {
        var gate = new TaskCompletionSource<SiteFinding?>(TaskCreationOptions.RunContinuationsAsynchronously);
        _check.Waits = gate.Task;
        var (page, row) = await OpenedAsync();

        await page.StartCommand.ExecuteAsync(row);
        Assert.Equal((Strings.SiteCheck_Checking, true, true), (row.SiteText, row.IsCheckingSite, page.IsIdle));
        Assert.False(page.CheckSiteCommand.CanExecute(row));

        // Whoever asks meanwhile gets the same answer.
        var again = _checks.CheckAsync(row.Id);
        gate.SetResult(Answering);
        await Task.WhenAll(again, page.CheckingSite);
        Assert.Single(_check.Asked);

        page.Detach();
        var next = ProjectsViewModelTests.Screen(_projects, sites: _sites, checks: _checks);
        next.Attach();
        await next.LoadCommand.ExecuteAsync(null);
        Assert.Equal("Answers in 120 ms.", next.Projects[0].SiteText);
    }

    [Fact]
    public async Task Stopped_while_it_is_asked_it_says_nothing_afterwards()
    {
        var gate = new TaskCompletionSource<SiteFinding?>(TaskCreationOptions.RunContinuationsAsynchronously);
        _check.Waits = gate.Task;
        var (page, row) = await OpenedAsync();
        await page.StartCommand.ExecuteAsync(row);
        var checking = page.CheckingSite;

        await page.StopCommand.ExecuteAsync(row);
        gate.SetResult(Answering);
        await checking;

        Assert.False(row.HasSite);
        Assert.True(_check.Tokens[0].IsCancellationRequested);
        Assert.Null(_checks.Of(row.Id));
    }

    [Fact]
    public async Task Stopped_and_started_by_somebody_else_it_does_not_say_what_was_so_before()
    {
        _check.Finding = Answering;
        var (page, row) = await OpenedAsync(running: true);
        await page.CheckSiteCommand.ExecuteAsync(row);
        Assert.True(row.HasSite);

        _projects.Elsewhere(row.Id, running: false);
        await page.LookAgainAsync();
        _projects.Elsewhere(row.Id, running: true);
        await page.LookAgainAsync();

        Assert.Equal((true, false), (row.IsRunning, row.HasSite));
    }

    [Fact]
    public async Task The_tables_are_made_after_asking_and_the_page_is_asked_for_again()
    {
        _check.Finding = Failing(new SiteRemedy.MakeTables());
        var (page, row) = await OpenedAsync(running: true);
        await page.CheckSiteCommand.ExecuteAsync(row);
        Assert.Equal((true, Strings.SiteCheck_Do_Tables), (row.IsSiteWrong, row.SiteRemedy));
        Assert.Contains("orders", row.SiteWarning);

        _dialogs.ConfirmResult = false;
        await page.FixSiteCommand.ExecuteAsync(row);
        Assert.Equal((0, 1), (_preparation.Tables, _check.Asked.Count));

        _dialogs.ConfirmResult = true;
        _check.Finding = Answering;
        await page.FixSiteCommand.ExecuteAsync(row);
        await page.CheckingSite;
        Assert.Equal((1, 2, false), (_preparation.Tables, _check.Asked.Count, row.IsSiteWrong));
        Assert.Equal(Strings.Format(nameof(Strings.SiteCheck_Tables_Done), "shop"), row.Notice);

        // A step that fails is said with its own words, and asks for nothing.
        _check.Finding = Failing(new SiteRemedy.MakeTables());
        await page.CheckSiteCommand.ExecuteAsync(row);
        _preparation.TablesResult = OperationResult.Failure(Problem.Error(ProblemCodes.ProjectWorkFailed, "php", "no such column"));
        await page.FixSiteCommand.ExecuteAsync(row);
        Assert.Contains("no such column", row.Failure);
        Assert.Equal(3, _check.Asked.Count);
    }

    [Fact]
    public async Task What_can_be_put_right_is_and_the_page_is_asked_for_again()
    {
        var subject = new ServiceSubject { Installation = FakeVersionManager.Record(PackageId.TryCreate("store", out var id) ? id.Value : default, "1") };
        _check.Finding = Failing(new SiteRemedy.Fix(new ProblemFix.StartOther(subject, "Store 1")), "database-stopped");
        var (page, row) = await OpenedAsync(running: true);
        await page.CheckSiteCommand.ExecuteAsync(row);
        Assert.Equal(Strings.Format(nameof(Strings.Fix_StartOther), "Store 1"), row.SiteRemedy);

        _check.Finding = Answering;
        await page.FixSiteCommand.ExecuteAsync(row);
        await page.CheckingSite;

        Assert.Equal((1, 2, false), (_fixes.Applied, _check.Asked.Count, row.IsSiteWrong));
    }

    [Fact]
    public async Task Another_version_is_used_and_the_project_started_again()
    {
        var package = PackageId.TryCreate("runtime", out var id) ? id.Value : default;
        _check.Finding = Failing(new SiteRemedy.UseVersion(package, "Runtime", "2.0"), "version");
        var (page, row) = await OpenedAsync(running: true);
        await page.CheckSiteCommand.ExecuteAsync(row);

        await page.FixSiteCommand.ExecuteAsync(row);
        await page.CheckingSite;

        Assert.Equal(["runtime 2.0"], _setup.Used);
        Assert.Equal([$"restart:{row.Id.Value}"], _projects.Operations);
        Assert.Equal(2, _check.Asked.Count);

        _check.Finding = Failing(new SiteRemedy.FindVersion("Runtime"), "version");
        await page.CheckSiteCommand.ExecuteAsync(row);
        await page.FixSiteCommand.ExecuteAsync(row);
        Assert.Equal(typeof(PackagesViewModel), _navigation.To);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task What_is_missing_is_brought_after_the_question_about_trust_and_asked_for_once(bool follows)
    {
        await _settings.UpdateAsync(current => current with { ChecksSites = follows });
        _check.Finding = Failing(new SiteRemedy.Prepare(), "front-end");
        var (page, row) = await OpenedAsync(running: true);
        await page.CheckSiteCommand.ExecuteAsync(row);
        _preparation.Said = new ProjectReadiness { IsKnown = true, Unseen = [new ProjectNeed(ProjectNeedKind.Unbuilt, "public/build")] };

        _dialogs.ConfirmResult = false;
        await page.FixSiteCommand.ExecuteAsync(row);
        Assert.Contains(Assert.Single(_approval.Bundles).Notes, note => note.Contains("public/build", StringComparison.Ordinal));
        Assert.Equal((0, 1), (_preparation.Prepared, _check.Asked.Count));

        _dialogs.ConfirmResult = true;
        _check.Finding = Answering;
        await page.FixSiteCommand.ExecuteAsync(row);
        await page.CheckingSite;
        Assert.Equal((1, 2, false), (_preparation.Prepared, _check.Asked.Count, row.IsSiteWrong));
    }

    [Fact]
    public async Task A_file_and_a_folder_are_opened_and_nothing_is_asked()
    {
        _check.Finding = Failing(new SiteRemedy.OpenSettings(@"D:\work\shop\.env"), "database-login");
        var (page, row) = await OpenedAsync(running: true);
        await page.CheckSiteCommand.ExecuteAsync(row);
        await page.FixSiteCommand.ExecuteAsync(row);
        Assert.Equal([@"D:\work\shop\.env"], _dialogs.OpenedFiles);

        _check.Finding = Failing(new SiteRemedy.OpenFolder(@"D:\work\shop"), "write");
        await page.CheckSiteCommand.ExecuteAsync(row);
        await page.FixSiteCommand.ExecuteAsync(row);
        Assert.Equal([@"D:\work\shop"], _dialogs.OpenedFolders);
        Assert.Equal(2, _check.Asked.Count);
    }

    [Fact]
    public async Task A_check_that_breaks_down_says_nothing_about_the_project()
    {
        _check.Waits = Task.FromException<SiteFinding?>(new InvalidOperationException("broken"));
        var (page, row) = await OpenedAsync(running: true);

        await page.CheckSiteCommand.ExecuteAsync(row);

        Assert.Equal((Strings.SiteCheck_NotDone, false), (row.SiteText, row.IsSiteWrong));
    }

    [Fact]
    public async Task The_switch_in_the_settings_is_kept()
    {
        var screen = new SettingsViewModel(_settings, new FakeLocalHttps(), new FakeSiteNames(), new FakeDialogService(), TestAppPaths.At(@"C:\Dev Server"));
        Assert.True(screen.ChecksSites);

        // As the box is turned, by a click or by a screen reader.
        screen.ChecksSites = false;
        await screen.Applying;

        Assert.Equal((false, false), (screen.ChecksSites, _settings.Current.ChecksSites));
        Assert.NotEqual(_settings.Current, _settings.Current with { ChecksSites = true });
    }

    internal sealed class Check : ISiteCheck
    {
        public SiteFinding? Finding { get; set; }

        public Task<SiteFinding?>? Waits { get; set; }

        public List<ProjectId> Asked { get; } = [];

        public List<CancellationToken> Tokens { get; } = [];

        public Task<SiteFinding?> CheckAsync(ProjectId projectId, CancellationToken cancellationToken = default)
        {
            Asked.Add(projectId);
            Tokens.Add(cancellationToken);
            return Waits ?? Task.FromResult(Finding);
        }
    }

    private sealed class Preparation : IProjectPreparation
    {
        public Task<IReadOnlyList<WantedPackage>> PackagesAsync(ProjectId projectId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<WantedPackage>>([]);

        public ProjectReadiness Said { get; set; } = new() { IsKnown = true };

        public int Prepared { get; private set; }

        public int Tables { get; private set; }

        public OperationResult TablesResult { get; set; } = OperationResult.Success();

        public void Forget()
        {
        }

        public Task<ProjectReadiness> LookAsync(ProjectId projectId, CancellationToken cancellationToken = default) => Task.FromResult(Said);

        public Task<OperationResult<BlueprintOutcome>> PrepareAsync(
            ProjectId projectId, IProgress<BlueprintProgress>? progress = null, CancellationToken cancellationToken = default)
        {
            Prepared++;
            Said = new ProjectReadiness { IsKnown = true };
            return Task.FromResult(OperationResult<BlueprintOutcome>.Success(new BlueprintOutcome { EnvironmentName = "x" }));
        }

        public Task<OperationResult> MakeTablesAsync(
            ProjectId projectId, IProgress<BlueprintProgress>? progress = null, CancellationToken cancellationToken = default)
        {
            Tables++;
            return Task.FromResult(TablesResult);
        }
    }

    private sealed class Goes : INavigationService
    {
        public Type? To { get; private set; }

        public ObservableObject? Current => null;

        public event EventHandler<ObservableObject>? Navigated
        {
            add { }
            remove { }
        }

        public void NavigateTo(Type viewModelType) => To = viewModelType;
    }
}
