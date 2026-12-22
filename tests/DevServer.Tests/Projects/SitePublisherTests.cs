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
    private readonly SitePublisher _publisher = new(new OneTemplate(), NullLogger<SitePublisher>.Instance);
    private readonly DeclaredSites _declared;

    public SitePublisherTests()
    {
        _declared = new DeclaredSites
        {
            Template = "site.template",
            File = _directory.File("sites.conf"),
            IncludedBy = _directory.File("main.conf"),
            InstallRoot = _directory.Path,
            Port = 8081,
            PublicFolders = ["public"],
        };

        File.WriteAllText(_declared.IncludedBy, $"include \"{_declared.File.Replace('\\', '/')}\";");
    }

    public void Dispose() => _directory.Dispose();

    [Fact]
    public async Task Writing_the_same_sites_again_changes_nothing()
    {
        var site = Site(Folder("shop"));

        Assert.True((await _publisher.PublishAsync(_declared, [site])).Value);
        Assert.False((await _publisher.PublishAsync(_declared, [site])).Value);
        Assert.True((await _publisher.PublishAsync(_declared, [])).Value);
        Assert.DoesNotContain("shop.localhost", Written(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_public_folder_is_published_when_the_first_page_is_there()
    {
        var project = Folder("app");
        File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(project, "public")).FullName, "index.php"), "");
        File.WriteAllText(Path.Combine(project, ".env"), "secret");

        await _publisher.PublishAsync(_declared, [Site(project)]);

        Assert.Contains("/app/public|", Written(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_first_page_in_the_project_itself_wins_over_a_public_folder()
    {
        var project = Folder("blog");
        File.WriteAllText(Path.Combine(project, "index.php"), "");
        File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(project, "public")).FullName, "index.html"), "");

        await _publisher.PublishAsync(_declared, [Site(project)]);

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

        var result = await _publisher.PublishAsync(_declared, [Site(project) with { PublicFolder = chosen }]);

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
            ]);

        Assert.Equal(["deleted", "dollar"], result.Problems.Select(problem => problem.Component));
        Assert.All(result.Problems, problem => Assert.Equal(ProblemCodes.SiteFolderUnusable, problem.Code));
        Assert.Contains("fine.localhost", Written(), StringComparison.Ordinal);
        Assert.DoesNotContain("$", Written(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Settings_written_before_sites_existed_are_reported()
    {
        File.WriteAllText(_declared.IncludedBy, "nothing about sites");

        var without = await _publisher.PublishAsync(_declared, []);
        var with = await _publisher.PublishAsync(_declared, [Site(Folder("shop"))]);

        Assert.Empty(without.Problems);
        Assert.Equal(ProblemCodes.SitesNotIncluded, Assert.Single(with.Problems).Code);
    }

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
        public Task<string?> ReadTemplateAsync(string name, CancellationToken cancellationToken = default) =>
            Task.FromResult<string?>("{host}|{port}|{documentRoot}|{runtimeAddress}\n");

        public Task<IReadOnlyDictionary<string, string>> ReadAllAsync(CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }
}
