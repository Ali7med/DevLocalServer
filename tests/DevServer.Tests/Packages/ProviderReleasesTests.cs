using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Results;
using DevServer.Packages.Declarations;
using DevServer.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DevServer.Tests.Packages;

/// <summary>
/// Versions read from the providers (CR-54), against the shipped declarations and the providers'
/// own formats.
/// </summary>
public sealed class ProviderReleasesTests
{
    private const string NodeList = "https://nodejs.org/dist/index.json";

    private static readonly string A = new('a', 64);

    private static readonly string B = new('b', 64);

    private static PackageId Id(string value)
    {
        Assert.True(PackageId.TryCreate(value, out var id));
        return id.Value;
    }

    private sealed class Documents : Dictionary<string, string>, IProviderDocumentSource
    {
        public List<string> Asked { get; } = [];

        public Task<OperationResult<string>> ReadAsync(string location, CancellationToken cancellationToken = default)
        {
            lock (Asked)
            {
                Asked.Add(location);
            }

            return Task.FromResult(TryGetValue(location, out var text)
                ? OperationResult<string>.Success(text)
                : OperationResult<string>.Failure(Problem.Warning(ProblemCodes.RepositoryRetrievalFailed, location)));
        }
    }

    private sealed class Store : IProviderReleaseStore
    {
        public StoredReleases Kept { get; set; } = StoredReleases.None;

        public Task<StoredReleases> ReadAsync(CancellationToken cancellationToken = default) => Task.FromResult(Kept);

        public Task WriteAsync(StoredReleases releases, CancellationToken cancellationToken = default)
        {
            Kept = releases;
            return Task.CompletedTask;
        }
    }

    private static PackageCatalogProvider Shipped() => ShippedDeclarations.Provider();

    private static ProviderReleases Over(
        PackageCatalogProvider catalog,
        Documents documents,
        Store? store = null,
        FakeInstalledPackageStore? installed = null) =>
        new(
            catalog,
            documents,
            store ?? new Store(),
            installed ?? new FakeInstalledPackageStore(),
            new TestClock(),
            NullLogger<ProviderReleases>.Instance);

    private static IReadOnlyList<string> Versions(PackageCatalogProvider catalog, string package) =>
        [.. catalog.Current.Find(Id(package)).Value!.Versions.Select(version => version.Version)];

    private static string NodeRow(string version, bool lts = true) =>
        $$"""{"version":"v{{version}}","date":"2030-01-01","files":["win-x64-zip"],"npm":"1.0.0","lts":{{(lts ? "\"Name\"" : "false")}},"security":false}""";

    private static string NodeSums(string version) => $"https://nodejs.org/dist/v{version}/SHASUMS256.txt";

    private const string InParts =
        """
        {
          "id": "parts", "name": "Parts", "type": "Runtime", "descriptionCode": "x", "revision": "1",
          "versions": [ {
            "version": "1.0.0", "source": "https://example.org/1.0.0/main.tar.gz", "reference": "parts/1.0.0",
            "parts": [ { "name": "second", "source": "https://example.org/1.0.0/second.tar.gz", "reference": "parts/1.0.0/second" } ] } ],
          "updates": {
            "lists": ["https://example.org/list"], "pattern": "v(?<version>\\d+\\.\\d+\\.\\d+)", "line": 1,
            "source": "https://example.org/{version}/main.tar.gz",
            "checksum": { "location": "https://example.org/{version}/main.tar.gz.sha256", "pattern": "^(?<sha256>[0-9a-f]{64})" },
            "parts": [ { "name": "second", "source": "https://example.org/{version}/second.tar.gz", "reference": "https://example.org/{version}/second.tar.gz.sha256" } ]
          },
          "discovery": {},
          "operations": { "install": [ { "kind": "extractArchive", "strip": 2, "skip": ["share/doc"] }, { "kind": "ensureDirectory", "path": "{root}/logs" } ] }
        }
        """;

