using DevServer.Core.Abstractions;
using DevServer.Core.Capabilities;
using DevServer.Core.Domain;
using DevServer.Core.Modules.ServiceManager;
using DevServer.Core.Results;
using DevServer.Tests.Support;
using Xunit;

namespace DevServer.Tests.Capabilities;

/// <summary>Which Projects a web server serves, and with which runtime (CR-53).</summary>
public sealed class ProjectSitesTests
{
    private readonly FakeProjectStore _projects = new();
    private readonly FakeEnvironmentStore _environments = new();
    private readonly FakeInstalledPackageStore _installed = new();
    private readonly FakePackageConfigurationStore _configuration = new();
    private readonly ProjectSettings _settings = new();
    private readonly Publisher _publisher = new();
    private readonly FakeWebTools _tools = new();
    private readonly FakeApplicationSettingsService _application = new();
    private readonly FakeHostNames _names = new();
    private readonly FakePublicNames _public = new();

    private ProjectSites Sites() => new(
        _projects, _settings, _environments, _installed, _configuration,
        new WebServerDeclares(), new PortValueIsTheEndpoint(), _publisher, _publisher, _tools, _tools, _application, _names, _public, _projects);

    [Fact]
    public async Task Projects_on_one_web_server_each_get_the_runtime_of_their_environment()
    {
        await InstallAsync("web", "1.0", "8081");
        await InstallAsync("runtime", "8.3", "9001");
        await InstallAsync("runtime", "8.5", "9002");
        _environments.With("old", "Old", ("web", "1.0"), ("runtime", "8.3"));
        _environments.With("new", "New", ("web", "1.0"), ("runtime", "8.5"));
        await AddAsync("shop", "old");
        await AddAsync("blog", "new");

        await Sites().PrepareAsync(await SubjectAsync("web"), running: false);

        Assert.Equal(
            [("blog.localhost", "127.0.0.1:9002"), ("shop.localhost", "127.0.0.1:9001")],
            _publisher.Sites.Select(site => (site.Host, site.RuntimeAddress)));
    }

    [Fact]
    public async Task Whether_strangers_are_refused_is_asked_of_the_projects_own_web_server()
    {
        await InstallAsync("web", "1.0", "80");
        _environments.With("site", "Site", ("web", "1.0"));
        _environments.With("none", "None");
        var shop = await AddAsync("shop", "site");
        var script = await AddAsync("script", "none");

        Assert.False(await Sites().RefusesUnknownNamesAsync(shop.Id));

        _publisher.RefusesUnknownNames = true;
        Assert.True(await Sites().RefusesUnknownNamesAsync(shop.Id));
        Assert.False(await Sites().RefusesUnknownNamesAsync(script.Id));
    }

    [Fact]
    public async Task A_project_has_its_short_address_only_when_windows_knows_it_and_keeps_the_other()
    {
        await InstallAsync("web", "1.0", "80");
        _environments.With("same", "Same", ("web", "1.0"));
        await AddAsync("shop", "same");
        await AddAsync("blog", "same");
        var names = new SiteNames(_application, _projects, _tools, _names);

        Assert.True((await names.EnsureAsync()).IsSuccess);
        Assert.Equal(0, _names.Asked);

        _names.Refusal = Problem.Warning(ProblemCodes.ElevationDeclined);
        Assert.False((await names.TurnOnAsync()).IsSuccess);
        Assert.False(names.IsOn);

        _names.Refusal = null;
        Assert.True((await names.TurnOnAsync()).IsSuccess);
        await AddAsync("later", "same");

        Assert.Equal(["blog.test", "later.localhost", "shop.test"], (await Sites().AddressesAsync()).Values.Select(address => address.Host).Order());

        await Sites().PrepareAsync(await SubjectAsync("web"), running: false);
        var site = _publisher.Sites.Single(entry => entry.ProjectName == "shop");
        Assert.Equal(("shop.localhost", "shop.test"), (site.Host, Assert.Single(site.Aliases)));

        // The new one needs Windows again, and once it has all of them nobody is asked.
        var asked = _names.Asked;
        await names.EnsureAsync();
        await names.EnsureAsync();
        Assert.Equal(asked + 1, _names.Asked);
        Assert.Contains("later.test", _names.Known);

        await names.TurnOffAsync();
        Assert.Empty(_names.Known);
        Assert.All((await Sites().AddressesAsync()).Values, address => Assert.EndsWith(".localhost", address.Host));
    }

