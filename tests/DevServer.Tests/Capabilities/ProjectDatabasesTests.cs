using DevServer.Core.Abstractions;
using DevServer.Core.Capabilities;
using DevServer.Core.Domain;
using DevServer.Core.Modules.EnvironmentManager;
using DevServer.Core.Results;
using DevServer.Infrastructure.Projects;
using DevServer.Packages.Declarations;
using DevServer.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DevServer.Tests.Capabilities;

/// <summary>Which database is a Project's, out of real settings files and the shipped kinds.</summary>
public sealed class ProjectDatabasesTests : IDisposable
{
    private const string Env = "DB_CONNECTION=mysql\nDB_HOST=127.0.0.1\nDB_PORT=3306\nDB_DATABASE=shop\nDB_USERNAME=root\nDB_PASSWORD=\n";

    private readonly TemporaryDirectory _directory = new();
    private readonly HttpClient _http = new();
    private readonly FakeProjectOperations _projects = new();
    private readonly FakeEnvironmentOperations _environments = new();
    private readonly FakeDatabases _databases = new();
    private readonly FakeDatabaseBackups _backups = new();
    private readonly FakeSuppliedServiceControl _services = new();

    public void Dispose()
    {
        _http.Dispose();
        _directory.Dispose();
    }

    private ProjectDatabases Databases() => new(
        _projects, _environments, new Shipped(), new ProjectBuilder(_http, NullLogger<ProjectBuilder>.Instance), _databases, _backups, _services);

    private static PackageId Id(string value) => PackageId.TryCreate(value, out var id) ? id.Value : throw new ArgumentException(value);

    private DatabaseServer Server(string package, int port, bool running, params string[] databases)
    {
        var server = _databases.Add(Id(package), "1", running, databases);
        server = server with { Declared = server.Declared with { Port = port } };
        _databases.Servers[^1] = server;

        return server;
    }

    private Project Project(string kind, string file, string text, string name = "shop")
    {
        var folder = Directory.CreateDirectory(Path.Combine(_directory.Path, name)).FullName;
        File.WriteAllText(Path.Combine(folder, file), text);
        Assert.True(ProjectType.TryCreate(kind, out var type));
        var project = new Project
        {
            Id = ProjectId.New(), Name = name, Location = folder, Type = type!.Value, Origin = ProjectOrigin.Registered, RegisteredAt = DateTimeOffset.UnixEpoch,
        };
        _projects.With(project);

        return project;
    }

    [Theory]
    [InlineData("laravel", ".env", Env)]
    [InlineData("laravel", ".env", "DB_CONNECTION=mariadb\nDB_HOST=localhost\nDB_PORT=3306\nDB_DATABASE=\"shop\"\nDB_PASSWORD=secret\n")]
    [InlineData("laravel-rust", ".env", "DB_CONNECTION=mysql\nDATABASE_URL=mysql://root@127.0.0.1:3306/shop\n")]
    [InlineData("wordpress", "wp-config.php", "<?php\ndefine( 'DB_NAME', 'shop' );\ndefine( 'DB_HOST', '127.0.0.1:3306' );\n")]
    public async Task It_is_the_one_its_settings_name_on_the_server_at_that_port(string kind, string file, string text)
    {
        Server("mysql", 3306, running: true, "shop");
        Server("mariadb", 3307, running: true, "shop");
        var project = Project(kind, file, text);

        var use = await Databases().OfAsync(project.Id);

        Assert.Equal(new ProjectDatabase(Id("mysql"), "1", "shop"), use!.Database);
        Assert.False(use.IsShared);
    }

    [Theory]
    [InlineData("another computer", "DB_HOST=127.0.0.1", "DB_HOST=db.example.com")]
    [InlineData("another port", "DB_PORT=3306", "DB_PORT=3399")]
    [InlineData("no port, which is the usual one", "DB_PORT=3306", "")]
    [InlineData("a file", "DB_CONNECTION=mysql", "DB_CONNECTION=sqlite")]
    [InlineData("a name that is not on the server", "DB_DATABASE=shop", "DB_DATABASE=blog")]
    [InlineData("one of the server's own", "DB_DATABASE=shop", "DB_DATABASE=system")]
    [InlineData("no name", "DB_DATABASE=shop", "DB_DATABASE=")]
    public async Task Nothing_is_guessed_when_the_settings_name(string what, string from, string to)
    {
        // Not at the usual port, or a project that names none would be right here.
        Server("mysql", 3308, running: true, "shop");
        var env = Env.Replace("3306", "3308", StringComparison.Ordinal);
        Assert.NotNull(await Databases().OfAsync(Project("laravel", ".env", env, "whole").Id));
        Assert.Contains(from.Replace("3306", "3308", StringComparison.Ordinal), env, StringComparison.Ordinal);
        var project = Project("laravel", ".env", env.Replace(from.Replace("3306", "3308", StringComparison.Ordinal), to, StringComparison.Ordinal));

        Assert.True(await Databases().OfAsync(project.Id) is null, what);
    }