    [Theory]
    [InlineData(true)]
    [InlineData(false)]    // one part without a digest: the version is not offered
    public async Task A_version_made_of_parts_needs_a_digest_for_each(bool complete)
    {
        var provider = new PackageCatalogProvider();
        provider.Set(PackageCatalog.Load([KeyValuePair.Create("parts.json", InParts)]));
        var documents = new Documents { ["https://example.org/list"] = "v1.2.0", ["https://example.org/1.2.0/main.tar.gz.sha256"] = $"{A}  main.tar.gz" };

        if (complete)
        {
            documents["https://example.org/1.2.0/second.tar.gz.sha256"] = $"{B}  second.tar.gz";
        }

        var releases = Over(provider, documents);
        await releases.CheckAsync();

        Assert.Equal(complete ? ["1.0.0", "1.2.0"] : ["1.0.0"], Versions(provider, "parts"));
        Assert.Equal(complete ? A : null, releases.Integrity("parts/1.2.0")?.Hash);
        Assert.Equal(complete ? B : null, releases.Integrity("parts/1.2.0/second")?.Hash);
        Assert.Equal(complete ? "https://example.org/1.2.0/second.tar.gz" : null,
            provider.Current.Find(Id("parts")).Value!.Versions.FirstOrDefault(version => version.Version == "1.2.0")?.Parts.Single().Source);
    }

    [Fact]
    public void Each_part_is_fetched_and_unpacked_over_the_first_before_the_rest_of_the_work()
    {
        var provider = new PackageCatalogProvider();
        provider.Set(PackageCatalog.Load([KeyValuePair.Create("parts.json", InParts)]));
        Assert.Empty(provider.Current.Problems);

        var plan = new DeclaredOperationPlanner(provider, new DeclaredValueSource(provider)).PlanInstall(new InstallPlanRequest
        {
            PackageId = Id("parts"), Version = "1.0.0", PackagesRoot = "packages",
        }).Value!.Plan;

        Assert.Equal(("second", "https://example.org/1.0.0/second.tar.gz"), (Assert.Single(plan.Additions).Name, plan.Additions[0].Artifact.Location));

        var steps = new DeclaredStepPlanResolver(provider, TestAppPaths.At(@"C:\DevServer")).Resolve(plan, new StepResolutionRequest
        {
            VersionedRoot = @"C:\parts",
            ArtifactPath = @"C:\cache\main.tar.gz",
            AdditionPaths = new Dictionary<string, string> { ["parts/1.0.0/second"] = @"C:\cache\second.tar.gz" },
        }).Value!;

        Assert.Equal(["extractArchive", "extractArchive", "ensureDirectory"], steps.Select(step => step.Kind));
        Assert.Equal([@"C:\cache\main.tar.gz", @"C:\cache\second.tar.gz"], steps.Take(2).Select(step => step.Parameters["archive"]));
        Assert.Equal(["2", "2"], steps.Take(2).Select(step => step.Parameters["strip"]));
        Assert.Equal(["share/doc", "share/doc"], steps.Take(2).Select(step => step.Parameters["skip"]));
        Assert.Equal(plan.Steps.Select(step => step.Label), steps.Select(step => step.Label));
    }

    [Fact]
    public async Task The_newest_version_of_each_supported_line_is_added_with_its_providers_digest()
    {
        var documents = new Documents
        {
            [NodeList] = "[" + string.Join(",\n",
                NodeRow("91.0.0", lts: false), NodeRow("90.2.0"), NodeRow("90.1.0"),
                NodeRow("24.99.1"), NodeRow("20.99.0")) + "]",
            [NodeSums("90.2.0")] = $"{B}  node-v90.2.0-win-x86.zip\n{A}  node-v90.2.0-win-x64.zip\n",
            [NodeSums("24.99.1")] = $"{B}  node-v24.99.1-win-x64.zip\n",
        };
        var catalog = Shipped();
        var before = Versions(catalog, "node");
        var releases = Over(catalog, documents);

        var check = await releases.CheckAsync();

        // Not 91, which has no long-term support, and not 20, older than anything shipped.
        Assert.Equal([.. before, "90.2.0", "24.99.1"], Versions(catalog, "node"));
        Assert.Equal(A, releases.Integrity("node/90.2.0")!.Hash);
        Assert.Contains(check.Added, release => release.Source == "https://nodejs.org/dist/v90.2.0/node-v90.2.0-win-x64.zip");
        Assert.DoesNotContain(NodeSums("90.1.0"), documents.Asked);
    }

