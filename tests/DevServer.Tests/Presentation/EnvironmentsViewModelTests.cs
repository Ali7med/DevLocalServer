using DevServer.App.Presentation;
using DevServer.App.ViewModels;
using DevServer.Core.Abstractions;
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
/// The Environments screen: listing, validating, creating and activating (T-304, T-309).
/// </summary>
public sealed class EnvironmentsViewModelTests
{
    private static PackageId Id(string value)
    {
        Assert.True(PackageId.TryCreate(value, out var id));
        return id.Value;
    }

    private static PackageSummary Summary(string packageId, string name) => new()
    {
        PackageId = Id(packageId),
        Name = name,
        Type = PackageType.CommandLineTool,
        Revision = "1",
        Versions = [],
    };

    private static DevelopmentEnvironment Stack(string name = "PHP stack") => new()
    {
        Id = EnvironmentId.New(),
        Name = name,
        Supplies = [new SuppliedPackage { PackageId = Id("php"), Version = "8.3.14" }],
        CreatedAt = DateTimeOffset.UnixEpoch,
    };

    private static EnvironmentsViewModel Screen(
        FakeEnvironmentOperations environments,
        FakeVersionManager versions,
        FakePackageIndexSource catalog,
        FakeSuppliedServiceControl? supplied = null,
        FakeProjectOperations? projects = null,
        FakeFixes? fixes = null) =>
        // The last one is optional because most of these tests are about listing and creating,
        // where nothing is running and an empty observation is the honest one. The activation
        // tests pass their own, arranged with what the machine is holding.
        new(
            environments,
            versions,
            catalog,
            supplied ?? new FakeSuppliedServiceControl(),
            projects ?? new FakeProjectOperations(),
            fixes ?? new FakeFixes(), NullLogger<EnvironmentsViewModel>.Instance);

    [Fact]
    public async Task Loading_lists_every_environment_with_its_validated_status()
    {
        var environment = new DevelopmentEnvironment
        {
            Id = EnvironmentId.New(),
            Name = "PHP stack",
            Supplies = [new SuppliedPackage { PackageId = Id("php"), Version = "8.3.14" }],
            CreatedAt = DateTimeOffset.UnixEpoch,
        };

        var environments = new FakeEnvironmentOperations().With(environment);
        environments.Reports[environment.Id] = new EnvironmentReport
        {
            EnvironmentId = environment.Id,
            Status = EnvironmentStatus.Ready,
        };

        var screen = Screen(environments, new FakeVersionManager(), new FakePackageIndexSource());

        await screen.LoadCommand.ExecuteAsync(null);

        var row = Assert.Single(screen.Environments);

        Assert.Equal("PHP stack", row.Name);
        Assert.True(row.IsReady);
        Assert.False(screen.IsEmpty);
    }

    [Fact]
    public async Task An_incomplete_environment_names_what_is_missing()
    {
        var environment = new DevelopmentEnvironment
        {
            Id = EnvironmentId.New(),
            Name = "PHP stack",
            Supplies = [new SuppliedPackage { PackageId = Id("mariadb"), Version = "11.4.4" }],
            CreatedAt = DateTimeOffset.UnixEpoch,
        };

        var environments = new FakeEnvironmentOperations().With(environment);
        environments.Reports[environment.Id] = new EnvironmentReport
        {
            EnvironmentId = environment.Id,
            Status = EnvironmentStatus.Incomplete,
            Unmet =
            [
                new UnmetRequirement
                {
                    Requirement = new PackageRequirement { PackageId = Id("mariadb") },
                    Reason = UnmetReason.NotInstalled,
                },
            ],
        };

        var screen = Screen(environments, new FakeVersionManager(), new FakePackageIndexSource());

        await screen.LoadCommand.ExecuteAsync(null);

        var row = Assert.Single(screen.Environments);

        Assert.True(row.IsIncomplete);
        Assert.False(row.IsReady);
        Assert.Single(row.Unmet);
    }

