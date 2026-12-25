using System.Text.Json;
using DevServer.Core.Abstractions;
using DevServer.Core.Capabilities;
using DevServer.Core.Domain;
using DevServer.Core.Modules.PackageManager;
using DevServer.Core.Modules.ServiceManager;
using DevServer.Core.Modules.VersionManager.Workflow;
using DevServer.Core.Results;
using DevServer.Tests.Support;
using Xunit;

namespace DevServer.Tests.Capabilities;

/// <summary>The pages that manage databases (CR-56): what they are told, and what opening one starts.</summary>
public sealed class WebToolsTests
{
    private readonly FakeInstalledPackageStore _installed = new();
    private readonly FakePackageConfigurationStore _configuration = new();
    private readonly Files _files = new();
    private readonly FakeServiceRegistry _registry = new();
    private readonly FakeUserPathRegistry _path = new();

    private readonly FakeDeclaredDependencySource _dependencies = new FakeDeclaredDependencySource().Declaring(
        Id("page"),
        requires: [new PackageRequirement { PackageId = Id("runtime"), Minimum = "7.2", Maximum = "8.5.999" }]);

    private readonly FakeServiceOperations _services = new() { Startable = true };

    private bool _secure;

    private bool _folders;

    private static PackageId Id(string value)
    {
        Assert.True(PackageId.TryCreate(value, out var id));
        return id.Value;
    }

    private VersionManagerModule Versions() =>
        new(_installed, new FakeDeclaredRequirementSource(), _path);

    private InstalledServices Installed() => new(new FakePackageIndexSource(), Versions(), _configuration);

    private WebToolSites Sites() => new(
        new Page(), _dependencies, Versions(), Installed(), new PortIsTheEndpoint(), _files, _registry);

    private WebTools Tools() => new(
        Sites(), new Page(), new WebServer(), new Publisher(() => _secure, () => _folders), _services, Installed(), Versions(),
        new PortIsTheEndpoint());

    private async Task<ServiceSubject> InstallAsync(
        string package, string version, string? port, bool running = false, params Problem[] problems)
    {
        _installed.With(package, version);
        var record = (await _installed.GetAllAsync()).Single(r => r.PackageId.Value == package && r.Version == version);
        var values = port is null ? [] : new Dictionary<string, string> { ["port"] = port };

        _configuration.With(
            new PackageConfiguration
            {
                PackageId = record.PackageId, Version = version, DeclarationRevision = "1", Values = values,
            },
            record.InstallRoot);

        if (port is not null)
        {
            _services.Declaring(record, running ? ServiceRunState.Running : ServiceRunState.Stopped, problems: problems);
        }

        return new ServiceSubject { Installation = record, ConfigurationValues = values };
    }

    [Fact]
    public async Task The_page_is_told_every_installed_database_with_its_own_port()
    {
        await InstallAsync("page", "1.0", port: null);
        await InstallAsync("runtime", "8.4", "9000");
        await InstallAsync("store", "1.0", "3307");
        await InstallAsync("store", "2.0", "3310");

        await Sites().PrepareAsync();

        var (path, content) = Assert.Single(_files.Written);
        Assert.EndsWith(".connections.json", path, StringComparison.Ordinal);
        Assert.Contains("\"Port\":3307", content, StringComparison.Ordinal);
        Assert.Contains("\"Port\":3310", content, StringComparison.Ordinal);
        Assert.Contains("server=3310", content, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null, "store 2.0")]
    [InlineData("1.0", "store 1.0")]
    [InlineData("2.0", "store 2.0")]
    public async Task Two_versions_on_one_port_are_one_database_named_after_the_one_running(string? running, string name)
    {
        // What an update leaves behind: the new version on the port of the old one.
        await InstallAsync("page", "1.0", port: null);
        await InstallAsync("runtime", "8.4", "9000");
        await InstallAsync("store", "1.0", "3308");
        await InstallAsync("store", "2.0", "3308");

        if (running is not null)
        {
            _registry.Seed(ServiceName.Derive(Id("store"), running), ServiceRunState.Running);
        }

        await Sites().PrepareAsync();

        var (_, content) = Assert.Single(_files.Written);
        Assert.Contains($"\"Name\":\"{name}\"", content, StringComparison.Ordinal);
        Assert.Equal(2, content.Split("\"Port\":3308").Length);
    }

