using DevServer.App.Presentation;
using DevServer.App.Resources;
using DevServer.App.Services;
using DevServer.App.ViewModels;
using DevServer.Core.Abstractions;
using DevServer.Core.Capabilities;
using DevServer.Core.Domain;
using DevServer.Core.Modules.EnvironmentManager;
using DevServer.Core.Modules.PackageManager;
using DevServer.Core.Modules.ProjectManager;
using DevServer.Core.Results;
using DevServer.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DevServer.Tests.Presentation;

/// <summary>
/// The Projects screen: register, import, assign an Environment, verify, start, stop, restart
/// and remove (T-301–T-304, T-307, T-308, T-310).
/// </summary>
public sealed class ProjectsViewModelTests
{
    private static PackageId Package(string id)
    {
        Assert.True(PackageId.TryCreate(id, out var parsed));
        return parsed.Value;
    }

    private static ProjectType SampleType(string value = "sample-type")
    {
        Assert.True(ProjectType.TryCreate(value, out var type));
        return type.Value;
    }

    internal static Project SampleProject(string name = "shop") => new()
    {
        Id = ProjectId.New(),
        Name = name,
        Location = @"D:\work\shop",
        Type = SampleType(),
        Origin = ProjectOrigin.Registered,
        RegisteredAt = DateTimeOffset.UnixEpoch,
    };

    internal static ProjectsViewModel Screen(
        FakeProjectOperations projects,
        FakeEnvironmentOperations? environments = null,
        FakeDialogService? dialogs = null,
        FakeProjectSites? sites = null,
        FakeProjectEnvironmentSetup? setup = null,
        FakeTerminalService? terminal = null,
        FakeProjectCreator? creator = null,
        FakeFixes? fixes = null,
        FakeProjectBlueprints? blueprints = null,
        FakeSiteNames? names = null,
        FakeSharedSites? sharing = null,
        FakeProjectProcesses? processes = null,
        FakeProjectImporter? importer = null,
        LiveProjects? live = null,
        FakePackageIndexSource? packages = null,
        IProjectPreparation? preparation = null,
        INavigationService? navigation = null,
        IPackageInstaller? installer = null,
        FakeApprovalService? approval = null,
        ProjectEditor? editor = null,
        LatestProjects? latest = null,
        FakeProjectDatabases? databases = null,
        SiteChecks? checks = null,
        ServersViewModel? running = null) =>
        new(
            projects,
            environments ?? new FakeEnvironmentOperations(),
            sites ?? new FakeProjectSites(),
            setup ?? new FakeProjectEnvironmentSetup(),
            new FakeProjectTools(),
            terminal ?? new FakeTerminalService(),
            dialogs ?? new FakeDialogService(),
            new NewProjectViewModel(
                creator ?? new FakeProjectCreator(), new FakeApplicationSettingsService(), new FakeDialogService(), fixes ?? new FakeFixes(), NullLogger<NewProjectViewModel>.Instance),
            new ImportViewModel(
                importer ?? new FakeProjectImporter(), new FakeApplicationSettingsService(), new FakeDialogService(), fixes ?? new FakeFixes(), NullLogger<ImportViewModel>.Instance),
            fixes ?? new FakeFixes(), blueprints ?? new FakeProjectBlueprints(), names ?? new FakeSiteNames(), sharing ?? new FakeSharedSites(),
            databases ?? new FakeProjectDatabases(),
            new ProjectProcessesViewModel(
                processes ?? new FakeProjectProcesses(), new FakeProjectProcesses.Logs(), dialogs ?? new FakeDialogService(), NullLogger<ProjectProcessesViewModel>.Instance),
            live ?? new LiveProjects(new ProjectActivity()), new FakeProjectTypes(), packages ?? new FakePackageIndexSource(),
            NullLogger<ProjectsViewModel>.Instance, preparation, navigation, running, installer: installer,
            approval: approval ?? new FakeApprovalService(() => dialogs?.ConfirmResult == true), editor: editor, latest: latest, checks: checks);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Removing_a_project_names_its_database_and_offers_to_delete_it_unless_another_uses_it(bool isShared)
    {
        Assert.True(PackageId.TryCreate("acme", out var acme));
        var project = SampleProject();
        var projects = new FakeProjectOperations { DeletesBelonging = true };
        projects.With(project);
        var databases = new FakeProjectDatabases { Use = new ProjectDatabaseUse(new ProjectDatabase(acme.Value, "1", "shop"), "Acme 1", isShared) };
        var screen = Screen(projects, databases: databases);
        await screen.LoadCommand.ExecuteAsync(null);
        screen.Selected = screen.Projects[0];

        await screen.RemoveCommand.ExecuteAsync(null);

        var belonging = Assert.Single(projects.Removals).Belonging!;
        Assert.Equal("shop (Acme 1)", belonging.Kept.Target);
        Assert.Equal(isShared ? ApprovalEffectKind.KeepSharedDatabase : ApprovalEffectKind.KeepDatabase, belonging.Kept.Kind);
        Assert.Equal(isShared, belonging.DeleteAsync is null);
        Assert.Equal(isShared ? [] : ["shop"], databases.Deleted);
        Assert.Equal(isShared ? string.Empty : Strings.Format(nameof(Strings.Projects_DatabaseDeleted), "shop"), screen.PageNotice);
    }

    [Fact]
    public async Task A_project_that_will_not_start_offers_what_would_fix_it()
    {
        var project = SampleProject();
        var projects = new FakeProjectOperations { StartRefusal = Problem.Error(ProblemCodes.ServicePortInUse) };
        projects.With(project);
        await projects.AssignEnvironmentAsync(project.Id, EnvironmentId.New());
        var fixes = new FakeFixes { Fixable = { ProblemCodes.ServicePortInUse } };
        var screen = Screen(projects, fixes: fixes);
        await screen.LoadCommand.ExecuteAsync(null);
        Assert.Null(screen.Projects[0].Fix);

        await screen.StartCommand.ExecuteAsync(screen.Projects[0]);
        Assert.Equal(FakeFixes.Item, screen.Projects[0].Fix);
        Assert.True(screen.FixCommand.CanExecute(screen.Projects[0]));

        await screen.FixCommand.ExecuteAsync(screen.Projects[0]);
        Assert.Equal(1, fixes.Applied);

        // Looking again says nothing about a failure that was read before.
        await screen.LoadCommand.ExecuteAsync(null);
        Assert.Null(screen.Projects[0].Fix);
    }