    [Fact]
    public async Task Only_installed_packages_are_offered_as_supplies()
    {
        var record = FakeVersionManager.Record(Id("php"), "8.3.14");

        var screen = Screen(
            new FakeEnvironmentOperations(),
            new FakeVersionManager
            {
                Installed = new Dictionary<PackageId, IReadOnlyList<InstallationRecord>>
                {
                    [Id("php")] = [record],
                    [Id("git")] = [],
                },
            },
            new FakePackageIndexSource { Packages = [Summary("php", "PHP"), Summary("git", "Git")] });

        await screen.LoadCommand.ExecuteAsync(null);

        var offered = Assert.Single(screen.AvailablePackages);
        Assert.Equal("PHP", offered.Name);
        Assert.Equal(["8.3.14"], offered.Versions);
    }

    [Fact]
    public async Task Creating_an_environment_carries_the_staged_supplies_and_clears_the_form()
    {
        var record = FakeVersionManager.Record(Id("php"), "8.3.14");
        var environments = new FakeEnvironmentOperations();

        var screen = Screen(
            environments,
            new FakeVersionManager
            {
                Installed = new Dictionary<PackageId, IReadOnlyList<InstallationRecord>>
                {
                    [Id("php")] = [record],
                },
            },
            new FakePackageIndexSource { Packages = [Summary("php", "PHP")] });

        await screen.LoadCommand.ExecuteAsync(null);

        screen.NewName = "PHP stack";
        screen.SelectedSupplyPackage = screen.AvailablePackages[0];
        screen.SelectedSupplyVersion = "8.3.14";
        screen.AddSupplyCommand.Execute(null);

        Assert.Single(screen.PendingSupplies);

        await screen.CreateCommand.ExecuteAsync(null);

        var created = Assert.Single(environments.Created);
        Assert.Equal("PHP stack", created.Name);
        Assert.Equal(Id("php"), Assert.Single(created.Supplies).PackageId);

        Assert.Equal(string.Empty, screen.NewName);
        Assert.Empty(screen.PendingSupplies);
        Assert.False(screen.IsAdding);
    }

    [Fact]
    public async Task A_refused_creation_leaves_the_form_and_reports_why()
    {
        var environments = new FakeEnvironmentOperations
        {
            CreateRefusal = Problem.Error(ProblemCodes.EnvironmentDuplicateSuppliedPackage, detail: "php"),
        };

        var screen = Screen(environments, new FakeVersionManager(), new FakePackageIndexSource());

        screen.NewName = "PHP stack";

        await screen.CreateCommand.ExecuteAsync(null);

        Assert.Empty(environments.Created);
        Assert.NotEqual(string.Empty, screen.StatusMessage);
        Assert.Equal("PHP stack", screen.NewName);
    }

    [Fact]
    public async Task The_newest_version_is_chosen_and_nothing_is_created_without_a_package()
    {
        var screen = Screen(
            new FakeEnvironmentOperations(),
            new FakeVersionManager
            {
                Installed = new Dictionary<PackageId, IReadOnlyList<InstallationRecord>>
                {
                    [Id("php")] = [FakeVersionManager.Record(Id("php"), "8.5.9"), FakeVersionManager.Record(Id("php"), "8.3.14")],
                },
            },
            new FakePackageIndexSource { Packages = [Summary("php", "PHP")] });
        await screen.LoadCommand.ExecuteAsync(null);
        Assert.False(screen.IsAdding);

        screen.ShowAddingCommand.Execute(null);
        screen.NewName = "PHP stack";
        screen.SelectedSupplyPackage = screen.AvailablePackages[0];
        Assert.Equal("8.5.9", screen.SelectedSupplyVersion);
        Assert.False(screen.CreateCommand.CanExecute(null));

        // Reading again leaves the form as it was.
        screen.SelectedSupplyVersion = "8.3.14";
        await screen.LoadCommand.ExecuteAsync(null);
        Assert.Equal("8.3.14", screen.SelectedSupplyVersion);

        screen.AddSupplyCommand.Execute(null);
        Assert.True(screen.CreateCommand.CanExecute(null));

        screen.CancelAddingCommand.Execute(null);
        Assert.Empty(screen.PendingSupplies);
        Assert.False(screen.IsAdding);
    }

