using DevServer.Core.Capabilities;
using DevServer.Core.Domain;
using DevServer.Core.Modules.EnvironmentManager;
using DevServer.Tests.Support;
using Xunit;

namespace DevServer.Tests.Capabilities;

/// <summary>Who uses which version, and what ran last (CR-82).</summary>
public sealed class ServiceUsesTests
{
    private readonly FakeProjectOperations _projects = new();
    private readonly FakeEnvironmentOperations _environments = new();
    private readonly FakeApplicationSettingsService _settings = new();

    private ServiceUses Uses() => new(_projects, _environments, _settings);

    private static SuppliedPackage Version(string package, string version) =>
        new() { PackageId = PackageId.TryCreate(package, out var id) ? id.Value : default, Version = version };

    [Fact]
    public async Task A_version_is_used_by_the_projects_that_are_given_it()
    {
        var old = Environment(Version("php", "7.4"), Version("nginx", "1.31"));
        var current = Environment(Version("php", "8.6"), Version("nginx", "1.31"));
        await AddAsync("shop", current);
        await AddAsync("blog", old);
        await AddAsync("notes", null);

        var uses = await Uses().ProjectsAsync();

        Assert.Equal(["blog"], uses[Version("php", "7.4")]);
        Assert.Equal(["blog", "shop"], uses[Version("nginx", "1.31")]);
        Assert.Empty(uses[Version("php", "8.5")]);
    }

    [Fact]
    public async Task What_ran_is_kept_until_something_else_runs()
    {
        var uses = Uses();
        await uses.RememberAsync(["one", "two"]);
        await uses.RememberAsync([]);

        Assert.Equal(["one", "two"], uses.Last);
        Assert.Equal(["one", "two"], _settings.Current.LastServices);

        await uses.RememberAsync(["three"]);
        Assert.Equal(["three"], uses.Last);
    }

    private DevelopmentEnvironment Environment(params SuppliedPackage[] supplies)
    {
        var environment = new DevelopmentEnvironment { Id = EnvironmentId.New(), Name = "E", CreatedAt = DateTimeOffset.UnixEpoch, Supplies = supplies };
        _environments.With(environment);
        return environment;
    }

    private async Task AddAsync(string name, DevelopmentEnvironment? environment)
    {
        Assert.True(ProjectType.TryCreate("php", out var type));
        var project = new Project
        {
            Id = ProjectId.New(), Name = name, Location = $@"D:\{name}", Type = type.Value, Origin = ProjectOrigin.Registered, RegisteredAt = DateTimeOffset.UnixEpoch,
        };
        _projects.With(project);

        if (environment is not null)
        {
            await _projects.AssignEnvironmentAsync(project.Id, environment.Id);
        }
    }
}
