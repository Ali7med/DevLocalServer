using DevServer.Core.Abstractions;
using DevServer.Core.Capabilities;
using DevServer.Core.Domain;
using DevServer.Core.Modules.EnvironmentManager;
using DevServer.Packages.Declarations;
using DevServer.Tests.Support;
using Xunit;

namespace DevServer.Tests.Capabilities;

/// <summary>Which tools a Project's terminal offers (CR-58).</summary>
public sealed class ProjectToolsTests
{
    private readonly FakeProjectStore _projects = new();
    private readonly FakeEnvironmentOperations _environments = new();
    private readonly Dictionary<PackageId, IReadOnlyList<InstallationRecord>> _installed = new()
    {
        [Id("runtime")] = [FakeVersionManager.Record(Id("runtime"), "8.5"), FakeVersionManager.Record(Id("runtime"), "8.3")],
        [Id("server")] = [FakeVersionManager.Record(Id("server"), "1.0")],
        [Id("database")] = [FakeVersionManager.Record(Id("database"), "11")],
        [Id("manager")] = [FakeVersionManager.Record(Id("manager"), "2.9")],
        [Id("compiler")] = [FakeVersionManager.Record(Id("compiler"), "2.1")],
    };

    [Fact]
    public async Task The_environment_s_versions_come_first_and_its_database_last()
    {
        var project = await ProjectAsync(("server", "1.0"), ("database", "11"), ("runtime", "8.3"));

        Assert.Equal(["runtime 8.3", "manager 2.9", "database 11"], await ToolsAsync(project));
    }

    [Fact]
    public async Task What_brings_everyday_names_is_there_only_for_who_uses_it_and_last()
    {
        var project = await ProjectAsync(("compiler", "2.1"), ("database", "11"));

        Assert.Equal(["manager 2.9", "runtime 8.5", "database 11", "compiler 2.1"], await ToolsAsync(project));
    }

    [Fact]
    public async Task Without_an_environment_the_default_versions_are_offered_and_no_database() =>
        Assert.Equal(["manager 2.9", "runtime 8.5"], await ToolsAsync(await ProjectAsync()));

    [Fact]
    public async Task A_version_that_is_gone_is_not_replaced_by_another() =>
        Assert.Equal(["manager 2.9"], await ToolsAsync(await ProjectAsync(("runtime", "8.1"))));

    [Fact]
    public async Task The_other_versions_of_its_tools_are_named_and_not_what_it_does_not_use()
    {
        var project = await ProjectAsync(("runtime", "8.3"));
        var none = await ProjectAsync(("runtime", "8.1"));

        Assert.Equal([_installed[Id("runtime")][0].InstallRoot], (await ToolsetAsync(project)).OtherVersions);
        Assert.Equal(_installed[Id("runtime")].Select(record => record.InstallRoot), (await ToolsetAsync(none)).OtherVersions);
    }

    [Theory]
    [InlineData("php", "")]
    [InlineData("composer", "")]
    [InlineData("git", "cmd")]
    [InlineData("mariadb", "bin")]
    [InlineData("postgresql", "bin")]
    [InlineData("rust", "bin")]
    [InlineData("w64devkit", "w64devkit/bin")]
    [InlineData("laravel-cli", "")]
    public void The_shipped_declarations_say_where_the_program_is(string package, string folder)
    {
        var provider = ShippedDeclarations.Provider();

        var record = FakeVersionManager.Record(Id(package), "1");

        Assert.Equal(
            Path.TrimEndingDirectorySeparator(Path.Combine(record.InstallRoot, folder.Replace('/', '\\'))),
            Path.TrimEndingDirectorySeparator(new DeclaredCommandSource(provider).DirectoryOf(record)!));
    }

    [Theory]
    [InlineData("phpmyadmin")]
    [InlineData("adminer")]
    [InlineData("mailpit")]
    public void A_page_has_nothing_to_type(string package)
    {
        var provider = ShippedDeclarations.Provider();

        Assert.Null(new DeclaredCommandSource(provider).DirectoryOf(FakeVersionManager.Record(Id(package), "1")));
    }

    private async Task<IReadOnlyList<string>> ToolsAsync(ProjectId project) =>
        [.. (await ToolsetAsync(project)).Tools.Select(tool => $"{tool.Name} {tool.Version}")];

    private async Task<ProjectToolset> ToolsetAsync(ProjectId project)
    {
        var tools = new ProjectTools(
            _projects,
            _environments,
            new FakeVersionManager { Installed = _installed },
            new FakePackageIndexSource
            {
                Packages =
                [
                    FakePackageIndexSource.Summary("compiler") with { OnlyWhereUsed = true },
                    FakePackageIndexSource.Summary("database", PackageType.DatabaseServer),
                    FakePackageIndexSource.Summary("manager"),
                    FakePackageIndexSource.Summary("server", PackageType.WebServer),
                    FakePackageIndexSource.Summary("runtime", PackageType.Runtime),
                    FakePackageIndexSource.Summary("not-installed"),
                ],
            },
            new AtTheRoot());

        return (await tools.ForAsync(project)).Value!;
    }

    private async Task<ProjectId> ProjectAsync(params (string Package, string Version)[] supplies)
    {
        Assert.True(ProjectType.TryCreate("site", out var type));
        var project = ProjectId.New();
        await _projects.AddAsync(new Project
        {
            Id = project, Name = "shop", Location = @"D:\shop", Type = type.Value, Origin = ProjectOrigin.Registered, RegisteredAt = DateTimeOffset.UnixEpoch,
        });

        if (supplies.Length > 0)
        {
            var environment = await _environments.CreateAsync(new CreateEnvironmentRequest
            {
                Name = "E",
                Supplies = [.. supplies.Select(entry => new SuppliedPackage { PackageId = Id(entry.Package), Version = entry.Version })],
            });

            await _projects.SetAssignedEnvironmentAsync(project, environment.Value!.Id);
        }

        return project;
    }

    private static PackageId Id(string value) => PackageId.TryCreate(value, out var id) ? id.Value : throw new ArgumentException(value);

    private sealed class AtTheRoot : IDeclaredCommandSource
    {
        public string? DirectoryOf(InstallationRecord record) => record.InstallRoot;
    }
}