    [Fact]
    public async Task A_folder_that_says_what_it_runs_on_is_set_up_from_that_and_started()
    {
        var projects = new FakeProjectOperations();
        var setup = new FakeProjectEnvironmentSetup();
        var blueprints = new FakeProjectBlueprints { Blueprint = new ProjectBlueprint { Packages = [new WantedPackage(Package("runtime"), "1.2.3")] } };
        var screen = Screen(projects, setup: setup, blueprints: blueprints, dialogs: new FakeDialogService { ConfirmResult = true });
        await screen.LoadCommand.ExecuteAsync(null);
        screen.NewProjectName = "shop";
        screen.NewProjectLocation = @"D:\work\shop";
        screen.NewProjectType = "sample-type";

        await screen.RegisterCommand.ExecuteAsync(null);

        var row = Assert.Single(screen.Projects);
        Assert.Empty(setup.Asked);
        Assert.True(row.CanBuild);
        Assert.Contains("runtime 1.2.3", row.Notice);

        blueprints.Result = OperationResult<BlueprintOutcome>.Success(new BlueprintOutcome
        {
            EnvironmentName = "Runtime 1.2.4", Replaced = [new ReplacedVersion("Runtime", "1.2.3", "1.2.4")],
        });
        await projects.AssignEnvironmentAsync(row.Id, EnvironmentId.New());
        await screen.BuildCommand.ExecuteAsync(row);

        Assert.Equal(1, blueprints.Built);
        Assert.True(row.IsRunning);
        Assert.False(row.CanBuild);
        Assert.False(row.IsBuilding);
        Assert.Contains("1.2.4", row.Notice);
    }

    [Fact]
    public async Task Setting_up_from_a_file_is_asked_about_and_a_failure_is_said()
    {
        var project = SampleProject();
        var projects = new FakeProjectOperations();
        projects.With(project);
        var blueprints = new FakeProjectBlueprints { Blueprint = new ProjectBlueprint { Packages = [] } };

        var refusing = Screen(projects, blueprints: blueprints, dialogs: new FakeDialogService { ConfirmResult = false });
        await refusing.LoadCommand.ExecuteAsync(null);
        await refusing.BuildCommand.ExecuteAsync(refusing.Projects[0]);
        Assert.Equal(0, blueprints.Built);

        blueprints.Result = OperationResult<BlueprintOutcome>.Failure(Problem.Error(ProblemCodes.BlueprintTooNew));
        var screen = Screen(projects, blueprints: blueprints, dialogs: new FakeDialogService { ConfirmResult = true });
        await screen.LoadCommand.ExecuteAsync(null);
        await screen.BuildCommand.ExecuteAsync(screen.Projects[0]);
        Assert.Equal(Strings.Get("Problem_BlueprintTooNew"), screen.Projects[0].Failure);
        Assert.False(screen.Projects[0].IsRunning);

        await screen.SaveBlueprintCommand.ExecuteAsync(screen.Projects[0]);
        Assert.Equal(Strings.Projects_Blueprint_Saved, screen.Projects[0].Notice);
        Assert.False(screen.Projects[0].CanBuild);
    }

    [Fact]
    public async Task A_site_is_shared_only_after_a_yes_and_shows_its_address_until_it_ends()
    {
        var project = SampleProject();
        var projects = new FakeProjectOperations();
        projects.With(project);
        var sharing = new FakeSharedSites { IsReady = false };
        var dialogs = new FakeDialogService { ConfirmResult = false };
        var screen = Screen(projects, dialogs: dialogs, sharing: sharing);
        SynchronizationContext.SetSynchronizationContext(null);
        screen.Attach();
        await screen.LoadCommand.ExecuteAsync(null);

        await screen.ShareCommand.ExecuteAsync(screen.Projects[0]);
        Assert.Equal((0, false), (sharing.Asked, screen.Projects[0].IsShared));

        dialogs.ConfirmResult = true;
        await screen.ShareCommand.ExecuteAsync(screen.Projects[0]);
        Assert.Equal("https://quiet-river.trycloudflare.com/", screen.Projects[0].SharedText);
        Assert.False(screen.ShareCommand.CanExecute(screen.Projects[0]));

        await screen.StopSharingCommand.ExecuteAsync(screen.Projects[0]);
        Assert.False(screen.Projects[0].IsShared);
        Assert.Empty(screen.StatusMessage);

        // Lost by itself, which is said.
        await screen.ShareCommand.ExecuteAsync(screen.Projects[0]);
        sharing.End(project.Id);
        Assert.False(screen.Projects[0].IsShared);
        Assert.Contains(project.Name, screen.Projects[0].Failure, StringComparison.Ordinal);

        screen.Detach();
        Assert.False(sharing.IsWatched);
    }

    [Fact]
    public async Task A_refused_share_says_why()
    {
        var project = SampleProject();
        var projects = new FakeProjectOperations();
        projects.With(project);
        var sharing = new FakeSharedSites { Answer = OperationResult<Uri>.Failure(Problem.Error(ProblemCodes.ShareNotOpened, "share")) };
        var screen = Screen(projects, dialogs: new FakeDialogService { ConfirmResult = true }, sharing: sharing);
        await screen.LoadCommand.ExecuteAsync(null);

        await screen.ShareCommand.ExecuteAsync(screen.Projects[0]);

        Assert.Contains(Strings.Get("Problem_ShareNotOpened"), screen.Projects[0].Failure, StringComparison.Ordinal);
        Assert.False(screen.Projects[0].IsSharing);
    }