    [Fact]
    public async Task A_version_with_nothing_to_verify_it_yet_gives_way_to_the_one_before()
    {
        var documents = new Documents
        {
            [NodeList] = NodeRow("24.99.1") + NodeRow("24.99.0"),
            [NodeSums("24.99.0")] = $"{A}  node-v24.99.0-win-x64.zip",
        };
        var catalog = Shipped();

        await Over(catalog, documents).CheckAsync();

        Assert.Contains("24.99.0", Versions(catalog, "node"));
        Assert.DoesNotContain("24.99.1", Versions(catalog, "node"));
    }

    [Theory]
    [InlineData("nginx", "https://api.github.com/repos/nginx/nginx/releases?per_page=10",
        """[{"tag_name":"release-1.99.1","assets":[{"name":"nginx-1.99.1.zip","uploader":{"login":"x"},"digest":"sha256:HASH","browser_download_url":"https://evil.example/nginx-1.99.1.zip"}]}]""",
        "1.99.1", "https://nginx.org/download/nginx-1.99.1.zip")]
    [InlineData("git", "https://api.github.com/repos/git-for-windows/git/releases?per_page=5",
        """[{"assets":[{"name":"Git-2.99.1.2-64-bit.exe","uploader":{"login":"ci[bot]"},"digest":"sha256:HASH","browser_download_url":"https://github.com/git-for-windows/git/releases/download/v2.99.1.windows.2/Git-2.99.1.2-64-bit.exe"}]}]""",
        "2.99.1.2", "https://github.com/git-for-windows/git/releases/download/v2.99.1.windows.2/Git-2.99.1.2-64-bit.exe")]
    [InlineData("php", "https://downloads.php.net/~windows/releases/releases.json",
        """{"8.99":{"nts-vs18-x64":{"zip":{"path": "php-8.99.1-nts-Win32-vs18-x64.zip", "size": "30MB", "sha256": "HASH"}}}}""",
        "8.99.1", "https://downloads.php.net/~windows/releases/archives/php-8.99.1-nts-Win32-vs18-x64.zip")]
    [InlineData("mariadb", "https://downloads.mariadb.org/rest-api/mariadb/11.8/latest/",
        """{"file_name": "mariadb-11.8.99-winx64.zip", "checksum": {"md5sum": "x", "sha256sum": "HASH"}}""",
        "11.8.99", "https://archive.mariadb.org/mariadb-11.8.99/winx64-packages/mariadb-11.8.99-winx64.zip")]
    public async Task Each_providers_own_format_is_read_and_the_address_stays_the_declared_one(
        string package, string list, string text, string version, string source)
    {
        var catalog = Shipped();
        var releases = Over(catalog, new Documents { [list] = text.Replace("HASH", A, StringComparison.Ordinal) });

        await releases.CheckAsync();

        var added = catalog.Current.Find(Id(package)).Value!.Versions.Single(entry => entry.Version == version);

        Assert.Equal(source, added.Source);
        Assert.Equal(A, releases.Integrity(added.Reference)!.Hash);
    }

    [Fact]
    public async Task A_checksum_page_written_in_capitals_is_read()
    {
        const string file = "https://www.apachelounge.com/download/VS18/binaries/httpd-2.4.99-300101-Win64-VS18.zip";
        var releases = Over(Shipped(), new Documents
        {
            ["https://www.apachelounge.com/download/"] =
                """<a href="/download/VS18/binaries/httpd-2.4.99-300101-Win64-VS18.zip">""",
            [file + ".txt"] = $"SHA256-Checksum for: httpd-2.4.99-300101-Win64-VS18.zip:\r\n{A.ToUpperInvariant()}\r\n",
        });

        await releases.CheckAsync();

        Assert.Equal(A, releases.Integrity("apache/2.4.99")!.Hash);
    }

