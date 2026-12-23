using DevServer.Core.Abstractions;
using DevServer.Core.Capabilities;
using DevServer.Core.Domain;
using DevServer.Core.Modules.EnvironmentManager;
using DevServer.Core.Modules.ProjectManager;
using DevServer.Core.Results;
using DevServer.Tests.Support;
using Xunit;

namespace DevServer.Tests.Capabilities;

/// <summary>Which Environment a Project is given (CR-57).</summary>
public sealed class ProjectEnvironmentSetupTests
{
    private readonly FakeProjectOperations _projects = new();
    private readonly FakeEnvironmentOperations _environments = new();
    private readonly Dictionary<PackageId, IReadOnlyList<InstallationRecord>> _installed = [];
    private readonly Dictionary<PackageId, string> _defaults = [];

    private ProjectEnvironmentSetup Setup() => new(
        _projects,
        _environments,
        new FakeVersionManager { Installed = _installed, DefaultVersions = _defaults },
        new Kinds(),
        new FakePackageIndexSource { Packages = [FakePackageIndexSource.Summary("runtime", PackageType.Runtime) with { Name = "Runtime" }] });

    [Fact]
    public async Task The_first_project_gets_an_environment_made_of_what_is_installed()
    {
        Install("runtime", "8.5", "8.3");
        Install("server-b", "2.4");
        Install("database", "11");

        var (outcome, supplies) = await SetUpAsync();

        Assert.Equal("Runtime 8.5, server-b 2.4, database 11", outcome.EnvironmentName);
        Assert.Equal(["runtime 8.5", "server-b 2.4", "database 11"], supplies);
    }

    [Fact]
    public async Task The_preferred_package_and_the_default_version_win()
    {
        Install("runtime", "8.5", "8.3");
        Install("server-a", "1.0");
        Install("server-b", "2.4");
        _defaults[Id("runtime")] = "8.3";

        Assert.Equal(["runtime 8.3", "server-a 1.0"], (await SetUpAsync()).Supplies);
    }

    [Fact]
    public async Task The_next_project_shares_the_environment_that_already_fits()
    {
        Install("runtime", "8.5");
        Install("server-a", "1.0");

        await SetUpAsync();
        await SetUpAsync();

        Assert.Single(_environments.Created);
    }

    [Fact]
    public async Task An_environment_the_user_made_is_used_even_with_another_web_server()
    {
        Install("runtime", "8.5");
        Install("server-a", "1.0");
        Install("server-b", "2.4");
        Have("Mine", ("runtime", "8.5"), ("server-b", "2.4"));

        Assert.Equal("Mine", (await SetUpAsync()).Outcome.EnvironmentName);
    }

    [Theory]
    [InlineData("runtime", "8.3", "server-a", "1.0")]     // an old runtime version
    [InlineData("runtime", "8.5", "server-a", "0.9")]     // a web server that is gone
    [InlineData("runtime", "8.5", "database", "11")]      // no web server at all
    public async Task An_environment_that_does_not_fit_is_left_alone(string a, string av, string b, string bv)
    {
        Install("runtime", "8.5", "8.3");
        Install("server-a", "1.0");
        Install("database", "11");
        Have("Other", (a, av), (b, bv));

        Assert.NotEqual("Other", (await SetUpAsync()).Outcome.EnvironmentName);
    }

    [Fact]
    public async Task A_database_installed_later_is_given_to_the_next_project()
    {
        Install("runtime", "8.5");
        Install("server-a", "1.0");
        await SetUpAsync();

        Install("database", "11");

        Assert.Equal(["runtime 8.5", "server-a 1.0", "database 11"], (await SetUpAsync()).Supplies);
    }

    [Fact]
    public async Task A_server_that_already_holds_the_projects_data_is_taken_even_where_another_would_do()
    {
        Install("runtime", "8.5");
        Install("server-a", "1.0");
        Install("server-b", "2.0", "1.9");
        Have("With the other", ("runtime", "8.5"), ("server-a", "1.0"));
        var project = await RegisterAsync("site");

        var result = await Setup().SetUpAsync(project, new SuppliedPackage { PackageId = Id("server-b"), Version = "1.9" });

        Assert.NotEqual("With the other", result.Value!.EnvironmentName);
        var assigned = (await _projects.AssignedEnvironmentAsync(project)).Value;
        var environment = (await _environments.ListAsync()).Single(candidate => candidate.Id == assigned);
        Assert.Contains(environment.Supplies, supplied => supplied.PackageId == Id("server-b") && supplied.Version == "1.9");
        Assert.DoesNotContain(environment.Supplies, supplied => supplied.PackageId == Id("server-a"));
    }

    [Fact]
    public async Task The_smallest_fitting_environment_is_chosen_because_everything_in_it_is_started()
    {
        Install("runtime", "8.5");
        Install("server-a", "1.0");
        Have("Everything", ("runtime", "8.5"), ("server-a", "1.0"), ("extra", "1"));
        Have("Just enough", ("runtime", "8.5"), ("server-a", "1.0"));

        Assert.Equal("Just enough", (await SetUpAsync()).Outcome.EnvironmentName);
    }