    [Fact]
    public async Task The_page_runs_on_the_newest_runtime_it_supports()
    {
        await InstallAsync("page", "1.0", port: null);
        await InstallAsync("runtime", "8.4", "9001");
        await InstallAsync("runtime", "8.5.9", "9002");
        await InstallAsync("runtime", "9.0", "9003");

        var site = Assert.Single(await Sites().PrepareAsync());

        Assert.Equal("127.0.0.1:9002", site.Site.RuntimeAddress);
        Assert.Equal("page.localhost", site.Site.Host);
    }

    [Theory]
    [InlineData(null, null, "9002")]
    [InlineData("8.4", null, "9001")]
    [InlineData(null, "8.4", "9001")]
    [InlineData("8.5.9", "8.4", "9001")]
    [InlineData("8.4", "9.0", "9001")]
    public async Task A_runtime_that_is_running_comes_before_the_default_and_the_newest(
        string? theDefault, string? running, string port)
    {
        // The web server is also started by itself, and then nothing starts the runtime.
        await InstallAsync("page", "1.0", port: null);
        await InstallAsync("runtime", "8.4", "9001");
        await InstallAsync("runtime", "8.5.9", "9002");
        await InstallAsync("runtime", "9.0", "9003");

        if (theDefault is not null)
        {
            _path.Register((await _installed.GetAllAsync()).Single(record => record.Version == theDefault).InstallRoot);
        }

        if (running is not null)
        {
            _registry.Seed(ServiceName.Derive(Id("runtime"), running), ServiceRunState.Running);
        }

        Assert.Equal($"127.0.0.1:{port}", Assert.Single(await Sites().PrepareAsync()).Site.RuntimeAddress);
    }

    [Fact]
    public async Task Opening_starts_the_database_then_the_runtime_then_the_web_server()
    {
        await InstallAsync("page", "1.0", port: null);
        await InstallAsync("runtime", "8.4", "9000");
        await InstallAsync("web", "1.0", "8081");
        var store = await InstallAsync("store", "1.0", "3307");

        var opened = await Tools().OpenAsync(Id("page"), store);

        Assert.Equal(new Uri("http://page.localhost:8081/?server=3307"), opened.Value);
        Assert.Equal(
            ["store", "runtime", "web"],
            _services.Starts.Select(start => start.Subject.Installation.PackageId.Value));
    }

    [Fact]
    public async Task The_web_server_that_is_already_running_is_the_one_used()
    {
        await InstallAsync("page", "1.0", port: null);
        await InstallAsync("runtime", "8.4", "9000");
        await InstallAsync("web", "1.0", "8081");
        await InstallAsync("web", "2.0", "8082", running: true);
        await InstallAsync("store", "1.0", "3307");
        _secure = true;
        _folders = true;

        var opened = await Tools().OpenAsync(Id("page"), database: null);

        Assert.Equal(new Uri("https://page.localhost:8443/?server=3307"), opened.Value);
        Assert.Equal("2.0", _services.Starts[^1].Subject.Installation.Version);
    }

    [Theory]
    [InlineData(false, true, ProblemCodes.WebToolRuntimeMissing)]
    [InlineData(true, false, ProblemCodes.WebToolServerMissing)]
    [InlineData(true, true, ProblemCodes.WebToolDatabaseMissing)]
    public async Task What_is_missing_is_named_and_nothing_is_started(bool runtime, bool web, string code)
    {
        await InstallAsync("page", "1.0", port: null);

        if (runtime)
        {
            await InstallAsync("runtime", "8.4", "9000");
        }

        if (web)
        {
            await InstallAsync("web", "1.0", "8081");
        }

        var opened = await Tools().OpenAsync(Id("page"), database: null);

        Assert.Equal(code, Assert.Single(opened.Problems).Code);
        Assert.Empty(_services.Starts);
    }

