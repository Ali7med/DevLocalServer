using DevServer.App.ViewModels;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.EnvironmentManager;
using DevServer.Core.Modules.PackageManager;
using DevServer.Core.Results;
using DevServer.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DevServer.Tests.Presentation;

/// <summary>The Environments screen: listing, validating and creating (T-304).</summary>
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

    private static EnvironmentsViewModel Screen(
        FakeEnvironmentOperations environments,
        FakeVersionManager versions,
        FakePackageIndexSource catalog) =>
        new(environments, versions, catalog, NullLogger<EnvironmentsViewModel>.Instance);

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
}