    [Fact]
    public async Task Of_two_servers_at_one_port_it_is_the_one_the_project_runs_on()
    {
        Server("mysql", 3306, running: false, "shop");
        Server("mariadb", 3306, running: false, "shop");
        var project = Project("laravel", ".env", Env);
        Assert.Null(await Databases().OfAsync(project.Id));

        var environment = (await _environments.CreateAsync(new CreateEnvironmentRequest
        {
            Name = "x", Supplies = [new SuppliedPackage { PackageId = Id("mariadb"), Version = "1" }],
        })).Value!;
        await _projects.AssignEnvironmentAsync(project.Id, environment.Id);

        Assert.Equal(Id("mariadb"), (await Databases().OfAsync(project.Id))!.Database.Package);
    }

    [Fact]
    public async Task Another_project_that_uses_it_too_is_known()
    {
        var server = Server("mysql", 3306, running: true, "shop");
        var project = Project("laravel", ".env", Env);
        Project("laravel", ".env", Env.Replace("DB_DATABASE=shop", "DB_DATABASE=SHOP", StringComparison.Ordinal), "copy");
        Project("laravel", ".env", Env.Replace("DB_DATABASE=shop", "DB_DATABASE=other", StringComparison.Ordinal), "other");

        Assert.True((await Databases().OfAsync(project.Id))!.IsShared);
        Assert.Equal(["shop", "copy"], (await Databases().UsersAsync(server, "shop")).Select(user => user.Name));
    }

    /// <summary>What a project needs before it can be prepared, and what is lost when a database goes, is one question.</summary>
    [Theory]
    [InlineData("laravel", ".env", Env, true)]
    [InlineData("laravel", ".env", "DB_CONNECTION=mysql\nDB_DATABASE=shop\nDB_USERNAME=root\n", true)]
    [InlineData("laravel", ".env", "DB_CONNECTION=mariadb\nDB_HOST=LOCALHOST\nDB_DATABASE=shop\nDB_USERNAME=root\n", true)]
    [InlineData("laravel", ".env", "DB_CONNECTION=mysql\nDB_HOST=::1\nDB_DATABASE=shop\nDB_USERNAME=root\n", true)]
    [InlineData("laravel", ".env", "DB_CONNECTION=mysql\nDB_HOST=127.0.0.2\nDB_DATABASE=shop\nDB_USERNAME=root\n", true)]
    [InlineData("laravel", ".env", "DB_CONNECTION=mysql\nDB_HOST=db.test\nDB_DATABASE=shop\nDB_USERNAME=root\n", true)]
    [InlineData("laravel", ".env", "DB_CONNECTION=mysql\nDB_HOST=\nDB_DATABASE=shop\nDB_USERNAME=root\n", false)]
    [InlineData("laravel", ".env", "DB_CONNECTION=mysql\nDB_HOST=localhost.example.com\nDB_DATABASE=shop\nDB_USERNAME=root\n", false)]
    [InlineData("laravel", ".env", "DB_CONNECTION=pgsql\nDB_HOST=127.0.0.1\nDB_PORT=3306\nDB_DATABASE=shop\nDB_USERNAME=root\n", false)]
    [InlineData("laravel-rust", ".env", "DB_CONNECTION=mysql\nDATABASE_URL=mysql://root@localhost/shop\n", true)]
    [InlineData("laravel-rust", ".env", "DB_CONNECTION=mysql\nDATABASE_URL=mysql://root@[::1]:3306/shop?x=1\n", true)]
    [InlineData("laravel-rust", ".env", "DB_CONNECTION=mysql\nDATABASE_URL=mysql://root@db.example.com:3306/shop\n", false)]
    [InlineData("wordpress", "wp-config.php", "<?php\ndefine('DB_NAME','shop');\ndefine('DB_USER','root');\ndefine('DB_PASSWORD','');\ndefine('DB_HOST','localhost');\n", true)]
    public async Task What_prepares_a_project_and_what_deletes_its_database_find_the_same_one(string kind, string file, string text, bool isFound)
    {
        var server = Server("mysql", 3306, running: true, "shop");
        server = server with { Declared = server.Declared with { User = "root" } };
        _databases.Servers[^1] = server;
        var project = Project(kind, file, text);
        var settings = (await new Shipped().ReadAsync()).Value!.Single(type => type.Type.Value == kind).Settings!;
        var said = await new ProjectBuilder(_http, NullLogger<ProjectBuilder>.Instance)
            .ReadSettingsAsync(project.Location, settings, [.. settings.With.SelectMany(part => part.Values.Keys).Distinct()]);

        var prepares = ProjectDatabasePlace.On(settings, said, [server]);
        var deletes = await Databases().OfAsync(project.Id);

        Assert.Equal(isFound, prepares is not null);
        Assert.Equal(prepares, deletes?.Database);
    }