    [Fact]
    public async Task A_row_says_who_uses_it_and_stays_open_when_the_list_is_read_again()
    {
        var environment = Stack();
        Assert.True(ProjectType.TryCreate("php", out var type));
        var project = new Project
        {
            Id = ProjectId.New(),
            Name = "Shop",
            Location = "shop",
            Type = type.Value,
            Origin = ProjectOrigin.Registered,
            RegisteredAt = DateTimeOffset.UnixEpoch,
        };
        var projects = new FakeProjectOperations().With(project);
        await projects.AssignEnvironmentAsync(project.Id, environment.Id);
        var screen = Screen(
            new FakeEnvironmentOperations().With(environment).With(Stack("Other")),
            new FakeVersionManager(), new FakePackageIndexSource(), projects: projects);

        await screen.LoadCommand.ExecuteAsync(null);
        Assert.Null(screen.Selected);
        var row = screen.Environments.Single(item => item.Id == environment.Id);
        Assert.Contains("Shop", row.UsedBy, StringComparison.Ordinal);
        Assert.DoesNotContain("Shop", screen.Environments.Single(item => item != row).UsedBy, StringComparison.Ordinal);

        screen.ToggleDetailsCommand.Execute(row);
        await screen.LoadCommand.ExecuteAsync(null);
        Assert.Same(row, screen.Selected);
        Assert.Contains(row, screen.Environments);
    }

    // ---- Activation and deactivation (T-309; `05`, CR-46) ----

    [Fact]
    public async Task One_that_is_partly_running_can_be_started_and_stopped()
    {
        var environment = Stack() with
        {
            Supplies =
            [
                new SuppliedPackage { PackageId = Id("php"), Version = "8.3.14" },
                new SuppliedPackage { PackageId = Id("nginx"), Version = "1.31.6" },
                new SuppliedPackage { PackageId = Id("composer"), Version = "2.9.0" },
            ],
        };
        var supplied = new FakeSuppliedServiceControl();
        supplied.Running.Add("php");
        supplied.Unreadable.Add("composer");
        var environments = new FakeEnvironmentOperations().With(environment);
        environments.Reports[environment.Id] = new EnvironmentReport { EnvironmentId = environment.Id, Status = EnvironmentStatus.Stopped };
        var screen = Screen(environments, new FakeVersionManager(), new FakePackageIndexSource(), supplied);

        await screen.LoadCommand.ExecuteAsync(null);

        var row = screen.Environments[0];
        Assert.False(row.IsRunning);
        Assert.True(row.HasRunning);
        Assert.Equal(ServiceIndicator.Impaired, row.Indicator);
        Assert.Contains("1", row.Status, StringComparison.Ordinal);
        Assert.Contains("2", row.Status, StringComparison.Ordinal);
        Assert.Equal([true, true, false], row.Packages.Select(package => package.HasService));
    }

    [Fact]
    public async Task Activating_the_selected_environment_asks_the_module_and_re_reads_its_status()
    {
        var environment = Stack();

        var environments = new FakeEnvironmentOperations().With(environment);
        environments.Reports[environment.Id] = new EnvironmentReport
        {
            EnvironmentId = environment.Id,
            Status = EnvironmentStatus.Ready,
        };

        var screen = Screen(environments, new FakeVersionManager(), new FakePackageIndexSource());

        await screen.LoadCommand.ExecuteAsync(null);

        screen.Selected = screen.Environments[0];
        Assert.False(screen.Environments[0].IsRunning);

        // What the machine will say once it is up. The row reaches it only if the screen asks
        // again after the activation, rather than believing what it just requested.
        environments.Reports[environment.Id] = new EnvironmentReport
        {
            EnvironmentId = environment.Id,
            Status = EnvironmentStatus.Running,
        };

        await screen.ActivateCommand.ExecuteAsync(null);

        Assert.Equal($"activate:{environment.Id.Value}", Assert.Single(environments.Operations));
        Assert.True(screen.Environments[0].IsRunning);
    }

    [Fact]
    public async Task Deactivating_the_selected_environment_asks_the_module_to_stop_what_it_supplies()
    {
        var environment = Stack();
        var environments = new FakeEnvironmentOperations().With(environment);

        var screen = Screen(environments, new FakeVersionManager(), new FakePackageIndexSource());

        await screen.LoadCommand.ExecuteAsync(null);

        screen.Selected = screen.Environments[0];

        await screen.DeactivateCommand.ExecuteAsync(null);

        Assert.Equal($"deactivate:{environment.Id.Value}", Assert.Single(environments.Operations));
    }