    [Fact]
    public async Task A_web_server_too_old_to_serve_it_is_named_instead_of_opening_the_wrong_page()
    {
        await InstallAsync("page", "1.0", port: null);
        await InstallAsync("runtime", "8.4", "9000");
        await InstallAsync("web", "1.0", "8081", problems: Problem.Warning(ProblemCodes.SitesNotIncluded, "main.conf"));
        await InstallAsync("store", "1.0", "3307");

        var opened = await Tools().OpenAsync(Id("page"), database: null);

        Assert.False(opened.IsSuccess);
        var problem = Assert.Single(opened.Problems);
        Assert.Equal(ProblemCodes.WebToolServerOutdated, problem.Code);
        Assert.Equal("web", problem.Component);
    }

    [Fact]
    public async Task Opened_on_no_database_in_particular_it_takes_the_one_that_is_running()
    {
        await InstallAsync("page", "1.0", port: null);
        await InstallAsync("runtime", "8.4", "9000");
        await InstallAsync("web", "1.0", "8081");
        await InstallAsync("store", "2.0", "3310");
        await InstallAsync("store", "1.0", "3307", running: true);
        _folders = true;

        var opened = await Tools().OpenAsync(Id("page"), database: null);

        Assert.Equal(new Uri("http://localhost:8081/page/?server=3307"), opened.Value);
    }

    [Theory]
    [InlineData(true, "?server=3307&db=a%26b%20c")]
    [InlineData(false, "?server=3307")]
    public async Task It_opens_on_one_database_where_the_page_can(bool can, string query)
    {
        await InstallAsync("page", "1.0", port: null);
        await InstallAsync("runtime", "8.4", "9000");
        await InstallAsync("web", "1.0", "8081");
        var store = await InstallAsync("store", "1.0", "3307");
        _folders = true;
        var tools = new WebTools(
            Sites(), new Page { OpensDatabases = can }, new WebServer(), new Publisher(() => _secure, () => _folders), _services, Installed(), Versions(),
            new PortIsTheEndpoint());

        var opened = await tools.OpenAsync(Id("page"), store, "a&b c");

        Assert.Equal("http://localhost:8081/page/" + query, opened.Value!.AbsoluteUri);
    }

    [Fact]
    public async Task Its_address_is_known_without_starting_anything()
    {
        Assert.Null(await Tools().AddressAsync(Id("page")));

        await InstallAsync("page", "1.0", port: null);
        Assert.Null(await Tools().AddressAsync(Id("page")));

        await InstallAsync("web", "1.0", "8081");
        Assert.Equal(new Uri("http://page.localhost:8081/"), await Tools().AddressAsync(Id("page")));

        _folders = true;
        Assert.Equal(new Uri("http://localhost:8081/page/"), await Tools().AddressAsync(Id("page")));
        Assert.Empty(_services.Starts);
        Assert.True(Tools().IsPage(Id("page")));
        Assert.False(Tools().IsPage(Id("store")));
    }

    [Fact]
    public async Task The_runtimes_a_package_accepts_are_offered_on_the_ports_they_really_have()
    {
        await InstallAsync("runtime", "8.4", "9001");
        await InstallAsync("runtime", "8.5.9", "9107");
        await InstallAsync("runtime", "9.0", "9003");

        var offered = await new RuntimeAddresses(
            _dependencies, Installed(), new PortIsTheEndpoint()).ForAsync(Id("page"));

        Assert.Equal(
            [new RuntimeAddress("runtime 8.5.9", "127.0.0.1:9107"), new RuntimeAddress("runtime 8.4", "127.0.0.1:9001")],
            offered);
    }