    [Fact]
    public async Task A_project_starts_without_its_short_address_when_windows_was_not_allowed_to_add_it()
    {
        var project = SampleProject();
        var projects = new FakeProjectOperations();
        projects.With(project);
        await projects.AssignEnvironmentAsync(project.Id, EnvironmentId.New());
        var names = new FakeSiteNames { IsOn = true, Answer = OperationResult.Failure(Problem.Warning(ProblemCodes.ElevationDeclined)) };
        var screen = Screen(projects, names: names);
        await screen.LoadCommand.ExecuteAsync(null);

        await screen.StartCommand.ExecuteAsync(screen.Projects[0]);

        Assert.Equal(1, names.Ensured);
        Assert.True(screen.Projects[0].IsRunning);
        Assert.Contains("shop", screen.Projects[0].Notice);
        Assert.Empty(screen.Projects[0].Failure);
    }

    [Fact]
    public async Task A_new_project_is_listed_started_and_opened()
    {
        var projects = new FakeProjectOperations();
        var made = SampleProject("new shop");
        var sites = new FakeProjectSites();
        sites.Addresses[made.Id] = new Uri("http://new-shop.localhost/");
        var dialogs = new FakeDialogService();
        var creator = new FakeProjectCreator
        {
            Result = OperationResult<NewProject>.Success(new NewProject { Project = made }),
        };
        var screen = Screen(projects, dialogs: dialogs, sites: sites, creator: creator);
        await screen.LoadCommand.ExecuteAsync(null);
        await screen.ShowNewCommand.ExecuteAsync(null);
        Assert.False(screen.IsAdding);

        projects.With(made);
        screen.New.Name = "new shop";
        await screen.New.CreateCommand.ExecuteAsync(null);

        Assert.Equal(made.Id, screen.Selected?.Id);
        Assert.True(screen.Selected!.IsRunning);
        Assert.Equal("http://new-shop.localhost/", Assert.Single(dialogs.OpenedPages).AbsoluteUri);
    }

    [Fact]
    public async Task A_project_with_an_address_can_be_opened_and_one_without_cannot()
    {
        var served = SampleProject();
        var unserved = SampleProject("draft");
        var projects = new FakeProjectOperations();
        projects.With(served).With(unserved);
        var sites = new FakeProjectSites();
        sites.Addresses[served.Id] = new Uri("http://shop.localhost:8081/");
        var dialogs = new FakeDialogService();
        var screen = Screen(projects, dialogs: dialogs, sites: sites);

        await screen.LoadCommand.ExecuteAsync(null);

        screen.Selected = screen.Projects.Single(item => item.Id == unserved.Id);
        Assert.False(screen.OpenSiteCommand.CanExecute(null));

        screen.Selected = screen.Projects.Single(item => item.Id == served.Id);
        Assert.Equal("http://shop.localhost:8081/", screen.Selected.AddressText);
        screen.OpenSiteCommand.Execute(null);
        Assert.Equal(sites.Addresses[served.Id], Assert.Single(dialogs.OpenedPages));
    }

    [Fact]
    public async Task Loading_lists_every_project_with_its_assigned_environment()
    {
        var environment = new DevelopmentEnvironment
        {
            Id = EnvironmentId.New(),
            Name = "PHP stack",
            Supplies = [],
            CreatedAt = DateTimeOffset.UnixEpoch,
        };

        var project = SampleProject();
        var projects = new FakeProjectOperations().With(project);
        await projects.AssignEnvironmentAsync(project.Id, environment.Id);

        var environments = new FakeEnvironmentOperations().With(environment);

        var screen = Screen(projects, environments);

        await screen.LoadCommand.ExecuteAsync(null);

        var row = Assert.Single(screen.Projects);

        Assert.Equal("shop", row.Name);
        Assert.True(row.HasAssignedEnvironment);
        Assert.Equal("PHP stack", row.AssignedEnvironmentName);
    }

    [Fact]
    public async Task Registering_with_a_malformed_type_cannot_be_executed()
    {
        var screen = Screen(new FakeProjectOperations());

        screen.NewProjectName = "shop";
        screen.NewProjectLocation = @"D:\work\shop";
        screen.NewProjectType = "Not Valid!";

        Assert.False(screen.RegisterCommand.CanExecute(null));
    }

    [Fact]
    public async Task Registering_a_well_formed_project_clears_the_form_and_selects_it()
    {
        var projects = new FakeProjectOperations();
        var screen = Screen(projects);

        screen.NewProjectName = "shop";
        screen.NewProjectLocation = @"D:\work\shop";
        screen.NewProjectType = "sample-type";

        Assert.True(screen.RegisterCommand.CanExecute(null));

        await screen.RegisterCommand.ExecuteAsync(null);

        var registered = Assert.Single(projects.Registered);
        Assert.Equal(ProjectOrigin.Registered, registered.Origin);

        Assert.Equal(string.Empty, screen.NewProjectName);
        Assert.Equal(string.Empty, screen.NewProjectLocation);
        Assert.NotNull(screen.Selected);
        Assert.Equal(registered.Id, screen.Selected!.Id);
    }

    [Fact]
    public void Browsing_fills_the_location_from_the_dialog()
    {
        var screen = Screen(
            new FakeProjectOperations(),
            dialogs: new FakeDialogService { PickedFolder = @"D:\work\chosen" });

        screen.BrowseCommand.Execute(null);

        Assert.Equal(@"D:\work\chosen", screen.NewProjectLocation);
    }

    [Fact]
    public void A_closed_browse_dialog_leaves_the_location_as_it_was()
    {
        var screen = Screen(new FakeProjectOperations(), dialogs: new FakeDialogService { PickedFolder = null });

        screen.NewProjectLocation = @"D:\work\shop";
        screen.BrowseCommand.Execute(null);

        Assert.Equal(@"D:\work\shop", screen.NewProjectLocation);
    }