    [Fact]
    public async Task A_provider_that_signs_instead_is_held_to_the_key_that_was_shipped()
    {
        var releases = Over(Shipped(), new Documents
        {
            ["https://api.github.com/repos/mysql/mysql-server/git/matching-refs/tags/mysql-8.4."] =
                """[{"ref": "refs/tags/mysql-8.4.99"}]""",
            ["https://cdn.mysql.com/archives/mysql-8.4/mysql-8.4.99-winx64.zip.asc"] = "SIGNATURE",
        });

        await releases.CheckAsync();

        Assert.Equal(
            new ProviderIntegrity(null, "SIGNATURE", "mysql-release-engineering.asc", "BCA43417C3B485DD128EC6D4B7B3B788A8D3785C"),
            releases.Integrity("mysql/8.4.99"));
    }

    [Fact]
    public async Task Being_offline_keeps_what_was_found_before_and_says_who_did_not_answer()
    {
        var documents = new Documents
        {
            [NodeList] = NodeRow("24.99.1"),
            [NodeSums("24.99.1")] = $"{A}  node-v24.99.1-win-x64.zip",
        };
        var catalog = Shipped();
        var releases = Over(catalog, documents);

        await releases.CheckAsync();
        documents.Clear();
        var check = await releases.CheckAsync();

        Assert.Contains("24.99.1", Versions(catalog, "node"));
        Assert.Empty(check.Added);
        Assert.Contains("Node.js", check.Unread);
    }

    [Fact]
    public async Task A_replaced_version_goes_unless_it_is_installed()
    {
        var documents = new Documents
        {
            [NodeList] = NodeRow("24.99.1") + NodeRow("22.99.1"),
            [NodeSums("24.99.1")] = $"{A}  node-v24.99.1-win-x64.zip",
            [NodeSums("22.99.1")] = $"{A}  node-v22.99.1-win-x64.zip",
        };
        var catalog = Shipped();
        var releases = Over(catalog, documents, installed: new FakeInstalledPackageStore().With("node", "24.99.1"));

        await releases.CheckAsync();

        documents[NodeList] = NodeRow("24.99.2") + NodeRow("22.99.2");
        documents[NodeSums("24.99.2")] = $"{A}  node-v24.99.2-win-x64.zip";
        documents[NodeSums("22.99.2")] = $"{A}  node-v22.99.2-win-x64.zip";
        await releases.CheckAsync();

        var versions = Versions(catalog, "node");

        Assert.Contains("24.99.2", versions);
        Assert.Contains("24.99.1", versions); // A repair downloads it again.
        Assert.Contains("22.99.2", versions);
        Assert.DoesNotContain("22.99.1", versions);
    }

    [Fact]
    public async Task What_was_found_is_offered_again_after_a_restart_without_asking()
    {
        var store = new Store();
        await Over(Shipped(), new Documents
        {
            [NodeList] = NodeRow("24.99.1"),
            [NodeSums("24.99.1")] = $"{A}  node-v24.99.1-win-x64.zip",
        }, store).CheckAsync();

        var catalog = Shipped();
        var documents = new Documents();
        var restarted = Over(catalog, documents, store);
        await restarted.LoadAsync();

        Assert.Contains("24.99.1", Versions(catalog, "node"));
        Assert.Equal(A, restarted.Integrity("node/24.99.1")!.Hash);
        Assert.NotNull(restarted.LastChecked);
        Assert.Empty(documents.Asked);
    }

    [Theory]
    [InlineData("https://evil.example/node.zip")]
    [InlineData("http://nodejs.org/dist/node.zip")]
    public async Task A_kept_version_that_names_another_server_is_dropped(string source)
    {
        var catalog = Shipped();
        var store = new Store
        {
            Kept = new StoredReleases(DateTimeOffset.UnixEpoch,
            [
                new ProviderRelease
                {
                    PackageId = Id("node"),
                    Version = "24.99.1",
                    Source = source,
                    Alternatives = ["https://nodejs.org/x.zip"],
                    Hash = A,
                },
            ]),
        };

        var releases = Over(catalog, new Documents(), store);
        await releases.LoadAsync();

        Assert.DoesNotContain("24.99.1", Versions(catalog, "node"));
        Assert.Null(releases.Integrity("node/24.99.1"));
    }

