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

namespace DevServer.Tests.Capabilities;

/// <summary>The Projects go along with an update (CR-75).</summary>
public sealed class ProjectUpdatesTests
{
    private readonly FakeProjectOperations _projects = new();
    private readonly Dictionary<PackageId, IReadOnlyList<InstallationRecord>> _installed = [];
    private readonly Dictionary<PackageId, string> _defaults = [];
    private readonly FakeVersionManager _versions;
    private readonly Servers _servers = new();
    private readonly RunningWork _work = new();
    private FakeEnvironmentOperations _environments = new();

    public ProjectUpdatesTests() => _versions = new FakeVersionManager { Installed = _installed, DefaultVersions = _defaults };

    private ProjectUpdates Updates() => new(
        _projects,
        _environments,
        _versions,
        new FakePackageIndexSource
        {
            Packages =
            [
                FakePackageIndexSource.Summary("runtime", PackageType.Runtime) with { ReleaseLine = 2 },
                FakePackageIndexSource.Summary("tool") with { ReleaseLine = 1 },
            ],
        },
        _servers,
        NullLogger<ProjectUpdates>.Instance,
        _work);

    [Fact]
    public async Task Projects_go_along_and_keep_what_else_they_use()
    {
        Install("runtime", "8.5.14", "8.5.9");
        var shared = Have("Runtime 8.5.9, server 1.0", ("runtime", "8.5.9"), ("server", "1.0"));
        await AddAsync("Shop", shared);
        await AddAsync("Blog", shared);
        await AddAsync("Other", Have("Runtime 8.3.1", ("runtime", "8.3.1")));

        Assert.Equal(["Blog", "Shop"], await Updates().WouldMoveAsync(Id("runtime"), "8.5.9", "8.5.14"));

        var moved = await MoveAsync("runtime", "8.5.9", "8.5.14");

        Assert.Equal(["Blog", "Shop"], moved.Moved);
        Assert.Empty(moved.Staying);
        Assert.Equal(["Runtime 8.5.14, server 1.0: runtime 8.5.14, server 1.0", "Runtime 8.3.1: runtime 8.3.1"], Environments());

        // Nothing was running, so nothing is started.
        Assert.Empty(_servers.Done);
    }

    [Fact]
    public async Task While_the_projects_move_nothing_can_stop_that_half_way()
    {
        Install("runtime", "8.5.14", "8.5.9");
        await AddAsync("Shop", Have("Mine", ("runtime", "8.5.9")));
        _servers.Running = "8.5.9";
        RunningWorkItem? seen = null;
        _servers.Starting = () => seen = _work.Current.Single();

        await MoveAsync("runtime", "8.5.9", "8.5.14");

        Assert.Equal((RunningWorkKind.MoveProjects, false), (seen!.Kind, seen.CanStop));
        Assert.Empty(_work.Current);
    }

    [Fact]
    public async Task An_environment_no_project_uses_is_left_as_the_user_made_it()
    {
        Install("runtime", "8.5.14", "8.5.9");
        Have("Mine", ("runtime", "8.5.9"));

        Assert.Empty((await MoveAsync("runtime", "8.5.9", "8.5.14")).Moved);
        Assert.Equal(["Mine: runtime 8.5.9"], Environments());
    }

    [Theory]
    [InlineData("runtime", "8.5.9", "8.6.1", false)]
    [InlineData("tool", "24.1.0", "24.9.0", true)]
    [InlineData("tool", "24.1.0", "26.0.0", false)]
    [InlineData("unknown", "1.2.3", "1.2.4", true)]      // does not say what its line is
    [InlineData("unknown", "1.2.3", "1.3.0", false)]
    public async Task They_go_along_only_within_a_release_line(string package, string from, string to, bool goes)
    {
        Install(package, to, from);
        await AddAsync("Shop", Have("Mine", (package, from)));

        Assert.Equal(goes ? ["Shop"] : [], await Updates().WouldMoveAsync(Id(package), from, to));

        var moved = await MoveAsync(package, from, to);

        Assert.Equal(goes ? ["Shop"] : [], moved.Moved);
        Assert.Equal(goes ? [] : ["Shop"], moved.Staying);
        Assert.Empty(moved.Problems);
        Assert.Equal([$"Mine: {package} {(goes ? to : from)}"], Environments());
    }