    [Fact]
    public async Task Assigning_a_compatible_environment_updates_the_row()
    {
        var project = SampleProject();
        var environment = new DevelopmentEnvironment
        {
            Id = EnvironmentId.New(),
            Name = "PHP stack",
            Supplies = [],
            CreatedAt = DateTimeOffset.UnixEpoch,
        };

        var projects = new FakeProjectOperations().With(project);
        var environments = new FakeEnvironmentOperations().With(environment);

        var screen = Screen(projects, environments);
        await screen.LoadCommand.ExecuteAsync(null);

        screen.Selected = screen.Projects[0];
        screen.SelectedEnvironmentToAssign = screen.AvailableEnvironments[0];

        await screen.AssignEnvironmentCommand.ExecuteAsync(null);

        Assert.True(screen.Selected.HasAssignedEnvironment);
        Assert.Equal("PHP stack", screen.Selected.AssignedEnvironmentName);
    }

    [Fact]
    public async Task A_refused_assignment_reports_why_and_leaves_the_row_unassigned()
    {
        var project = SampleProject();
        var environment = new DevelopmentEnvironment
        {
            Id = EnvironmentId.New(),
            Name = "PHP stack",
            Supplies = [],
            CreatedAt = DateTimeOffset.UnixEpoch,
        };

        var projects = new FakeProjectOperations
        {
            AssignRefusal = Problem.Error(ProblemCodes.ProjectEnvironmentIncompatible, detail: "php"),
        }.With(project);

        var environments = new FakeEnvironmentOperations().With(environment);

        var screen = Screen(projects, environments);
        await screen.LoadCommand.ExecuteAsync(null);

        screen.Selected = screen.Projects[0];
        screen.SelectedEnvironmentToAssign = screen.AvailableEnvironments[0];

        await screen.AssignEnvironmentCommand.ExecuteAsync(null);

        Assert.False(screen.Selected.HasAssignedEnvironment);
        Assert.NotEqual(string.Empty, screen.StatusMessage);
    }

    [Fact]
    public async Task Verifying_applies_the_unmet_requirements_to_the_row()
    {
        var project = SampleProject();
        var projects = new FakeProjectOperations().With(project);

        projects.VerifyReports[project.Id] = new ProjectRequirementReport
        {
            ProjectId = project.Id,
            Checked = 1,
            Unmet =
            [
                new UnmetRequirement
                {
                    Requirement = new PackageRequirement { PackageId = Package("mariadb") },
                    Reason = UnmetReason.NotInstalled,
                },
            ],
        };

        var screen = Screen(projects);
        await screen.LoadCommand.ExecuteAsync(null);

        screen.Selected = screen.Projects[0];

        await screen.VerifyCommand.ExecuteAsync(null);

        Assert.True(screen.Selected.IsVerified);
        Assert.False(screen.Selected.RequirementsSatisfied);
        Assert.Single(screen.Selected.UnmetRequirements);
    }

    [Fact]
    public async Task Removing_a_project_takes_it_off_the_list()
    {
        var project = SampleProject();
        var projects = new FakeProjectOperations().With(project);

        var screen = Screen(projects);
        await screen.LoadCommand.ExecuteAsync(null);

        screen.Selected = screen.Projects[0];

        await screen.RemoveCommand.ExecuteAsync(null);

        Assert.Empty(screen.Projects);
        Assert.Empty(projects.Registered);
    }

