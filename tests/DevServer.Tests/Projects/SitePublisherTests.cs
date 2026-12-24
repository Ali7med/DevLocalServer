using System.Text.RegularExpressions;
using DevServer.Core.Abstractions;
using DevServer.Core.Results;
using DevServer.Infrastructure.Projects;
using DevServer.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DevServer.Tests.Projects;

/// <summary>What is written into a web server's settings (CR-53).</summary>
public sealed class SitePublisherTests : IDisposable
{
    private readonly TemporaryDirectory _directory = new();
    private readonly FakeLocalHttps _https = new();
    private readonly SitePublisher _publisher;
    private readonly DeclaredSites _declared;

    public SitePublisherTests()
    {
        _publisher = Publisher();

        _declared = new DeclaredSites
        {
            Template = "site.template",
            File = _directory.File("sites.conf"),
            IncludedBy = _directory.File("main.conf"),
            InstallRoot = _directory.Path,
            Port = 80,
            SecurePort = 443,
            SecureTemplate = "secure.template",
            SecureServerTemplate = "once.template",
            PublicFolders = ["public"],
        };

        File.WriteAllText(_declared.IncludedBy, $"include \"{_declared.File.Replace('\\', '/')}\";");
    }

    public void Dispose() => _directory.Dispose();

    [Fact]
    public async Task Writing_the_same_sites_again_changes_nothing()
    {
        var site = Site(Folder("shop"));

        Assert.True((await _publisher.PublishAsync(_declared, [site], running: false)).Value);
        Assert.False((await _publisher.PublishAsync(_declared, [site], running: false)).Value);
        Assert.True((await _publisher.PublishAsync(_declared, [], running: false)).Value);
        Assert.DoesNotContain("shop.localhost", Written(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, "127.0.0.1")]
    [InlineData(true, "[::1]")]
    public async Task A_program_of_the_projects_own_is_passed_on_to_where_it_answers(bool isOnIpv6, string host)
    {
        var declared = _declared with { AppTemplate = "app.template", SecureAppTemplate = "secureApp.template" };
        var site = Site(Folder("shop")) with { AppPort = 3001, AppIsOnIpv6 = isOnIpv6 };

        await _publisher.PublishAsync(declared, [site, Site(Folder("blog")) with { Host = "blog.localhost" }], running: false);

        Assert.Contains($"app shop.localhost {host}:3001", Written(), StringComparison.Ordinal);
        Assert.Contains("blog.localhost|80|", Written(), StringComparison.Ordinal);
        Assert.True(await _publisher.ServesAsync(declared, site));
        Assert.False(await _publisher.ServesAsync(declared, site with { AppPort = 3002 }));
    }

    [Fact]
    public async Task A_web_server_that_cannot_pass_on_says_so_and_serves_the_others()
    {
        var result = await _publisher.PublishAsync(
            _declared, [Site(Folder("shop")) with { AppPort = 3001 }, Site(Folder("blog")) with { Host = "blog.localhost" }], running: false);

        Assert.Equal(ProblemCodes.SiteAppNotServed, Assert.Single(result.Problems).Code);
        Assert.DoesNotContain("shop.localhost", Written(), StringComparison.Ordinal);
        Assert.Contains("blog.localhost", Written(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_public_folder_is_published_when_the_first_page_is_there()
    {
        var project = Folder("app");
        File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(project, "public")).FullName, "index.php"), "");
        File.WriteAllText(Path.Combine(project, ".env"), "secret");

        await _publisher.PublishAsync(_declared, [Site(project)], running: false);

        Assert.Contains("/app/public|", Written(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_first_page_in_the_project_itself_wins_over_a_public_folder()
    {
        var project = Folder("blog");
        File.WriteAllText(Path.Combine(project, "index.php"), "");
        File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(project, "public")).FullName, "index.html"), "");

        await _publisher.PublishAsync(_declared, [Site(project)], running: false);

        Assert.Contains("/blog|", Written(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("web", true)]
    [InlineData(".", true)]
    [InlineData("..", false)]
    [InlineData(@"..\shop-secret", false)]
    [InlineData(@"C:\Windows", false)]
    public async Task A_chosen_folder_has_to_be_inside_the_project(string chosen, bool served)
    {
        var project = Folder("shop");
        Directory.CreateDirectory(Path.Combine(project, "web"));
        Folder("shop-secret");

        var result = await _publisher.PublishAsync(_declared, [Site(project) with { PublicFolder = chosen }], running: false);

        Assert.True(result.IsSuccess);
        Assert.Equal(served, Written().Contains("shop.localhost", StringComparison.Ordinal));
        Assert.Equal(served, result.Problems.Count == 0);
    }

    [Fact]
    public async Task One_unusable_project_does_not_cost_the_others_their_site()
    {
        var result = await _publisher.PublishAsync(
            _declared,
            [
                Site(_directory.File("deleted")) with { ProjectName = "deleted" },
                Site(Folder("us$er")) with { ProjectName = "dollar" },
                Site(Folder("fine")) with { Host = "fine.localhost" },
            ],
            running: false);

        Assert.Equal(["deleted", "dollar"], result.Problems.Select(problem => problem.Component));
        Assert.All(result.Problems, problem => Assert.Equal(ProblemCodes.SiteFolderUnusable, problem.Code));
        Assert.Contains("fine.localhost", Written(), StringComparison.Ordinal);
        Assert.DoesNotContain("$", Written(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_site_is_served_only_as_it_was_last_written()
    {
        var site = Site(Folder("shop"));
        Assert.False(await _publisher.ServesAsync(_declared, site));

        await _publisher.PublishAsync(_declared, [Site(Folder("blog")) with { Host = "blog.localhost" }], running: false);
        Assert.False(await _publisher.ServesAsync(_declared, site));

        await _publisher.PublishAsync(_declared, [site], running: false);
        Assert.True(await _publisher.ServesAsync(_declared, site));
        Assert.False(await _publisher.ServesAsync(_declared, site with { RuntimeAddress = "127.0.0.1:9001" }));
    }

    [Fact]
    public async Task Settings_written_before_sites_existed_are_reported()
    {
        File.WriteAllText(_declared.IncludedBy, "nothing about sites");

        var without = await _publisher.PublishAsync(_declared, [], running: false);
        var with = await _publisher.PublishAsync(_declared, [Site(Folder("shop"))], running: false);

        Assert.Empty(without.Problems);
        Assert.Equal(ProblemCodes.SitesNotIncluded, Assert.Single(with.Problems).Code);
    }

    [Fact]
    public async Task Https_is_added_beside_the_plain_address_once_it_is_on()
    {
        IReadOnlyList<ProjectSite> sites = [Site(Folder("shop")), Site(Folder("blog")) with { Host = "blog.localhost" }];

        await _publisher.PublishAsync(_declared, sites, running: false);
        Assert.False(_publisher.ServesSecurely(_declared));

        _https.IsOn = true;
        var changed = await _publisher.PublishAsync(_declared, sites, running: false);

        Assert.True(changed.Value);
        Assert.True(_publisher.ServesSecurely(_declared));
        Assert.Equal(["shop.localhost", "blog.localhost"], _https.Certified);
        Assert.Single(Regex.Matches(Written(), "once 443"));
        Assert.Equal(2, Regex.Matches(Written(), @"secure \S+ 443 \S+/sites\.crt").Count);
        Assert.Contains("blog.localhost|80|", Written(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_renewed_certificate_counts_as_a_change()
    {
        _https.IsOn = true;
        var site = Site(Folder("shop"));
        await _publisher.PublishAsync(_declared, [site], running: false);

        _https.Renews = false;
        Assert.False((await _publisher.PublishAsync(_declared, [site], running: true)).Value);

        _https.Renews = true;
        Assert.True((await _publisher.PublishAsync(_declared, [site], running: true)).Value);
    }

    [Fact]
    public async Task Another_program_on_the_https_port_costs_https_and_not_the_site()
    {
        _https.IsOn = true;
        var publisher = Publisher(new FakePortProbe { InUse = [443], Listener = "somebody" });

        var result = await publisher.PublishAsync(_declared, [Site(Folder("shop"))], running: false);

        Assert.True(result.IsSuccess);
        var problem = Assert.Single(result.Problems);
        Assert.Equal((ProblemCodes.SitesSecurePortInUse, "443: somebody"), (problem.Code, problem.Detail));
        Assert.Contains("shop.localhost|80|", Written(), StringComparison.Ordinal);
        Assert.False(publisher.ServesSecurely(_declared));
    }

    [Fact]
    public async Task The_web_server_itself_holding_the_https_port_is_not_a_conflict()
    {
        _https.IsOn = true;
        var site = Site(Folder("shop"));
        await _publisher.PublishAsync(_declared, [site], running: false);

        var publisher = Publisher(new FakePortProbe { InUse = [443] });
        var result = await publisher.PublishAsync(_declared, [site], running: true);

        Assert.Empty(result.Problems);
        Assert.True(publisher.ServesSecurely(_declared));
    }

    [Fact]
    public async Task Only_a_page_gets_a_folder_of_the_web_servers_own_address()
    {
        var declared = _declared with { FolderTemplate = "folder.template", FoldersFile = _directory.File("folders.conf") };
        var page = Site(Folder("tool")) with { Host = "tool.localhost", Path = "tool" };

        // The settings read the file, so it is there even when it holds nothing.
        Assert.True((await _publisher.PublishAsync(declared, [Site(Folder("shop"))], running: false)).Value);
        Assert.DoesNotContain("folder ", File.ReadAllText(declared.FoldersFile), StringComparison.Ordinal);

        Assert.True((await _publisher.PublishAsync(declared, [Site(Folder("shop")), page], running: false)).Value);
        Assert.Contains("folder /tool ", File.ReadAllText(declared.FoldersFile), StringComparison.Ordinal);
        Assert.DoesNotContain("shop", File.ReadAllText(declared.FoldersFile), StringComparison.Ordinal);

        // Changed on its own, it still asks for a restart.
        File.WriteAllText(declared.FoldersFile, "edited");
        Assert.True((await _publisher.PublishAsync(declared, [Site(Folder("shop")), page], running: false)).Value);
        Assert.False((await _publisher.PublishAsync(declared, [Site(Folder("shop")), page], running: false)).Value);

        Assert.False(_publisher.ServesFolders(declared));
        File.AppendAllText(declared.IncludedBy, $"include \"{declared.FoldersFile.Replace('\\', '/')}\";");
        Assert.True(_publisher.ServesFolders(declared));
    }

    [Fact]
    public async Task Every_name_that_is_no_sites_is_refused_after_all_of_them()
    {
        var declared = _declared with { UnknownTemplate = "unknown.template", SecureUnknownTemplate = "secureUnknown.template" };
        Assert.False(await _publisher.RefusesUnknownNamesAsync(declared));

        // Also with nothing to serve: the folder of the web server's own address is there all the same.
        Assert.True((await _publisher.PublishAsync(declared, [], running: false)).Value);
        Assert.EndsWith("refuse 80\n", Written(), StringComparison.Ordinal);
        Assert.True(await _publisher.RefusesUnknownNamesAsync(declared));

        await _publisher.PublishAsync(declared, [Site(Folder("shop"))], running: false);
        Assert.EndsWith("refuse 80\n", Written(), StringComparison.Ordinal);
        Assert.DoesNotContain("refuse secure", Written(), StringComparison.Ordinal);

        _https.IsOn = true;
        await _publisher.PublishAsync(declared, [Site(Folder("shop"))], running: false);
        Assert.Matches(@"(?s)shop\.localhost\|80.*secure shop\.localhost 443.*refuse 80\n\nrefuse secure 443 \S+/sites\.crt \S+/sites\.key\n$", Written());
        Assert.True(await _publisher.RefusesUnknownNamesAsync(declared));
    }

    [Fact]
    public async Task A_server_that_does_not_read_what_refuses_them_does_not_refuse_them()
    {
        var declared = _declared with { UnknownTemplate = "unknown.template" };
        await _publisher.PublishAsync(declared, [], running: false);
        Assert.True(await _publisher.RefusesUnknownNamesAsync(declared));

        // Written by an earlier version of this application, for another port, or for a server without it.
        Assert.False(await _publisher.RefusesUnknownNamesAsync(declared with { Port = 81 }));
        Assert.False(await _publisher.RefusesUnknownNamesAsync(_declared));
        await _publisher.PublishAsync(_declared, [], running: false);
        Assert.False(await _publisher.RefusesUnknownNamesAsync(declared));

        await _publisher.PublishAsync(declared, [], running: false);
        File.WriteAllText(_declared.IncludedBy, "nothing about sites");
        Assert.False(await _publisher.RefusesUnknownNamesAsync(declared));
    }

    private SitePublisher Publisher(FakePortProbe? ports = null) =>
        new(new OneTemplate(), _https, ports ?? new FakePortProbe(), NullLogger<SitePublisher>.Instance);

    private string Folder(string name) => Directory.CreateDirectory(_directory.File(name)).FullName;

    private string Written() => File.ReadAllText(_declared.File);

    private static ProjectSite Site(string location) => new()
    {
        ProjectName = "shop",
        Host = "shop.localhost",
        Location = location,
        RuntimeAddress = "127.0.0.1:9000",
    };

    private sealed class OneTemplate : IDeclarationSource
    {
        public Task<string?> ReadProjectTypesAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<string?>(null);

        public Task<string?> ReadTemplateAsync(string name, CancellationToken cancellationToken = default) =>
            Task.FromResult<string?>(name switch
            {
                "secure.template" => "secure {host} {securePort} {certificate} {certificateKey}\n",
                "folder.template" => "folder /{path} {documentRoot} {runtimeAddress}\n",
                "app.template" => "app {host} {appHost}:{appPort}\n",
                "secureApp.template" => "secureApp {host} {appHost}:{appPort} {certificate}\n",
                "once.template" => "once {securePort}\n",
                "unknown.template" => "refuse {port}\n",
                "secureUnknown.template" => "refuse secure {securePort} {certificate} {certificateKey}\n",
                _ => "{host}|{port}|{documentRoot}|{runtimeAddress}\n",
            });

        public Task<IReadOnlyDictionary<string, string>> ReadAllAsync(CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }
}