    [Fact]
    public async Task A_refused_activation_reports_why_and_the_reason_survives_the_reload_that_follows_it()
    {
        var refusal = Problem.Error(ProblemCodes.EnvironmentActivationFailed, detail: "php");

        var environment = Stack();
        var environments = new FakeEnvironmentOperations { ActivationRefusal = refusal }.With(environment);

        var screen = Screen(environments, new FakeVersionManager(), new FakePackageIndexSource());

        await screen.LoadCommand.ExecuteAsync(null);

        screen.Selected = screen.Environments[0];

        // Defined meanwhile, so the second row can only appear if a refusal is still followed
        // by a re-read — which is exactly when a user needs to see where things now stand.
        environments.With(Stack("Node stack"));

        await screen.ActivateCommand.ExecuteAsync(null);

        Assert.Equal(2, screen.Environments.Count);

        // LoadAsync clears the message before it reads. A refusal that vanished in the refresh
        // meant to explain it would leave the user nothing to act on.
        Assert.Equal(ProblemText.Describe(refusal), screen.StatusMessage);
        Assert.Equal(screen.StatusMessage, screen.Environments.Single(row => row.Id == environment.Id).Failure);
        Assert.Empty(screen.PageStatus);
    }

    [Fact]
    public void Neither_activation_command_runs_with_no_environment_selected()
    {
        var screen = Screen(
            new FakeEnvironmentOperations(),
            new FakeVersionManager(),
            new FakePackageIndexSource());

        Assert.Null(screen.Selected);
        Assert.False(screen.ActivateCommand.CanExecute(null));
        Assert.False(screen.DeactivateCommand.CanExecute(null));
    }

    [Fact]
    public async Task An_activation_that_only_partly_took_effect_says_how_far_it_got()
    {
        var environment = Stack();
        var refusal = Problem.Error(ProblemCodes.EnvironmentActivationFailed, detail: "mariadb");

        var environments = new FakeEnvironmentOperations
        {
            // CR-46(b): the failure is contained, so most of the Environment is now running and
            // the two services that are not are named. Reporting only the refusal would tell the
            // user nothing took effect, on the outcome this design makes the ordinary one.
            ActivationOutcome = OperationResult.Partial(["php"], ["mariadb", "nginx"], refusal),
        }.With(environment);

        var screen = Screen(environments, new FakeVersionManager(), new FakePackageIndexSource());

        await screen.LoadCommand.ExecuteAsync(null);

        screen.Selected = screen.Environments[0];

        await screen.ActivateCommand.ExecuteAsync(null);

        Assert.Contains("mariadb", screen.StatusMessage, StringComparison.Ordinal);
        Assert.Contains("nginx", screen.StatusMessage, StringComparison.Ordinal);
        Assert.Contains(ProblemText.Describe(refusal), screen.StatusMessage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_environment_reads_as_running_only_when_the_machine_says_its_supplies_are()
    {
        var environment = Stack();
        var supplied = new FakeSuppliedServiceControl();
        supplied.Running.Add("php");

        // No arranged report, so the fake answers from the states the screen resolved — which is
        // the only way to tell an observation from a remembered flag.
        var environments = new FakeEnvironmentOperations().With(environment);

        var screen = Screen(
            environments, new FakeVersionManager(), new FakePackageIndexSource(), supplied);

        await screen.LoadCommand.ExecuteAsync(null);

        var request = Assert.Single(environments.StatusRequests);
        var state = Assert.Single(request.ServiceStates);

        Assert.Equal(Id("php"), state.PackageId);
        Assert.True(state.IsRunning);

        Assert.True(screen.Environments[0].IsRunning);
        Assert.False(screen.Environments[0].IsStopped);
    }

    [Fact]
    public async Task A_supply_whose_state_cannot_be_read_is_left_out_rather_than_called_stopped()
    {
        var environment = Stack();
        var supplied = new FakeSuppliedServiceControl();
        supplied.Unreadable.Add("php");

        var environments = new FakeEnvironmentOperations().With(environment);

        var screen = Screen(
            environments, new FakeVersionManager(), new FakePackageIndexSource(), supplied);

        await screen.LoadCommand.ExecuteAsync(null);

        // Empty rather than one state reading false: "nothing observed" and "observed to be
        // stopped" are different answers, and only one of them was true here.
        Assert.Empty(Assert.Single(environments.StatusRequests).ServiceStates);
        Assert.False(screen.Environments[0].IsStopped);
    }
}