    [Fact]
    public async Task A_declined_removal_leaves_the_project_exactly_as_it_was()
    {
        // C23: every path that is not an explicit yes is a refusal, and the removal
        // workflow reports that as a cancelled result rather than a failure.
        var project = SampleProject();
        var projects = new FakeProjectOperations { RemoveCancelled = true }.With(project);

        var screen = Screen(projects);
        await screen.LoadCommand.ExecuteAsync(null);

        screen.Selected = screen.Projects[0];

        await screen.RemoveCommand.ExecuteAsync(null);

        Assert.Single(projects.Registered);
        Assert.Single(screen.Projects);
        Assert.True(Assert.Single(projects.Removals).AsksUser);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Removing_a_shared_project_ends_its_public_address_once_the_user_agreed(bool agreed)
    {
        // Its row goes, and with it the only button that could end it.
        var project = SampleProject();
        var sharing = new FakeSharedSites();
        var screen = Screen(new FakeProjectOperations { RemoveCancelled = !agreed }.With(project), sharing: sharing);
        await sharing.ShareAsync(project.Id);
        await screen.LoadCommand.ExecuteAsync(null);
        screen.Selected = screen.Projects[0];

        await screen.RemoveCommand.ExecuteAsync(null);

        Assert.Equal(!agreed, sharing.Shared.ContainsKey(project.Id));
        Assert.Equal(agreed ? 0 : 1, screen.Projects.Count);
        Assert.Equal(string.Empty, screen.StatusMessage);
    }

    [Fact]
    public async Task A_removal_windows_refused_is_said_on_the_row_which_reads_as_it_is_now()
    {
        var refusal = Problem.Error(ProblemCodes.ProjectFilesNotRecycled, detail: @"D:\work\shop");
        var screen = Screen(new FakeProjectOperations { RemoveRefusal = refusal }.With(SampleProject()));
        await screen.LoadCommand.ExecuteAsync(null);
        screen.Selected = screen.Projects[0];
        await screen.StartCommand.ExecuteAsync(null);

        await screen.RemoveCommand.ExecuteAsync(null);

        Assert.Equal(ProblemText.Describe(refusal), Assert.Single(screen.Projects).Failure);
        Assert.False(screen.Projects[0].IsRunning);
    }

    [Fact]
    public async Task What_did_not_end_with_a_removed_project_is_said_on_the_page()
    {
        var left = Problem.Error(ProblemCodes.ProjectServiceStopFailed, detail: "mariadb");
        var screen = Screen(new FakeProjectOperations { RemoveNotice = left }.With(SampleProject()));
        await screen.LoadCommand.ExecuteAsync(null);
        screen.Selected = screen.Projects[0];

        await screen.RemoveCommand.ExecuteAsync(null);

        Assert.Empty(screen.Projects);
        Assert.Equal(ProblemText.Describe(left), screen.PageStatus);
    }

    // ---- Type identification (T-303; `04`, CR-26) ----

    [Fact]
    public void Changing_the_location_asks_for_identification_and_shows_why_manual_selection_is_needed()
    {
        var screen = Screen(new FakeProjectOperations());

        screen.NewProjectLocation = @"D:\work\shop";

        Assert.Equal(
            ProblemText.Describe(
                Problem.Warning(ProblemCodes.ProjectTypeIdentificationUnavailable, detail: @"D:\work\shop")),
            screen.IdentificationMessage);
    }

    [Fact]
    public void Choosing_a_folder_fills_in_its_name_and_its_kind()
    {
        var projects = new FakeProjectOperations();
        projects.Recognises[@"D:\work\shop"] = ("laravel", "Laravel");
        projects.Recognises[@"D:\work\blog\"] = ("wordpress", "WordPress");
        var screen = Screen(projects);

        screen.NewProjectLocation = @"D:\work\shop";

        Assert.Equal(("shop", "laravel"), (screen.NewProjectName, screen.NewProjectType));
        Assert.Contains("Laravel", screen.RecognitionMessage, StringComparison.Ordinal);
        Assert.Equal(string.Empty, screen.IdentificationMessage);
        Assert.True(screen.RegisterCommand.CanExecute(null));

        // Another folder replaces what the first one filled in, and an unknown one empties the kind.
        screen.NewProjectLocation = @"D:\work\blog\";
        Assert.Equal(("blog", "wordpress"), (screen.NewProjectName, screen.NewProjectType));

        screen.NewProjectLocation = @"D:\work\notes";
        Assert.Equal(("notes", string.Empty), (screen.NewProjectName, screen.NewProjectType));
        Assert.Equal(string.Empty, screen.RecognitionMessage);
        Assert.False(screen.RegisterCommand.CanExecute(null));
    }

    [Fact]
    public async Task Registering_says_what_the_project_uses()
    {
        var setup = new FakeProjectEnvironmentSetup { Outcome = new() { EnvironmentName = "PHP 8.5.9, nginx 1.31.3" } };
        var projects = new FakeProjectOperations();
        var environments = new FakeEnvironmentOperations();
        var given = (await environments.CreateAsync(new CreateEnvironmentRequest { Name = "PHP 8.5.9, nginx 1.31.3" })).Value!;
        projects.OnRegistered = project => projects.AssignEnvironmentAsync(project.Id, given.Id);
        var screen = Screen(projects, environments, setup: setup);
        screen.NewProjectLocation = @"D:\work\shop";
        screen.NewProjectType = "laravel";

        await screen.RegisterCommand.ExecuteAsync(null);

        Assert.Single(setup.Asked);
        Assert.Equal("shop", screen.Selected?.Name);
        Assert.Contains("PHP 8.5.9, nginx 1.31.3", screen.NoticeMessage, StringComparison.Ordinal);
        Assert.Equal(string.Empty, screen.StatusMessage);
    }

    [Fact]
    public async Task Starting_a_project_that_lacks_a_package_says_which_and_starts_nothing()
    {
        var projects = new FakeProjectOperations().With(SampleProject());
        var setup = new FakeProjectEnvironmentSetup { Outcome = new() { Missing = [["PHP"], ["nginx", "Apache"]] } };
        var screen = Screen(projects, setup: setup);
        await screen.LoadCommand.ExecuteAsync(null);
        screen.Selected = screen.Projects[0];

        await screen.StartCommand.ExecuteAsync(null);

        Assert.Empty(projects.Operations);
        Assert.Contains(
            $"PHP{Strings.Projects_NeedsPackages_And}nginx{Strings.Projects_NeedsPackages_Or}Apache", screen.StatusMessage, StringComparison.Ordinal);

        // Once they are installed, the same button sets the project up and starts it.
        setup.Outcome = new() { EnvironmentName = "PHP, nginx" };
        await screen.StartCommand.ExecuteAsync(null);
        Assert.Single(projects.Operations);
    }

    [Fact]
    public async Task Choosing_another_version_moves_the_project_and_showing_one_does_not()
    {
        var setup = new FakeProjectEnvironmentSetup { Runtime = Runtime("8.5.9", "8.5.9", "8.3.33") };
        var screen = Screen(new FakeProjectOperations().With(SampleProject()).With(SampleProject("blog")), setup: setup);

        await screen.LoadCommand.ExecuteAsync(null);
        screen.Selected = screen.Projects[1];
        var shown = Assert.Single(screen.Runtimes);
        Assert.Equal(("PHP", "8.5.9"), (shown.Name, shown.Version));
        Assert.Equal(["8.5.9", "8.3.33"], shown.Versions);
        Assert.Empty(setup.Used);

        shown.Version = "8.3.33";
        await screen.ChangingRuntime;
        Assert.Equal(["php 8.3.33"], setup.Used);
        Assert.Equal("8.3.33", Assert.Single(screen.Runtimes).Version);
        Assert.Contains("PHP 8.3.33", screen.NoticeMessage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_environment_list_shows_the_one_that_is_assigned()
    {
        var environments = new FakeEnvironmentOperations();
        var environment = (await environments.CreateAsync(new CreateEnvironmentRequest { Name = "PHP and nginx" })).Value!;
        var project = SampleProject();
        var projects = new FakeProjectOperations().With(project).With(SampleProject("draft"));
        await projects.AssignEnvironmentAsync(project.Id, environment.Id);
        var screen = Screen(projects, environments);

        await screen.LoadCommand.ExecuteAsync(null);

        screen.Selected = screen.Projects.Single(item => item.Id == project.Id);
        Assert.Equal("PHP and nginx", screen.SelectedEnvironmentToAssign?.Name);
        screen.Selected = screen.Projects.Single(item => item.Id != project.Id);
        Assert.Null(screen.SelectedEnvironmentToAssign);
    }

    [Fact]
    public async Task A_refused_version_leaves_the_real_one_on_screen()
    {
        var setup = new FakeProjectEnvironmentSetup
        {
            Runtime = Runtime("8.5.9", "8.5.9", "8.3.33"),
            RuntimeRefusal = Problem.Error(ProblemCodes.RequestedVersionNotInstalled),
        };

        var screen = Screen(new FakeProjectOperations().With(SampleProject()), setup: setup);
        await screen.LoadCommand.ExecuteAsync(null);
        screen.Selected = screen.Projects[0];

        screen.Runtimes[0].Version = "8.3.33";
        await screen.ChangingRuntime;

        Assert.Equal("8.5.9", screen.Runtimes[0].Version);
        Assert.NotEqual(string.Empty, screen.StatusMessage);
        Assert.Single(setup.Used);
    }

    [Fact]
    public async Task A_project_that_runs_no_code_shows_no_versions()
    {
        var screen = Screen(new FakeProjectOperations().With(SampleProject()));

        await screen.LoadCommand.ExecuteAsync(null);

        Assert.Empty(screen.Runtimes);
    }

    [Fact]
    public async Task One_the_project_does_not_have_says_so_and_can_be_chosen()
    {
        Assert.True(PackageId.TryCreate("node", out var node));
        var setup = new FakeProjectEnvironmentSetup
        {
            Runtime = Runtime("8.5.9", "8.5.9"),
            Unused = new ProjectRuntime { PackageId = node.Value, Name = "Node.js", Version = null, Installed = ["24.18.1", "22.23.2"] },
        };
        var screen = Screen(new FakeProjectOperations().With(SampleProject()), setup: setup);
        await screen.LoadCommand.ExecuteAsync(null);
        screen.Selected = screen.Projects[0];

        Assert.Equal([Strings.Projects_Runtime_None, "24.18.1", "22.23.2"], screen.Runtimes[1].Versions);
        Assert.Equal(Strings.Projects_Runtime_None, screen.Runtimes[1].Version);

        screen.Runtimes[1].Version = "22.23.2";
        await screen.ChangingRuntime;
        Assert.Equal(["node 22.23.2"], setup.Used);
    }

    private static ProjectRuntime Runtime(string version, params string[] installed) => new()
    {
        PackageId = PackageId.TryCreate("php", out var id) ? id.Value : default,
        Name = "PHP",
        Version = version,
        Installed = installed,
    };

    [Fact]
    public async Task The_terminal_opens_for_the_selected_project_and_a_failure_is_said()
    {
        var terminal = new FakeTerminalService();
        var screen = Screen(new FakeProjectOperations().With(SampleProject()), terminal: terminal);
        Assert.False(screen.OpenTerminalCommand.CanExecute(null));

        await screen.LoadCommand.ExecuteAsync(null);
        screen.Selected = screen.Projects[0];
        await screen.OpenTerminalCommand.ExecuteAsync(null);
        Assert.Single(terminal.Opened);
        Assert.Equal(string.Empty, screen.StatusMessage);

        terminal.Opens = false;
        await screen.OpenTerminalCommand.ExecuteAsync(null);
        Assert.Equal(Strings.Projects_TerminalFailed, screen.StatusMessage);
    }

    [Fact]
    public void What_the_user_typed_is_never_replaced()
    {
        var projects = new FakeProjectOperations();
        projects.Recognises[@"D:\work\shop"] = ("laravel", "Laravel");
        var screen = Screen(projects);
        screen.NewProjectName = "My shop";
        screen.NewProjectType = "custom";

        screen.NewProjectLocation = @"D:\work\shop";

        Assert.Equal(("My shop", "custom"), (screen.NewProjectName, screen.NewProjectType));
    }

    [Fact]
    public void Clearing_the_location_clears_the_identification_message()
    {
        var screen = Screen(new FakeProjectOperations());

        screen.NewProjectLocation = @"D:\work\shop";
        Assert.NotEqual(string.Empty, screen.IdentificationMessage);

        screen.NewProjectLocation = string.Empty;
        Assert.Equal(string.Empty, screen.IdentificationMessage);
    }

    // ---- The folder the browser opens ----

    private static async Task<(ProjectsViewModel Screen, FakeProjectOperations Projects, ProjectId Id)> WithFolderAsync(string? picked, bool isRunning = false)
    {
        var project = SampleProject();
        var projects = new FakeProjectOperations().With(project);

        if (isRunning)
        {
            projects.Elsewhere(project.Id, running: true);
        }

        await projects.ConfigureAsync(new ConfigureProjectRequest
        {
            ProjectId = project.Id,
            Values = new Dictionary<string, string>(StringComparer.Ordinal) { ["publicFolder"] = "web", ["kept"] = "as it was" },
        });

        var screen = Screen(projects, dialogs: new FakeDialogService { PickedFolder = picked is null ? null : Path.Combine(project.Location, picked) });
        await screen.LoadCommand.ExecuteAsync(null);
        screen.Selected = screen.Projects[0];

        return (screen, projects, project.Id);
    }

    [Fact]
    public async Task The_folder_the_browser_opens_is_chosen_and_nothing_else_that_was_saved_is_lost()
    {
        var (screen, projects, id) = await WithFolderAsync(Path.Combine("site", "dist"));
        Assert.Contains("web", screen.PublicFolderText, StringComparison.Ordinal);

        await screen.ChoosePublicFolderCommand.ExecuteAsync(null);

        var values = (await projects.GetConfigurationAsync(id)).Value!.Values;
        Assert.Equal(("site/dist", "as it was"), (values["publicFolder"], values["kept"]));
        Assert.Equal("site/dist", screen.PublicFolder);

        await screen.FindPublicFolderCommand.ExecuteAsync(null);

        Assert.Equal(["kept"], (await projects.GetConfigurationAsync(id)).Value!.Values.Keys);
        Assert.Equal(Strings.Projects_PublicFolder_Found, screen.PublicFolderText);
        Assert.False(screen.FindPublicFolderCommand.CanExecute(null));
    }

    [Theory]
    [InlineData("..", true)]
    [InlineData(null, false)]
    public async Task A_folder_outside_the_project_or_none_changes_nothing(string? picked, bool isSaid)
    {
        var (screen, projects, id) = await WithFolderAsync(picked);

        await screen.ChoosePublicFolderCommand.ExecuteAsync(null);

        Assert.Equal("web", (await projects.GetConfigurationAsync(id)).Value!.Values["publicFolder"]);
        Assert.Equal(isSaid ? Strings.Projects_PublicFolder_Outside : string.Empty, screen.StatusMessage);
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public async Task A_project_that_runs_is_started_again_so_that_its_web_server_reads_it(bool isRunning, int starts)
    {
        var (screen, projects, id) = await WithFolderAsync("dist", isRunning);
        var before = projects.Operations.Count(entry => entry == $"start:{id.Value}");

        await screen.ChoosePublicFolderCommand.ExecuteAsync(null);

        Assert.Equal(starts, projects.Operations.Count(entry => entry == $"start:{id.Value}") - before);
    }

    [Fact]
    public async Task The_folder_of_one_project_is_not_shown_for_another()
    {
        var (screen, projects, _) = await WithFolderAsync("dist");
        projects.With(SampleProject("second"));
        await screen.LoadCommand.ExecuteAsync(null);

        screen.Selected = screen.Projects.Single(row => row.Name == "second");

        Assert.Empty(screen.PublicFolder);
    }

    // ---- Starting, stopping and restarting (T-308; `04`, CR-43, CR-46) ----

    [Fact]
    public async Task Starting_the_selected_project_asks_the_module_and_re_reads_the_row()
    {
        var project = SampleProject();
        var projects = new FakeProjectOperations().With(project);

        var screen = Screen(projects);
        await screen.LoadCommand.ExecuteAsync(null);

        screen.Selected = screen.Projects[0];

        await screen.StartCommand.ExecuteAsync(null);

        Assert.Equal($"start:{project.Id.Value}", Assert.Single(projects.Operations));

        // Running because the Project was asked about again afterwards, not because the screen
        // asked for a start and took its own request for the answer.
        Assert.Equal(ProjectText.Status(ProjectStatus.Running), screen.Selected!.Status);
    }

    [Fact]
    public async Task Stopping_the_selected_project_asks_the_module_and_the_row_stops_reading_as_running()
    {
        var project = SampleProject();
        var projects = new FakeProjectOperations().With(project);

        var screen = Screen(projects);
        await screen.LoadCommand.ExecuteAsync(null);

        screen.Selected = screen.Projects[0];

        await screen.StartCommand.ExecuteAsync(null);
        Assert.Equal(ProjectText.Status(ProjectStatus.Running), screen.Selected!.Status);

        await screen.StopCommand.ExecuteAsync(null);

        Assert.Equal([$"start:{project.Id.Value}", $"stop:{project.Id.Value}"], projects.Operations);
        Assert.NotEqual(ProjectText.Status(ProjectStatus.Running), screen.Selected!.Status);
    }

    [Fact]
    public async Task A_stop_that_left_services_running_says_which_and_for_whom()
    {
        var projects = new FakeProjectOperations
        {
            StopNotice = Problem.Warning(ProblemCodes.ProjectServicesKept, "blog", "nginx 1.31.6"),
        }.With(SampleProject());
        var screen = Screen(projects);
        await screen.LoadCommand.ExecuteAsync(null);

        await screen.StopCommand.ExecuteAsync(screen.Projects[0]);

        Assert.Contains("blog", screen.Projects[0].Notice, StringComparison.Ordinal);
        Assert.Contains("nginx 1.31.6", screen.Projects[0].Notice, StringComparison.Ordinal);
        Assert.Empty(screen.Projects[0].Failure);
    }

    [Fact]
    public async Task Restarting_asks_the_module_for_a_restart_rather_than_a_stop_and_a_start()
    {
        var project = SampleProject();
        var projects = new FakeProjectOperations().With(project);

        var screen = Screen(projects);
        await screen.LoadCommand.ExecuteAsync(null);

        screen.Selected = screen.Projects[0];

        await screen.RestartCommand.ExecuteAsync(null);

        Assert.Equal($"restart:{project.Id.Value}", Assert.Single(projects.Operations));
    }

    [Fact]
    public async Task A_refused_start_reports_why_and_the_reason_survives_the_reload_that_follows_it()
    {
        var refusal = Problem.Error(ProblemCodes.ProjectServiceStartFailed, detail: "php");

        var project = SampleProject();
        var projects = new FakeProjectOperations { StartRefusal = refusal }.With(project);

        var screen = Screen(projects);
        await screen.LoadCommand.ExecuteAsync(null);

        screen.Selected = screen.Projects[0];

        // Registered meanwhile, so the second row can only appear if a refusal is still
        // followed by a re-read — which is when the user most needs to see where things stand.
        projects.With(SampleProject("blog"));

        await screen.StartCommand.ExecuteAsync(null);

        Assert.Equal(2, screen.Projects.Count);

        // LoadAsync clears the message before it reads. A refusal that vanished in the refresh
        // meant to explain it would leave the user nothing to act on.
        Assert.Equal(ProblemText.Describe(refusal), screen.StatusMessage);
        Assert.NotEqual(ProjectText.Status(ProjectStatus.Running), screen.Selected!.Status);
    }

    [Fact]
    public async Task Nothing_is_opened_until_a_row_is_and_reading_again_keeps_it_open()
    {
        var screen = Screen(new FakeProjectOperations().With(SampleProject()).With(SampleProject("blog")));
        await screen.LoadCommand.ExecuteAsync(null);
        Assert.Null(screen.Selected);

        var row = screen.Projects[0];
        screen.ToggleDetailsCommand.Execute(row);
        Assert.Same(row, screen.Selected);
        screen.EditedName = "half-typed";

        await screen.LoadCommand.ExecuteAsync(null);
        Assert.Same(row, screen.Selected);
        Assert.Same(row, screen.Projects[0]);
        Assert.Equal("half-typed", screen.EditedName);

        screen.ToggleDetailsCommand.Execute(row);
        Assert.Null(screen.Selected);
    }

    [Fact]
    public async Task A_row_is_started_and_stopped_by_its_own_buttons_whichever_row_is_open()
    {
        var projects = new FakeProjectOperations().With(SampleProject()).With(SampleProject("blog"));
        var screen = Screen(projects);
        await screen.LoadCommand.ExecuteAsync(null);
        var (open, other) = (screen.Projects[0], screen.Projects[1]);
        screen.Selected = open;

        await screen.StartCommand.ExecuteAsync(other);
        Assert.True(other.IsRunning);
        Assert.False(open.IsRunning);
        Assert.Equal(Strings.Format(nameof(Strings.Services_Summary), 1, 2), screen.Summary);

        await screen.StopCommand.ExecuteAsync(other);
        Assert.False(other.IsRunning);
        Assert.Same(open, screen.Selected);
        Assert.Equal([$"start:{other.Id.Value}", $"stop:{other.Id.Value}"], projects.Operations);
    }

    [Fact]
    public async Task What_went_wrong_is_said_on_the_project_it_is_about()
    {
        var refusal = Problem.Error(ProblemCodes.ProjectServiceStartFailed, detail: "php");
        var projects = new FakeProjectOperations { StartRefusal = refusal }.With(SampleProject()).With(SampleProject("blog"));
        var screen = Screen(projects);
        await screen.LoadCommand.ExecuteAsync(null);
        var (quiet, refused) = (screen.Projects[0], screen.Projects[1]);

        await screen.StartCommand.ExecuteAsync(refused);
        Assert.Equal(ProblemText.Describe(refusal), refused.Failure);
        Assert.Equal((string.Empty, string.Empty), (quiet.Failure, screen.PageStatus));

        // The next thing that is done is about something else.
        await screen.OpenTerminalCommand.ExecuteAsync(quiet);
        Assert.Equal(string.Empty, refused.Failure);
    }

    [Fact]
    public async Task No_form_opens_by_itself_and_a_folder_that_was_added_opens_its_page()
    {
        // With nothing here yet the list offers the ways to begin. One of them is not chosen for the user.
        var empty = Screen(new FakeProjectOperations());
        await empty.LoadCommand.ExecuteAsync(null);
        Assert.Equal((true, ProjectsMode.List), (empty.IsEmpty, empty.Mode));

        empty.ShowAddingCommand.Execute(null);
        empty.NewProjectName = "shop";
        empty.CancelAddingCommand.Execute(null);
        Assert.Equal((false, string.Empty), (empty.IsAdding, empty.NewProjectName));

        var some = Screen(new FakeProjectOperations().With(SampleProject()));
        await some.LoadCommand.ExecuteAsync(null);
        Assert.False(some.IsEmpty);

        some.ShowAddingCommand.Execute(null);
        some.NewProjectLocation = @"D:\work\blog";
        some.NewProjectName = "blog";
        some.NewProjectType = "sample-type";
        await some.RegisterCommand.ExecuteAsync(null);
        Assert.False(some.IsAdding);
        Assert.Equal(("blog", ProjectsMode.Project), (some.Selected?.Name, some.Mode));
    }

    [Fact]
    public async Task Another_environment_is_confirmed_and_the_one_in_use_is_not()
    {
        var environments = new FakeEnvironmentOperations();
        var used = (await environments.CreateAsync(new CreateEnvironmentRequest { Name = "in use" })).Value!;
        await environments.CreateAsync(new CreateEnvironmentRequest { Name = "other" });
        var project = SampleProject();
        var projects = new FakeProjectOperations().With(project);
        await projects.AssignEnvironmentAsync(project.Id, used.Id);
        var screen = Screen(projects, environments);
        await screen.LoadCommand.ExecuteAsync(null);
        screen.Selected = screen.Projects[0];
        Assert.False(screen.OffersEnvironment);

        screen.SelectedEnvironmentToAssign = screen.AvailableEnvironments.Single(option => option.Name == "other");
        Assert.True(screen.OffersEnvironment);

        await screen.AssignEnvironmentCommand.ExecuteAsync(null);
        Assert.False(screen.OffersEnvironment);
    }

    [Fact]
    public async Task The_folder_opens_and_a_missing_one_is_said_on_the_row()
    {
        var dialogs = new FakeDialogService { OpensFolders = false };
        var screen = Screen(new FakeProjectOperations().With(SampleProject()), dialogs: dialogs);
        await screen.LoadCommand.ExecuteAsync(null);

        screen.OpenProjectFolderCommand.Execute(screen.Projects[0]);

        Assert.Equal([@"D:\work\shop"], dialogs.OpenedFolders);
        Assert.Contains(@"D:\work\shop", screen.Projects[0].Failure, StringComparison.Ordinal);
    }

    [Fact]
    public void Nothing_starts_stops_or_restarts_with_no_project_selected()
    {
        var screen = Screen(new FakeProjectOperations());

        Assert.Null(screen.Selected);
        Assert.False(screen.StartCommand.CanExecute(null));
        Assert.False(screen.StopCommand.CanExecute(null));
        Assert.False(screen.RestartCommand.CanExecute(null));
    }

    [Fact]
    public async Task A_refused_stop_says_so_and_the_project_still_reads_as_running()
    {
        var project = SampleProject();
        var refusal = Problem.Error(ProblemCodes.ProjectServiceStopFailed, detail: "mariadb");

        var projects = new FakeProjectOperations { StopRefusal = refusal }.With(project);

        var screen = Screen(projects);
        await screen.LoadCommand.ExecuteAsync(null);

        screen.Selected = screen.Projects[0];

        await screen.StartCommand.ExecuteAsync(null);
        await screen.StopCommand.ExecuteAsync(null);

        // Both halves matter. A stop that was refused must say why, and the row must keep
        // reading as running — a screen that showed it stopped anyway would be reporting what
        // was asked for as what is, which is exactly what CR-34 consequence 4 forbids.
        Assert.Equal(ProblemText.Describe(refusal), screen.StatusMessage);
        Assert.Equal(ProjectText.Status(ProjectStatus.Running), screen.Selected!.Status);
    }
}