    [Fact]
    public async Task A_shared_site_answers_to_its_public_name_too_and_no_other_does()
    {
        await InstallAsync("web", "1.0", "8081");
        _environments.With("same", "Same", ("web", "1.0"));
        var shop = await AddAsync("shop", "same");
        await AddAsync("blog", "same");
        _public.Set(shop.Id, "quiet-river.trycloudflare.com");

        await Sites().PrepareAsync(await SubjectAsync("web"), running: false);
        Assert.Equal(["quiet-river.trycloudflare.com"], _publisher.Sites.Single(site => site.ProjectName == "shop").Aliases);
        Assert.Empty(_publisher.Sites.Single(site => site.ProjectName == "blog").Aliases);

        // Its own address stays what it is.
        Assert.Equal("shop.localhost", (await Sites().AddressesAsync())[shop.Id].Host);
        Assert.Equal(new Uri("http://127.0.0.1:8081/"), await Sites().OriginAsync(shop.Id));

        _public.Remove(shop.Id);
        await Sites().PrepareAsync(await SubjectAsync("web"), running: false);
        Assert.All(_publisher.Sites, site => Assert.Empty(site.Aliases));
    }

    [Fact]
    public async Task Only_projects_whose_environment_supplies_this_installation_are_served()
    {
        await InstallAsync("web", "1.0", "8081");
        _environments.With("same", "Same", ("web", "1.0"));
        _environments.With("other", "Other", ("web", "2.0"));
        await AddAsync("served", "same");
        await AddAsync("elsewhere", "other");
        await AddAsync("unassigned", null);

        await Sites().PrepareAsync(await SubjectAsync("web"), running: false);

        Assert.Equal("served", Assert.Single(_publisher.Sites).ProjectName);
    }

    [Fact]
    public async Task A_web_server_needs_a_runtime_only_for_a_started_project_that_has_one()
    {
        PackageId[] runtime = [Id("runtime"), Id("other")];
        _environments.With("code", "Code", ("web", "1.0"), ("runtime", "8.5"));
        _environments.With("own", "Own", ("web", "1.0"), ("compiler", "1.0"));
        _environments.With("elsewhere", "Elsewhere", ("web", "2.0"), ("runtime", "8.5"));
        var code = await AddAsync("shop", "code");
        var own = await AddAsync("app", "own");
        var elsewhere = await AddAsync("blog", "elsewhere");
        Task<bool> NeedsAsync() => Sites().NeedsAsync(Id("web"), "1.0", runtime);

        // Started for itself: all there is to go by is what it is declared to need.
        await _projects.SetStartedAsync(elsewhere.Id, true);
        Assert.True(await NeedsAsync());

        await _projects.SetStartedAsync(own.Id, true);
        Assert.False(await NeedsAsync());

        await _projects.SetStartedAsync(code.Id, true);
        Assert.True(await NeedsAsync());
    }

    private static PackageId Id(string value) => PackageId.TryCreate(value, out var id) ? id.Value : default;

    [Fact]
    public async Task An_environment_without_a_runtime_uses_what_the_web_server_was_installed_with()
    {
        await InstallAsync("web", "1.0", "8081");
        _environments.With("static", "Static", ("web", "1.0"));
        await AddAsync("site", "static");

        await Sites().PrepareAsync(await SubjectAsync("web"), running: false);

        Assert.Equal("127.0.0.1:9000", Assert.Single(_publisher.Sites).RuntimeAddress);
    }

    [Fact]
    public async Task A_missing_runtime_is_reported_and_never_replaced_by_another_version()
    {
        await InstallAsync("web", "1.0", "8081");
        _environments.With("broken", "Broken", ("web", "1.0"), ("runtime", "8.1"));
        await AddAsync("shop", "broken");

        var prepared = await Sites().PrepareAsync(await SubjectAsync("web"), running: false);

        Assert.True(prepared.IsSuccess);
        Assert.Empty(_publisher.Sites);
        var problem = Assert.Single(prepared.Problems);
        Assert.Equal((ProblemCodes.SiteRuntimeUnknown, "shop"), (problem.Code, problem.Component));
    }