    [Theory]
    [InlineData("8.5.9", "8.5.14", true)]
    [InlineData("8.3.1", "8.5.14", false)]    // another version is the default, by choice
    [InlineData("8.5.9", "8.6.1", false)]     // another release line
    public async Task What_a_terminal_finds_goes_along_too(string preferred, string to, bool goes)
    {
        Install("runtime", to, "8.5.9", "8.3.1");
        _defaults[Id("runtime")] = preferred;

        Assert.Equal(goes, (await MoveAsync("runtime", "8.5.9", to)).IsDefault);
        Assert.Equal(goes ? [(Id("runtime"), to)] : [], _versions.DefaultsSet);
    }

    [Fact]
    public async Task They_always_go_along_when_the_old_version_is_gone()
    {
        Install("tool", "26.0.0");
        await AddAsync("Shop", Have("Mine", ("tool", "24.1.0")));

        Assert.Equal(["Shop"], (await MoveAsync("tool", "24.1.0", "26.0.0")).Moved);
        Assert.Equal(["Mine: tool 26.0.0"], Environments());
    }

    [Fact]
    public async Task A_running_server_gives_its_place_to_the_new_version()
    {
        Install("runtime", "8.5.14", "8.5.9");
        await AddAsync("Shop", Have("Mine", ("runtime", "8.5.9")));
        _servers.Running = "8.5.9";

        // A web server is given the sites of the Environments that name it, so they come first.
        _servers.Starting = () => Assert.Equal(["Mine: runtime 8.5.14"], Environments());

        Assert.Equal(["Shop"], (await MoveAsync("runtime", "8.5.9", "8.5.14")).Moved);
        Assert.Equal(["stop 8.5.9", "start 8.5.14"], _servers.Done);
    }

    [Fact]
    public async Task Everything_goes_back_when_the_new_version_does_not_start()
    {
        Install("runtime", "8.5.14", "8.5.9");
        await AddAsync("Shop", Have("Runtime 8.5.9", ("runtime", "8.5.9")));
        _servers.Running = "8.5.9";
        _servers.Broken = "8.5.14";

        var moved = await MoveAsync("runtime", "8.5.9", "8.5.14");

        Assert.Empty(moved.Moved);
        Assert.Equal(["Shop"], moved.Staying);
        Assert.Equal(ProblemCodes.ServiceStartFailed, Assert.Single(moved.Problems).Code);
        Assert.Equal(["stop 8.5.9", "start 8.5.14", "stop 8.5.14", "start 8.5.9"], _servers.Done);
        Assert.Equal(["Runtime 8.5.9: runtime 8.5.9"], Environments());
    }

    [Fact]
    public async Task Everything_goes_back_when_one_of_them_cannot_be_written()
    {
        _environments = new FakeEnvironmentOperations { CannotChange = "Second" };
        Install("runtime", "8.5.14", "8.5.9");
        await AddAsync("Shop", Have("First", ("runtime", "8.5.9")));
        await AddAsync("Blog", Have("Second", ("runtime", "8.5.9")));
        _servers.Running = "8.5.9";

        var moved = await MoveAsync("runtime", "8.5.9", "8.5.14");

        Assert.Equal(["Blog", "Shop"], moved.Staying);
        Assert.NotEmpty(moved.Problems);
        Assert.Equal(["First: runtime 8.5.9", "Second: runtime 8.5.9"], Environments());
        Assert.Equal(["stop 8.5.9", "start 8.5.9"], _servers.Done);
    }

