using DevServer.Core.Abstractions;
using DevServer.Core.Capabilities;
using DevServer.Core.Domain;
using DevServer.Core.Results;
using DevServer.Tests.Support;
using Xunit;

namespace DevServer.Tests.Capabilities;

/// <summary>Setting up a Project from its own file, and stopping that.</summary>
public sealed class ProjectBlueprintsTests
{
    private static readonly PackageId Store = PackageId.TryCreate("store", out var id) ? id.Value : default;
    private static readonly ProjectType Kind = ProjectType.TryCreate("acme", out var type) ? type.Value : default;

    private readonly FakeDatabases _databases = new();
    private readonly RunningWork _work = new();
    private readonly Dictionary<string, string> _settings = [];
    private readonly List<string> _ran = [];
    private readonly FakeProjectConfigurationStore _marks = new();
    private bool _isStopped;
    private bool _wasMarked;

    private Task<OperationResult<BlueprintOutcome>> BuildAsync()
    {
        var project = new Project
        {
            Id = ProjectId.New(), Name = "Shop", Location = "shop", Type = Kind, Origin = ProjectOrigin.Imported, RegisteredAt = DateTimeOffset.UnixEpoch,
        };
        var builder = new FakeProjectBuilder
        {
            During = program =>
            {
                _ran.Add(program);
                _wasMarked = _marks.Written[project.Id] is { IsUnfinished: true, IsPreparing: true, UnfilledDatabase: "shop" };

                if (program == "tables" && _isStopped)
                {
                    _work.Stop(_work.Current.Single().Id);
                }
            },
        };
        foreach (var (name, value) in _settings)
        {
            builder.Settings[name] = value;
        }

        var versions = new FakeVersionManager
        {
            Installed = new Dictionary<PackageId, IReadOnlyList<InstallationRecord>> { [Store] = [FakeVersionManager.Record(Store, "1")] },
        };

        return new ProjectBlueprints(
            new File(), new FakeProjectOperations().With(project), new FakeEnvironmentOperations(), versions, new FakePackageIndexSource(),
            new FakePackageConfigurationStore(), null!, new Installer(), null!, null!, new Types(), new FakeProjectTools(), builder,
            new Settings(), _databases, new FakeSuppliedServiceControl(), new ProjectActivity(), _work, _marks).BuildAsync(project.Id);
    }

    [Fact]
    public async Task Stopped_before_its_tables_are_there_the_new_database_is_taken_away()
    {
        // Left there it would pass for a complete one the next time, and never get its tables.
        _databases.Add(Store, "1", running: true);
        _isStopped = true;

        Assert.True((await BuildAsync()).IsCancelled);
        Assert.Equal(["make shop", "remove shop"], _databases.Operations);

        _isStopped = false;
        Assert.Equal("shop", (await BuildAsync()).Value!.DatabaseMade);
        Assert.Equal(["shop"], _databases.Content["store 1"]);
    }

    [Fact]
    public async Task Stopped_or_not_a_database_that_was_there_before_stays()
    {
        _databases.Add(Store, "1", running: true, "shop");
        _isStopped = true;

        Assert.True((await BuildAsync()).IsCancelled);
        Assert.Empty(_databases.Operations);
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("", true)]
    [InlineData("base64:mine", false)]
    public async Task Settings_that_were_written_before_it_was_stopped_still_get_their_key(string? key, bool isMade)
    {
        // The settings are there already, so by them alone it would pass for complete.
        _databases.Add(Store, "1", running: true, "shop");
        _settings["DB"] = "shop";

        if (key is not null)
        {
            _settings["KEY"] = key;
        }

        Assert.True((await BuildAsync()).IsSuccess);

        Assert.Equal(isMade, _ran.Contains("makekey"));
        Assert.DoesNotContain("tables", _ran.Take(isMade ? 2 : 1));
    }

    [Fact]
    public async Task It_is_written_down_while_it_goes_on_and_not_after()
    {
        _databases.Add(Store, "1", running: true);
        Assert.True((await BuildAsync()).IsSuccess);

        Assert.True(_wasMarked);
        var after = Assert.Single(_marks.Written.Values);
        Assert.Equal((false, false, null), (after.IsUnfinished, after.IsPreparing, after.UnfilledDatabase));
    }

    private sealed class File : IProjectBlueprintFile
    {
        public string Name => "file";

        public Task<OperationResult<ProjectBlueprint?>> ReadAsync(string folder, CancellationToken cancellationToken = default) =>
            Task.FromResult(OperationResult<ProjectBlueprint?>.Success(new ProjectBlueprint { Packages = [new WantedPackage(Store, "1")], Database = "shop" }));

        public Task<OperationResult<string>> WriteAsync(string folder, ProjectBlueprint blueprint, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class Installer : IPackageInstaller
    {
        public Task<OperationResult<IReadOnlyList<ApprovalItem>>> PreviewAsync(
            IReadOnlyList<WantedPackage> wanted, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<OperationResult<IReadOnlyList<InstallationRecord>>> InstallAsync(
            IReadOnlyList<WantedPackage> wanted, IProgress<InstallProgress>? progress = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(OperationResult<IReadOnlyList<InstallationRecord>>.Success([]));
    }

    private sealed class Settings : IProjectSettings
    {
        public Task<OperationResult> WriteAsync(
            ProjectId projectId, ProjectDatabase? database, ProjectSettingsUse use, CancellationToken cancellationToken = default) =>
            Task.FromResult(OperationResult.Success());

        public Task<OperationResult> MovePortAsync(PackageId package, int from, int to, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class Types : IProjectTypeSource
    {
        public Task<OperationResult<IReadOnlyList<ProjectTypeMarks>>> ReadAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(OperationResult<IReadOnlyList<ProjectTypeMarks>>.Success(
            [
                new ProjectTypeMarks
                {
                    Type = Kind,
                    Name = "Acme",
                    Settings = new ProjectSettingsFile
                    {
                        File = "settings", Format = ProjectSettingsFormat.Env, Key = "KEY", Values = new Dictionary<string, string> { ["DB"] = "{database}" },
                    },
                    Create = new ProjectRecipe
                    {
                        Fetch = [],
                        Restore = new ProjectRestore([], [new ProjectWork { Run = "always" }, new ProjectWork { Run = "makekey", When = WorkTime.NoKey }, new ProjectWork { Run = "tables", When = WorkTime.NewDatabase }, new ProjectWork { Run = "tables" }]),
                    },
                },
            ]));
    }
}