    [Fact]
    public async Task The_folder_the_user_chose_is_passed_on()
    {
        await InstallAsync("web", "1.0", "8081");
        _environments.With("e", "E", ("web", "1.0"));
        var project = await AddAsync("shop", "e");
        _settings.Values[project.Id] = new Dictionary<string, string> { [ProjectSites.PublicFolderKey] = "web/root" };

        await Sites().PrepareAsync(await SubjectAsync("web"), running: false);

        Assert.Equal("web/root", Assert.Single(_publisher.Sites).PublicFolder);
    }

    [Fact]
    public async Task Whether_a_project_is_served_is_asked_about_the_site_it_should_have_now()
    {
        await InstallAsync("web", "1.0", "8081");
        await InstallAsync("runtime", "8.3", "9001");
        _environments.With("e", "E", ("web", "1.0"), ("runtime", "8.3"));
        _environments.With("tools", "Tools", ("runtime", "8.3"));
        var shop = await AddAsync("shop", "e");
        var script = await AddAsync("script", "tools");

        Assert.False(await Sites().IsServedAsync(shop.Id));
        Assert.Equal(("shop.localhost", "127.0.0.1:9001"), (_publisher.Asked?.Host, _publisher.Asked?.RuntimeAddress));

        // Nothing serves this one, so there is nothing it could be missing.
        Assert.True(await Sites().IsServedAsync(script.Id));
    }

    [Fact]
    public async Task A_package_that_serves_no_sites_is_left_alone()
    {
        await InstallAsync("runtime", "8.3", "9001");

        var prepared = await Sites().PrepareAsync(await SubjectAsync("runtime"), running: false);

        Assert.True(prepared.IsSuccess);
        Assert.False(prepared.Value);
        Assert.Equal(0, _publisher.Calls);
    }

    [Fact]
    public async Task An_address_names_the_project_and_the_port_and_only_where_something_serves_it()
    {
        await InstallAsync("web", "1.0", "8081");
        _environments.With("e", "E", ("runtime", "8.3"), ("web", "1.0"));
        _environments.With("gone", "Gone", ("web", "9.9"));
        var shop = await AddAsync("shop", "e");
        await AddAsync("unassigned", null);
        await AddAsync("uninstalled", "gone");

        var addresses = await Sites().AddressesAsync();

        Assert.Equal("http://shop.localhost:8081/", Assert.Single(addresses).Value.AbsoluteUri);
        Assert.True(addresses.ContainsKey(shop.Id));

        // The browser's own ports are left out of an address.
        _publisher.Secure = true;
        Assert.Equal("https://shop.localhost/", Assert.Single(await Sites().AddressesAsync()).Value.AbsoluteUri);
    }

    [Fact]
    public async Task Installed_pages_are_served_beside_the_projects()
    {
        await InstallAsync("web", "1.0", "8081");
        _tools.Sites.Add(new WebToolSite
        {
            Tool = null!,
            Runtime = null!,
            Site = new ProjectSite
            {
                ProjectName = "Page", Host = "page.localhost", Location = @"C:\page", RuntimeAddress = "127.0.0.1:9001",
            },
        });

        await Sites().PrepareAsync(await SubjectAsync("web"), running: false);

        Assert.Equal(["page.localhost"], _publisher.Sites.Select(site => site.Host));
    }

    [Fact]
    public async Task A_database_that_starts_is_in_the_list_the_pages_read()
    {
        await InstallAsync("store", "1.0", "3307");

        await Sites().PrepareAsync(await SubjectAsync("store"), running: false);

        Assert.Equal(1, _tools.Preparations);
        Assert.Equal(0, _publisher.Calls);
    }

    private async Task InstallAsync(string package, string version, string port)
    {
        _installed.With(package, version);
        var record = (await _installed.GetAllAsync()).Single(r => r.PackageId.Value == package && r.Version == version);

        _configuration.With(
            new PackageConfiguration
            {
                PackageId = record.PackageId,
                Version = version,
                DeclarationRevision = "1",
                Values = new Dictionary<string, string> { ["port"] = port, ["runtimeAddress"] = "127.0.0.1:9000" },
            },
            record.InstallRoot);
    }