    [Fact]
    public async Task Nothing_changes_when_a_project_says_it_needs_the_old_version()
    {
        Install("runtime", "8.5.14", "8.5.9");
        var project = await AddAsync("Shop", Have("Mine", ("runtime", "8.5.9")));
        await _projects.SetRequirementsAsync(new SetProjectRequirementsRequest
        {
            ProjectId = project,
            Requires = [new PackageRequirement { PackageId = Id("runtime"), Maximum = "8.5.9" }],
        });
        _servers.Running = "8.5.9";

        var moved = await MoveAsync("runtime", "8.5.9", "8.5.14");

        Assert.Equal(["Shop"], moved.Staying);
        Assert.Equal(ProblemCodes.ProjectEnvironmentIncompatible, Assert.Single(moved.Problems).Code);
        Assert.Empty(_servers.Done);
        Assert.Equal(["Mine: runtime 8.5.9"], Environments());
    }

    [Theory]
    [InlineData("Runtime 8.5.9", "Runtime 8.5.14")]
    [InlineData("My shop", "My shop")]
    [InlineData("Runtime 8.5.90, 18.5.9 and 8.5.9.1", "Runtime 8.5.90, 18.5.9 and 8.5.9.1")]
    [InlineData("Old (8.5.9). Keep", "Old (8.5.14). Keep")]
    public async Task The_name_says_the_new_version_where_it_said_the_old_one(string name, string expected)
    {
        Install("runtime", "8.5.14", "8.5.9");
        await AddAsync("Shop", Have(name, ("runtime", "8.5.9")));
        await MoveAsync("runtime", "8.5.9", "8.5.14");

        Assert.Equal([$"{expected}: runtime 8.5.14"], Environments());
    }

    private Task<ProjectsMoved> MoveAsync(string package, string from, string to) => Updates().MoveAsync(Id(package), from, to);

    private string[] Environments() =>
        [.. _environments.Created.Select(environment =>
            $"{environment.Name}: {string.Join(", ", environment.Supplies.Select(supplied => $"{supplied.PackageId.Value} {supplied.Version}"))}")];

    private void Install(string package, params string[] versions) =>
        _installed[Id(package)] = [.. versions.Select(version => FakeVersionManager.Record(Id(package), version))];

    private EnvironmentId Have(string name, params (string Package, string Version)[] supplies)
    {
        var environment = new DevelopmentEnvironment
        {
            Id = EnvironmentId.New(),
            Name = name,
            Supplies = [.. supplies.Select(entry => new SuppliedPackage { PackageId = Id(entry.Package), Version = entry.Version })],
            CreatedAt = DateTimeOffset.UnixEpoch,
        };

        _environments.With(environment);
        return environment.Id;
    }

    private async Task<ProjectId> AddAsync(string name, EnvironmentId environment)
    {
        Assert.True(ProjectType.TryCreate("php", out var type));
        var project = (await _projects.RegisterAsync(new ProjectRegistrationRequest { Name = name, Location = $@"C:\{name}", Type = type.Value })).Value!;
        await _projects.AssignEnvironmentAsync(project.Id, environment);

        return project.Id;
    }

    private static PackageId Id(string value) => PackageId.TryCreate(value, out var id) ? id.Value : throw new ArgumentException(value);

    /// <summary>One address, so one version runs at a time.</summary>
    private sealed class Servers : ISuppliedServiceControl
    {
        public string? Running { get; set; }

        public string? Broken { get; set; }

        public Action? Starting { get; set; }

        public List<string> Done { get; } = [];

        public Task<OperationResult> StartAsync(PackageId packageId, string version, CancellationToken cancellationToken = default)
        {
            Done.Add($"start {version}");
            Starting?.Invoke();

            if (version == Broken || Running is not null)
            {
                return Task.FromResult(OperationResult.Failure(Problem.Error(ProblemCodes.ServiceStartFailed)));
            }

            Running = version;
            return Task.FromResult(OperationResult.Success());
        }

        public Task<OperationResult> StopAsync(PackageId packageId, string version, CancellationToken cancellationToken = default)
        {
            Done.Add($"stop {version}");
            Running = Running == version ? null : Running;
            return Task.FromResult(OperationResult.Success());
        }

        public Task<OperationResult<bool>> IsRunningAsync(PackageId packageId, string version, CancellationToken cancellationToken = default) =>
            Task.FromResult(OperationResult<bool>.Success(Running == version));
    }
}
