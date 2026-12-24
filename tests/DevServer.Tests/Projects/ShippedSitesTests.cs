using System.Text.RegularExpressions;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Infrastructure.Projects;
using DevServer.Packages.Declarations;
using DevServer.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DevServer.Tests.Projects;

/// <summary>
/// What the shipped web servers are told about names nobody knows (CR-73). What they then do is for the
/// end-to-end run, which has the real programs.
/// </summary>
public sealed class ShippedSitesTests : IDisposable
{
    private readonly TemporaryDirectory _directory = new();

    public void Dispose() => _directory.Dispose();

    public static TheoryData<string> WebServers { get; } =
        [.. Declarations().Where(declaration => declaration.Sites is not null).Select(declaration => declaration.Id.Value)];

    [Theory]
    [MemberData(nameof(WebServers))]
    public async Task A_shipped_web_server_refuses_unknown_names_with_and_without_https(string server)
    {
        var declared = Sites(server);
        Directory.CreateDirectory(Path.GetDirectoryName(declared.File)!);
        File.WriteAllText(declared.IncludedBy, $"include \"{declared.File.Replace('\\', '/')}\"");
        var publisher = new SitePublisher(new Shipped(), new FakeLocalHttps { IsOn = true }, new FakePortProbe(), NullLogger<SitePublisher>.Instance);
        var site = new ProjectSite
        {
            ProjectName = "shop",
            Host = "shop.localhost",
            Aliases = ["quiet-river.trycloudflare.com"],
            Location = Directory.CreateDirectory(_directory.File("shop")).FullName,
            RuntimeAddress = "127.0.0.1:9000",
        };

        Assert.Empty((await publisher.PublishAsync(declared, [site], running: false)).Problems);
        Assert.True(await publisher.RefusesUnknownNamesAsync(declared));

        var written = File.ReadAllText(declared.File).ReplaceLineEndings("\n");
        var last = written[written.LastIndexOf("quiet-river.trycloudflare.com", StringComparison.Ordinal)..];

        foreach (var port in new[] { "127.0.0.1:8080", "127.0.0.1:8443" })
        {
            // One of them for each port, after every site, and with nothing of this computer in it.
            Assert.Single(Regex.Matches(last, $@"(listen +{Regex.Escape(port)}( ssl)? default_server;|<VirtualHost {Regex.Escape(port)}>)"));
        }

        Assert.Equal(2, Regex.Matches(last, @"(?m)^    (return 444;|RewriteRule \^ - \[F\])$").Count);
        Assert.DoesNotContain("folders.conf", written, StringComparison.Ordinal);
    }

    [Fact]
    public void The_pages_with_a_folder_are_reached_by_the_names_of_this_computer_only()
    {
        var nginx = new Shipped().Read("nginx.conf.template");
        var apache = new Shipped().Read("apache.conf.template");

        Assert.Equal(["localhost 127.0.0.1"], Regex.Matches(nginx, @"(?m)^\s*server_name +(.+);").Select(match => match.Groups[1].Value));
        Assert.Contains("ServerName localhost\n    ServerAlias 127.0.0.1\n", apache.ReplaceLineEndings("\n"), StringComparison.Ordinal);
    }

    private DeclaredSites Sites(string server)
    {
        var catalog = new PackageCatalogProvider();
        catalog.Set(PackageCatalog.Load(Documents()));
        var id = Declarations().First(declaration => declaration.Id.Value == server).Id;

        return new DeclaredSiteSource(catalog, new Port())
            .Sites(FakeVersionManager.Record(id, "1.0") with { InstallRoot = _directory.File(server) }, new Dictionary<string, string>())!;
    }

    private static IReadOnlyList<PackageDeclaration> Declarations() => [.. PackageCatalog.Load(Documents()).Declarations];

    private static Dictionary<string, string> Documents() => Directory
        .EnumerateFiles(Path.Combine(AppContext.BaseDirectory, "Content", "Declarations"), "*.json")
        .ToDictionary(file => Path.GetFileName(file)!, File.ReadAllText, StringComparer.Ordinal);

    private sealed class Port : IServiceEndpointSource
    {
        public IReadOnlyList<DeclaredEndpoint> Endpoints(PackageId packageId, IReadOnlyDictionary<string, string> configurationValues) =>
            [new DeclaredEndpoint { Port = 8080, ServiceLabel = packageId.Value }];
    }

    private sealed class Shipped : IDeclarationSource
    {
        public string Read(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Content", "Templates", name));

        public Task<string?> ReadTemplateAsync(string name, CancellationToken cancellationToken = default) => Task.FromResult<string?>(Read(name));

        public Task<string?> ReadProjectTypesAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<IReadOnlyDictionary<string, string>> ReadAllAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