    private int _day;

    private async Task<Project> AddAsync(string name, string? environment)
    {
        var project = new Project
        {
            Id = ProjectId.New(),
            Name = name,
            Location = $@"D:\work\{name}",
            Type = ProjectType.TryCreate("web", out var type) ? type.Value : default,
            Origin = ProjectOrigin.Registered,
            RegisteredAt = DateTimeOffset.UnixEpoch.AddDays(_day++),
        };

        _projects.With(project);

        if (environment is not null && EnvironmentId.TryCreate(environment, out var id))
        {
            await _projects.SetAssignedEnvironmentAsync(project.Id, id.Value);
        }

        return project;
    }

    private async Task<ServiceSubject> SubjectAsync(string package)
    {
        var record = (await _installed.GetAllAsync()).Last(r => r.PackageId.Value == package);
        var values = await _configuration.ReadAsync(record.PackageId, record.Version, record.InstallRoot);

        return new ServiceSubject { Installation = record, ConfigurationValues = values.Value!.Values };
    }

    private sealed class WebServerDeclares : IDeclaredSiteSource
    {
        public DeclaredSites? Sites(InstallationRecord record, IReadOnlyDictionary<string, string> configurationValues) =>
            record.PackageId.Value != "web" ? null : new DeclaredSites
            {
                Template = "site.template",
                File = Path.Combine(record.InstallRoot, "sites.conf"),
                IncludedBy = Path.Combine(record.InstallRoot, "main.conf"),
                InstallRoot = record.InstallRoot,
                Port = int.Parse(configurationValues["port"]),
                SecurePort = 443,
                Runtimes = [PackageId.TryCreate("runtime", out var id) ? id.Value : default],
                RuntimeAddress = configurationValues.GetValueOrDefault("runtimeAddress"),
            };
    }

    private sealed class PortValueIsTheEndpoint : IServiceEndpointSource
    {
        public IReadOnlyList<DeclaredEndpoint> Endpoints(PackageId packageId, IReadOnlyDictionary<string, string> configurationValues) =>
            configurationValues.TryGetValue("port", out var port)
                ? [new DeclaredEndpoint { Port = int.Parse(port), ServiceLabel = packageId.Value }]
                : [];
    }

    private sealed class ProjectSettings : IProjectConfigurationStore
    {
        public Dictionary<ProjectId, IReadOnlyDictionary<string, string>> Values { get; } = [];

        public Task<OperationResult<ProjectConfiguration>> ReadAsync(ProjectId projectId, CancellationToken cancellationToken = default) =>
            Task.FromResult(OperationResult<ProjectConfiguration>.Success(new ProjectConfiguration
            {
                ProjectId = projectId,
                Values = Values.GetValueOrDefault(projectId) ?? new Dictionary<string, string>(),
            }));

        public Task<OperationResult> WriteAsync(ProjectConfiguration configuration, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<OperationResult> RemoveAsync(ProjectId projectId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class Publisher : ISitePublisher, ISiteReader
    {
        public ProjectSite? Asked { get; private set; }

        public Task<bool> ServesAsync(DeclaredSites declared, ProjectSite site, CancellationToken cancellationToken = default)
        {
            Asked = site;
            return Task.FromResult(false);
        }

        public bool RefusesUnknownNames { get; set; }

        public Task<bool> RefusesUnknownNamesAsync(DeclaredSites declared, CancellationToken cancellationToken = default) =>
            Task.FromResult(RefusesUnknownNames);

        public bool ServesFolders(DeclaredSites declared) => false;

        public IReadOnlyList<ProjectSite> Sites { get; private set; } = [];

        public int Calls { get; private set; }

        public bool Secure { get; set; }

        public bool ServesSecurely(DeclaredSites declared) => Secure;

        public Task<OperationResult<bool>> PublishAsync(
            DeclaredSites declared, IReadOnlyList<ProjectSite> sites, bool running, CancellationToken cancellationToken = default)
        {
            Calls++;
            Sites = sites;
            return Task.FromResult(OperationResult<bool>.Success(true));
        }
    }
}
