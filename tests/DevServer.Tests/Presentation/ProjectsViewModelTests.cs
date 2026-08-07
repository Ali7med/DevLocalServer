using DevServer.App.Presentation;
using DevServer.App.ViewModels;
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
/// The Projects screen: register, import, assign an Environment, verify, remove
/// (T-301–T-304, T-307, T-310).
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

    private static Project SampleProject(string name = "shop") => new()
    {
        Id = ProjectId.New(),
        Name = name,
        Location = @"D:\work\shop",
        Type = SampleType(),
        Origin = ProjectOrigin.Registered,
        RegisteredAt = DateTimeOffset.UnixEpoch,
    };

    private static ProjectsViewModel Screen(
        FakeProjectOperations projects,
        FakeEnvironmentOperations? environments = null,
        FakeDialogService? dialogs = null) =>
        new(
            projects,
            environments ?? new FakeEnvironmentOperations(),
            dialogs ?? new FakeDialogService(),
            NullLogger<ProjectsViewModel>.Instance);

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
    public async Task Importing_records_the_project_as_imported_rather_than_registered()
    {
        var projects = new FakeProjectOperations();
        var screen = Screen(projects);

        screen.NewProjectName = "shop";
        screen.NewProjectLocation = @"D:\work\shop";
        screen.NewProjectType = "sample-type";

        await screen.ImportCommand.ExecuteAsync(null);

        Assert.Equal(ProjectOrigin.Imported, Assert.Single(projects.Registered).Origin);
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
    }

    // ---- Type identification (T-303; `04`, CR-26) ----

    [Fact]
    public void Changing_the_location_asks_for_identification_and_shows_why_manual_selection_is_needed()
    {
        // `IdentifyTypeAsync` always refuses in this build (CR-26), carrying
        // `ProjectTypeIdentificationUnavailable` alongside `RequiresManualSelection` — the
        // real module's own shape, per `ProjectTypeIdentifier.Unavailable`'s remarks: "the
        // presentation layer can say 'this application cannot yet recognize project types'".
        // The screen still asks rather than assuming, so the day CR-26 is answered this is
        // the only place that has to change.
        var screen = Screen(new FakeProjectOperations());

        screen.NewProjectLocation = @"D:\work\shop";

        Assert.Equal(
            ProblemText.Describe(
                Problem.Warning(ProblemCodes.ProjectTypeIdentificationUnavailable, detail: @"D:\work\shop")),
            screen.IdentificationMessage);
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

    // ---- Per-project configuration (T-305; `05`, CR-5) ----

    [Fact]
    public async Task Selecting_a_project_loads_its_configuration()
    {
        var project = SampleProject();
        var projects = new FakeProjectOperations().With(project);

        await projects.ConfigureAsync(new ConfigureProjectRequest
        {
            ProjectId = project.Id,
            Values = new Dictionary<string, string>(StringComparer.Ordinal) { ["port"] = "3307" },
        });

        var screen = Screen(projects);
        await screen.LoadCommand.ExecuteAsync(null);

        screen.Selected = screen.Projects[0];

        var entry = Assert.Single(screen.ProjectConfigurationValues);
        Assert.Equal("port", entry.Key);
        Assert.Equal("3307", entry.Value);
    }

    [Fact]
    public async Task Adding_and_saving_a_configuration_value_persists_it()
    {
        var project = SampleProject();
        var projects = new FakeProjectOperations().With(project);

        var screen = Screen(projects);
        await screen.LoadCommand.ExecuteAsync(null);

        screen.Selected = screen.Projects[0];

        screen.NewProjectConfigKey = "port";
        screen.NewProjectConfigValue = "3307";
        screen.AddProjectConfigurationValueCommand.Execute(null);

        Assert.Single(screen.ProjectConfigurationValues);

        await screen.SaveProjectConfigurationCommand.ExecuteAsync(null);

        var read = await projects.GetConfigurationAsync(project.Id);
        Assert.Equal("3307", read.Value!.Values["port"]);
    }

    [Fact]
    public async Task Removing_a_staged_value_before_saving_drops_it()
    {
        var project = SampleProject();
        var projects = new FakeProjectOperations().With(project);

        await projects.ConfigureAsync(new ConfigureProjectRequest
        {
            ProjectId = project.Id,
            Values = new Dictionary<string, string>(StringComparer.Ordinal) { ["port"] = "3307" },
        });

        var screen = Screen(projects);
        await screen.LoadCommand.ExecuteAsync(null);

        screen.Selected = screen.Projects[0];

        var entry = Assert.Single(screen.ProjectConfigurationValues);
        screen.RemoveProjectConfigurationValueCommand.Execute(entry);

        Assert.Empty(screen.ProjectConfigurationValues);

        await screen.SaveProjectConfigurationCommand.ExecuteAsync(null);

        var read = await projects.GetConfigurationAsync(project.Id);
        Assert.Empty(read.Value!.Values);
    }

    [Fact]
    public async Task Selecting_a_different_project_reloads_configuration_rather_than_carrying_it_across()
    {
        var first = SampleProject("first");
        var second = SampleProject("second");
        var projects = new FakeProjectOperations().With(first).With(second);

        await projects.ConfigureAsync(new ConfigureProjectRequest
        {
            ProjectId = first.Id,
            Values = new Dictionary<string, string>(StringComparer.Ordinal) { ["port"] = "3307" },
        });

        var screen = Screen(projects);
        await screen.LoadCommand.ExecuteAsync(null);

        screen.Selected = screen.Projects.Single(p => p.Name == "first");
        Assert.Single(screen.ProjectConfigurationValues);

        screen.Selected = screen.Projects.Single(p => p.Name == "second");
        Assert.Empty(screen.ProjectConfigurationValues);
    }
}