    [Fact]
    public void Every_shipped_package_says_where_its_new_versions_are_found()
    {
        // One archive holds the files for several lines of PHP, and the next one can leave a line out. What it holds is known
        // when it is shipped, and not from the list of its provider (CR-107).
        string[] shippedOnly = ["php-pdo-sqlsrv", "php-sqlsrv"];

        Assert.All(Shipped().Shipped.Declarations, declaration => Assert.Equal(shippedOnly.Contains(declaration.Id.Value), declaration.Updates is null));
    }

    [Theory]
    [InlineData("\"lists\": [\"http://vendor.example/list\"]", "\"lists\": [\"https://vendor.example/list\"]")]
    [InlineData("\"source\": \"https://{version}/x.zip\"", "\"source\": \"https://vendor.example/{version}.zip\"")]
    [InlineData("\"pattern\": \"(?<version>1)\"", "\"pattern\": \"(?<version>1)(?<sha256>2)\"")]
    [InlineData("\"line\": 0", "\"line\": 1")]
    public void A_list_that_cannot_be_followed_safely_refuses_the_declaration(string wrong, string right)
    {
        const string updates =
            "\"lists\": [\"https://vendor.example/list\"], \"pattern\": \"(?<version>1)(?<sha256>2)\", " +
            "\"line\": 1, \"source\": \"https://vendor.example/{version}.zip\"";

        string Declaration(string feed) => $$"""
            {
              "id": "sample", "name": "Sample", "type": "Runtime", "revision": "1",
              "versions": [{ "version": "1.0", "source": "https://vendor.example/1.0.zip", "reference": "sample/1.0" }],
              "updates": { {{feed}} },
              "operations": { "install": [{ "kind": "extractArchive", "strip": 0 }] }
            }
            """;

        Assert.Contains(right, updates, StringComparison.Ordinal);
        Assert.True(DeclarationParser.Parse(Declaration(updates), "test").IsSuccess);

        var refused = DeclarationParser.Parse(
            Declaration(updates.Replace(right, wrong, StringComparison.Ordinal)), "test");

        Assert.Contains(refused.Problems, problem => problem.Code == ProblemCodes.DeclarationUpdatesInvalid);
    }