    [Fact]
    public async Task What_is_missing_is_named_with_its_alternatives_and_nothing_is_created()
    {
        Install("database", "11");

        var (outcome, _) = await SetUpAsync();

        Assert.Null(outcome.EnvironmentName);
        Assert.Equal([["Runtime"], ["server-a", "server-b"]], outcome.Missing);
        Assert.Empty(_environments.Created);
    }

    [Fact]
    public async Task A_kind_with_no_needs_is_left_to_the_user()
    {
        Install("runtime", "8.5");

        var (outcome, _) = await SetUpAsync("typed-by-hand");

        Assert.Null(outcome.EnvironmentName);
        Assert.Empty(outcome.Missing);
    }

    [Fact]
    public async Task A_project_that_has_an_environment_keeps_it()
    {
        Install("runtime", "8.5");
        Install("server-a", "1.0");
        var chosen = Have("Chosen by hand", ("runtime", "8.3"));
        var project = await RegisterAsync("site");
        await _projects.AssignEnvironmentAsync(project, chosen);

        var result = await Setup().SetUpAsync(project);

        Assert.Equal("Chosen by hand", result.Value?.EnvironmentName);
        Assert.Equal(chosen, (await _projects.AssignedEnvironmentAsync(project)).Value);
    }

    [Fact]
    public async Task Another_version_moves_one_project_and_leaves_the_shared_environment_alone()
    {
        Install("runtime", "8.5", "8.3");
        Install("server-a", "1.0");
        var environment = Have("Shared", ("server-a", "1.0"), ("runtime", "8.5"));
        var moving = await RegisterAsync("site");
        var staying = await RegisterAsync("site");
        await _projects.AssignEnvironmentAsync(moving, environment);
        await _projects.AssignEnvironmentAsync(staying, environment);

        var before = await Setup().RuntimeAsync(moving);
        Assert.Equal(("Runtime", "8.5"), (before?.Name, before?.Version));
        Assert.Equal(["8.5", "8.3"], before!.Installed);

        Assert.Equal("server-a 1.0, Runtime 8.3", (await Setup().UseRuntimeAsync(moving, "8.3")).Value?.EnvironmentName);

        Assert.Equal("8.3", (await Setup().RuntimeAsync(moving))?.Version);
        Assert.Equal("8.5", (await Setup().RuntimeAsync(staying))?.Version);

        // Back again: the environment it came from is there, and no third one is made.
        await Setup().UseRuntimeAsync(moving, "8.5");
        Assert.Equal(environment, (await _projects.AssignedEnvironmentAsync(moving)).Value);
        Assert.Equal(2, _environments.Created.Count);
    }

    [Fact]
    public async Task A_version_that_is_not_installed_is_refused()
    {
        Install("runtime", "8.5");
        var project = await RegisterAsync("site");
        await _projects.AssignEnvironmentAsync(project, Have("E", ("runtime", "8.5")));

        var result = await Setup().UseRuntimeAsync(project, "8.1");

        Assert.Equal(ProblemCodes.RequestedVersionNotInstalled, Assert.Single(result.Problems).Code);
        Assert.Equal("8.5", (await Setup().RuntimeAsync(project))?.Version);
    }

    private async Task<(ProjectEnvironmentOutcome Outcome, IReadOnlyList<string> Supplies)> SetUpAsync(string kind = "site")
    {
        var project = await RegisterAsync(kind);
        var result = await Setup().SetUpAsync(project);
        Assert.True(result.IsSuccess);

        var assigned = (await _projects.AssignedEnvironmentAsync(project)).Value;
        var environment = (await _environments.ListAsync()).FirstOrDefault(candidate => candidate.Id == assigned);

        return (result.Value!, [.. (environment?.Supplies ?? []).Select(supplied => $"{supplied.PackageId.Value} {supplied.Version}")]);
    }

    private async Task<ProjectId> RegisterAsync(string kind)
    {
        Assert.True(ProjectType.TryCreate(kind, out var type));
        return (await _projects.RegisterAsync(new ProjectRegistrationRequest { Name = "shop", Location = @"D:\shop", Type = type.Value })).Value!.Id;
    }

    /// <summary>Newest first, as the Version Manager answers.</summary>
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

    private static PackageId Id(string value) => PackageId.TryCreate(value, out var id) ? id.Value : throw new ArgumentException(value);

    private sealed class Kinds : IProjectTypeSource
    {
        public Task<OperationResult<IReadOnlyList<ProjectTypeMarks>>> ReadAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(OperationResult<IReadOnlyList<ProjectTypeMarks>>.Success(
            [
                new ProjectTypeMarks
                {
                    Type = ProjectType.TryCreate("site", out var type) ? type.Value : default,
                    Name = "Site",
                    All = ["index"],
                    Needs = [[Id("runtime")], [Id("server-a"), Id("server-b")]],
                    Uses = [[Id("database")]],
                },
            ]));
    }
}