    [Fact]
    public async Task A_service_with_its_own_page_needs_nothing_else_to_be_opened()
    {
        Assert.Null(await Tools().AddressAsync(Id("inbox")));
        Assert.Equal(ProblemCodes.PackageNotInstalled, Assert.Single((await Tools().OpenAsync(Id("inbox"), null)).Problems).Code);

        var first = await InstallAsync("inbox", "1.0", "8025");
        var second = await InstallAsync("inbox", "2.0", "8026");

        Assert.True(Tools().IsPage(Id("inbox")));
        Assert.Equal([new WebTool(Id("inbox"), "Inbox")], await Tools().ForAsync(Id("inbox")));
        Assert.Equal(new Uri("http://localhost:8026/"), await Tools().AddressAsync(Id("inbox")));
        Assert.Empty(_services.Starts);

        // From Services, on the version that was chosen there.
        Assert.Equal(new Uri("http://localhost:8025/"), (await Tools().OpenAsync(Id("inbox"), first)).Value);
        Assert.Equal(["inbox 1.0"], _services.Starts.Select(start => $"{start.Subject.Installation.PackageId.Value} {start.Subject.Installation.Version}"));

        // And without a choice, the one that is running now.
        Assert.Equal(new Uri("http://localhost:8025/"), (await Tools().OpenAsync(Id("inbox"), null)).Value);
        Assert.NotEqual(first.Installation.Version, second.Installation.Version);
    }

    [Fact]
    public async Task Only_an_installed_page_is_offered_and_only_for_a_database_it_knows()
    {
        Assert.Empty(await Tools().ForAsync(Id("store")));

        await InstallAsync("page", "1.0", port: null);

        Assert.Equal([new WebTool(Id("page"), "Page")], await Tools().ForAsync(Id("store")));
        Assert.Empty(await Tools().ForAsync(Id("other")));
        Assert.True(Tools().CanManage(Id("store")));
    }

    private sealed class Page : IDeclaredToolSource
    {
        public bool OpensDatabases { get; init; }

        public DeclaredTool? Tool(InstallationRecord record) => record.PackageId != Id("page") ? null : new DeclaredTool
        {
            PackageId = record.PackageId,
            Name = "Page",
            Host = "page",
            Folder = record.InstallRoot,
            ConnectionsFile = Path.Combine(record.InstallRoot, ".connections.json"),
            Connections = [new ToolConnection(Id("store"), "root", "server={port}", OpensDatabases ? "server={port}&db={database}" : null)],
        };

        public IReadOnlyList<PackageId> Tools() => [Id("page")];

        DeclaredPage? IDeclaredToolSource.Page(PackageId package) => package == Id("inbox") ? new DeclaredPage("Inbox", "/") : null;

        public IReadOnlyList<string> Hosts() => ["page"];

        public bool Manages(PackageId database) => database == Id("store");
    }

    private sealed class WebServer : IDeclaredSiteSource
    {
        public DeclaredSites? Sites(InstallationRecord record, IReadOnlyDictionary<string, string> configurationValues) =>
            record.PackageId != Id("web") ? null : new DeclaredSites
            {
                Template = "t", File = "f", IncludedBy = "i", InstallRoot = record.InstallRoot,
                Port = int.Parse(configurationValues["port"]), SecurePort = 8443,
            };
    }

    private sealed class PortIsTheEndpoint : IServiceEndpointSource
    {
        public IReadOnlyList<DeclaredEndpoint> Endpoints(
            PackageId packageId, IReadOnlyDictionary<string, string> configurationValues) =>
            configurationValues.TryGetValue("port", out var port)
                ? [new DeclaredEndpoint { Port = int.Parse(port), ServiceLabel = packageId.Value }]
                : [];
    }

    private sealed class Publisher(Func<bool> secure, Func<bool> folders) : ISitePublisher
    {
        public bool ServesFolders(DeclaredSites declared) => folders();

        public bool ServesSecurely(DeclaredSites declared) => secure();

        public Task<OperationResult<bool>> PublishAsync(
            DeclaredSites declared, IReadOnlyList<ProjectSite> sites, bool running, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class Files : IJsonFileStore
    {
        public List<(string Path, string Content)> Written { get; } = [];

        public Task<OperationResult<T?>> ReadAsync<T>(string path, CancellationToken cancellationToken = default)
            where T : class => throw new NotSupportedException();

        public Task<OperationResult> WriteAsync<T>(string path, T value, CancellationToken cancellationToken = default)
            where T : class
        {
            Written.Add((path, JsonSerializer.Serialize(value)));

            return Task.FromResult(OperationResult.Success());
        }
    }
}