    [Fact]
    public async Task A_database_page_and_a_database_are_updated_from_their_providers_too()
    {
        var releases = Over(Shipped(), new Documents
        {
            ["https://www.enterprisedb.com/download-postgresql-binaries"] =
                "href=\"https://get.enterprisedb.com/postgresql/postgresql-18.99-3-windows-x64-binaries.zip.sha256\"",
            ["https://get.enterprisedb.com/postgresql/postgresql-18.99-3-windows-x64-binaries.zip.sha256"] =
                $"{A}  postgresql-18.99-3-windows-x64-binaries.zip",
            ["https://www.phpmyadmin.net/home_page/version.json"] = "{ \"version\": \"5.99.0\" }",
            ["https://files.phpmyadmin.net/phpMyAdmin/5.99.0/phpMyAdmin-5.99.0-all-languages.zip.sha256"] =
                $"{B}  phpMyAdmin-5.99.0-all-languages.zip",
            ["https://api.github.com/repos/vrana/adminer/releases?per_page=5"] =
                $"{{\"name\":\"adminer-6.99.0.php\",\"digest\":\"sha256:{A}\"}}",

            // The file has no version in its name, so it comes from the address after the digest.
            ["https://api.github.com/repos/axllent/mailpit/releases?per_page=5"] =
                $"{{\"name\":\"mailpit-windows-amd64.zip\",\"digest\":\"sha256:{B}\",\"browser_download_url\":\"https://github.com/axllent/mailpit/releases/download/v1.99.0/mailpit-windows-amd64.zip\"}}",
            ["https://api.github.com/repos/meilisearch/meilisearch/releases?per_page=5"] =
                $"{{\"name\":\"meilisearch-enterprise-windows-amd64.exe\",\"digest\":\"sha256:{A}\",\"browser_download_url\":\"https://github.com/meilisearch/meilisearch/releases/download/v1.99.0/meilisearch-enterprise-windows-amd64.exe\"}}" +
                $"{{\"name\":\"meilisearch-windows-amd64.exe\",\"digest\":\"sha256:{B}\",\"browser_download_url\":\"https://github.com/meilisearch/meilisearch/releases/download/v1.99.0/meilisearch-windows-amd64.exe\"}}",
            ["https://api.github.com/repos/rustfs/rustfs/releases?per_page=5"] =
                $"{{\"name\":\"rustfs-windows-x86_64-v2.0.0-preview.1.zip\",\"digest\":\"sha256:{A}\",\"browser_download_url\":\"https://github.com/rustfs/rustfs/releases/download/2.0.0-preview.1/rustfs-windows-x86_64-v2.0.0-preview.1.zip\"}}" +
                $"{{\"name\":\"rustfs-windows-x86_64-latest.zip\",\"digest\":\"sha256:{A}\",\"browser_download_url\":\"https://github.com/rustfs/rustfs/releases/download/1.99.0/rustfs-windows-x86_64-latest.zip\"}}" +
                $"{{\"name\":\"rustfs-windows-x86_64-v1.99.0.zip\",\"digest\":\"sha256:{B}\",\"browser_download_url\":\"https://github.com/rustfs/rustfs/releases/download/1.99.0/rustfs-windows-x86_64-v1.99.0.zip\"}}",
            ["https://api.github.com/repos/wp-cli/wp-cli/releases?per_page=5"] =
                $"{{\"name\":\"wp-cli-3.99.0.phar\",\"digest\":\"sha256:{A}\",\"browser_download_url\":\"https://github.com/wp-cli/wp-cli/releases/download/v3.99.0/wp-cli-3.99.0.phar\"}}",
            ["https://downloads.mongodb.org/current.json"] =
                $"{{\"sha1\": \"x\", \"sha256\": \"{A}\", \"url\": \"https://fastdl.mongodb.org/windows/mongodb-windows-x86_64-8.0.99.zip\"}}" +
                $"{{\"sha256\": \"{A}\", \"url\": \"https://fastdl.mongodb.org/windows/mongodb-windows-x86_64-8.2.99.zip\"}}",

            // A digest of the longer kind.
            ["https://builds.dotnet.microsoft.com/dotnet/release-metadata/10.0/releases.json"] =
                $"{{\"url\": \"https://builds.dotnet.microsoft.com/dotnet/Runtime/10.0.99/dotnet-runtime-10.0.99-win-x64.zip\", \"hash\": \"{A}{B}\"}}",
            ["https://api.github.com/repos/phpredis/phpredis/releases?per_page=5"] =
                $"{{\"name\":\"php_redis-7.0.0RC1-8.5-nts-vs17-x86_64.zip\",\"digest\":\"sha256:{A}\"}}{{\"name\":\"php_redis-6.99.0-8.5-nts-vs17-x86_64.zip\",\"digest\":\"sha256:{B}\"}}",
        });

        await releases.CheckAsync();

        Assert.Equal(A, releases.Integrity("postgresql/18.99")!.Hash);
        Assert.Equal(B, releases.Integrity("phpmyadmin/5.99.0")!.Hash);
        Assert.Equal(A, releases.Integrity("adminer/6.99.0")!.Hash);
        Assert.Equal(B, releases.Integrity("mailpit/1.99.0")!.Hash);
        Assert.Equal(B, releases.Integrity("meilisearch/1.99.0")!.Hash);
        Assert.Equal(B, releases.Integrity("rustfs/1.99.0")!.Hash);
        Assert.Null(releases.Integrity("rustfs/2.0.0"));
        Assert.Equal(A, releases.Integrity("wp-cli/3.99.0")!.Hash);
        Assert.Equal(A, releases.Integrity("mongodb/8.0.99")!.Hash);
        Assert.Equal(A + B, releases.Integrity("dotnet/10.0.99")!.Hash);
        Assert.Equal(B, releases.Integrity("phpredis/8.5.6.99.0")!.Hash);

        // Releases between the yearly ones are supported for a few months only, and are not offered.
        Assert.Null(releases.Integrity("mongodb/8.2.99"));
        Assert.Null(releases.Integrity("phpredis/8.5.7.0.0"));
    }
}