    /// <summary>A server whose account was given a password is still the one a project of DevServer's uses (CR-109).</summary>
    [Theory]
    [InlineData("secret", true)]
    [InlineData("", false)]
    [InlineData("other", false)]
    public async Task With_the_password_the_user_gave_it_is_the_same_account(string written, bool isOurs)
    {
        var server = Server("mysql", 3306, running: true, "shop");
        server = server with
        {
            Declared = server.Declared with { User = "root" },
            Connection = new DatabaseConnection { PackageId = server.PackageId, Id = "1", User = "root", Password = "secret" },
        };
        var project = Project("laravel", ".env", Env.Replace("DB_PASSWORD=", $"DB_PASSWORD={written}", StringComparison.Ordinal), "own");
        var settings = (await new Shipped().ReadAsync()).Value!.Single(type => type.Type.Value == "laravel").Settings!;
        var said = await new ProjectBuilder(_http, NullLogger<ProjectBuilder>.Instance).ReadSettingsAsync(project.Location, settings, [.. settings.With.SelectMany(part => part.Values.Keys).Distinct()]);

        Assert.Equal(isOurs, ProjectDatabasePlace.On(settings, said, [server]) is not null);
    }

    [Fact]
    public async Task One_that_opens_it_with_an_account_of_its_own_or_through_another_version_uses_it_too()
    {
        var server = Server("mysql", 3306, running: true, "shop");
        var other = Server("mysql", 3310, running: false);
        var elsewhere = Server("mysql", 3311, running: false);
        server = _databases.Servers[0] = server with { Declared = server.Declared with { Folder = @"D:\data\mysql" } };
        _databases.Servers[1] = other with { Version = "2", Declared = other.Declared with { Folder = @"d:\data\mysql" } };
        _databases.Servers[2] = elsewhere with { Version = "3", Declared = elsewhere.Declared with { Folder = @"D:\data\other" } };

        Project("laravel", ".env", Env.Replace("DB_USERNAME=root\nDB_PASSWORD=", "DB_USERNAME=shop\nDB_PASSWORD=secret", StringComparison.Ordinal), "own");
        Project("laravel", ".env", Env.Replace("3306", "3310", StringComparison.Ordinal), "same folder");
        Project("laravel", ".env", Env.Replace("3306", "3311", StringComparison.Ordinal), "another folder");

        Assert.Equal(["own", "same folder"], (await Databases().UsersAsync(server, "shop")).Select(user => user.Name));
    }

    [Fact]
    public async Task To_delete_it_its_server_is_started()
    {
        Server("mysql", 3306, running: false, "shop");
        var database = new ProjectDatabase(Id("mysql"), "1", "shop");

        Assert.True((await Databases().DeleteAsync(database)).IsSuccess);
        Assert.Equal(["mysql"], _services.Started);
        Assert.Equal(["delete the database shop"], _backups.Operations);

        // One that is gone already is what was wanted, and any other reason is not.
        _backups.Refusal = Problem.Error(ProblemCodes.DatabaseGone);
        Assert.True((await Databases().DeleteAsync(database)).IsSuccess);
        _backups.Refusal = Problem.Error(ProblemCodes.DatabaseNotDeleted);
        Assert.False((await Databases().DeleteAsync(database)).IsSuccess);
    }

    private sealed class Shipped : IProjectTypeSource
    {
        public Task<OperationResult<IReadOnlyList<ProjectTypeMarks>>> ReadAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(DeclaredProjectTypes.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Content", "ProjectTypes.json"))));
    }
}
