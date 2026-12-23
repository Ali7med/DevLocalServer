using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Results;
using DevServer.Infrastructure.Packages;
using DevServer.Packages.Declarations;
using DevServer.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DevServer.Tests.Packages;

/// <summary>
/// The parts of a Package that are turned on one by one, from the declaration to the settings file
/// (CR-62), against the declarations this build ships.
/// </summary>
public sealed class ModuleTests : IDisposable
{
    private const string Page = """
        <a title="SHA256:&nbsp;1111111111111111111111111111111111111111111111111111111111111111" href='/files/php_xdebug-3.9.0-8.5-nts-vs17-x86_64.dll'>x</a>
        <a title="SHA256:&nbsp;2222222222222222222222222222222222222222222222222222222222222222" href='/files/php_xdebug-3.9.0-8.5-ts-vs17-x86_64.dll'>x</a>
        <a title="SHA256:&nbsp;3333333333333333333333333333333333333333333333333333333333333333" href='/files/php_xdebug-4.0.0beta1-8.5-nts-vs17-x86_64.dll'>x</a>
        <a title="SHA256:&nbsp;4444444444444444444444444444444444444444444444444444444444444444" href='/files/php_xdebug-3.9.0-8.6-nts-vs18-x86_64.dll'>x</a>
        <a title="SHA256:&nbsp;5555555555555555555555555555555555555555555555555555555555555555" href='/files/php_xdebug-3.9.0-7.3-nts-vc15-x86_64.dll'>x</a>
        """;

    private readonly TemporaryDirectory _directory = new();

    public void Dispose() => _directory.Dispose();

    private static PackageId Id(string value)
    {
        Assert.True(PackageId.TryCreate(value, out var id));
        return id.Value;
    }

    private static PackageCatalogProvider Shipped()
    {
        var provider = new PackageCatalogProvider();

        provider.Set(PackageCatalog.Load(Directory
            .EnumerateFiles(Path.Combine(AppContext.BaseDirectory, "Content", "Declarations"), "*.json")
            .Select(file => KeyValuePair.Create(file, File.ReadAllText(file)))));

        return provider;
    }

    private static DeclaredOperationPlanner Planner(PackageCatalogProvider catalog) => new(catalog, new DeclaredValueSource(catalog));

    private InstallationRecord Php(string version) => new()
    {
        PackageId = Id("php"),
        Version = version,
        InstallRoot = Path.Combine(_directory.Path, version),
        DeclarationRevision = "1",
        InstalledAt = DateTimeOffset.UnixEpoch,
        CreatedPaths = [],
    };

    private static PackageDeclaration Declared(PackageCatalogProvider catalog, string id) => catalog.Current.Find(Id(id)).Value!;

    /// <summary>What the switch would download for this version of PHP.</summary>
    private IReadOnlyList<PlannedAddition> For(PackageCatalogProvider catalog, string version, string name = "xdebug") =>
        Planner(catalog).PlanRepair(new RepairPlanRequest
        {
            InstallationRecord = Php(version),
            SettingsOnly = true,
            ModulesToFetch = [name],
        }).Value!.Plan!.Additions;

    private static async Task<ProviderReleases> CheckedAsync(PackageCatalogProvider catalog)
    {
        var releases = new ProviderReleases(
            catalog, new OnePage(), new Nowhere(), new FakeInstalledPackageStore(), new TestClock(),
            NullLogger<ProviderReleases>.Instance);

        await releases.CheckAsync();
        return releases;
    }

    // ---- the catalog ----

    [Fact]
    public async Task What_is_part_of_another_package_is_in_the_catalog_and_never_in_the_list()
    {
        var catalog = Shipped();

        Assert.Equal(Id("php"), Declared(catalog, "xdebug").PartOf);

        var listed = await new CatalogIndexSource(catalog).ReadAsync();

        Assert.DoesNotContain(listed.Value!, package => package.PackageId == Id("xdebug"));
        Assert.Contains(listed.Value!, package => package.PackageId == Id("php"));
    }

    [Fact]
    public void Every_php_that_is_shipped_has_its_own_xdebug()
    {
        var catalog = Shipped();
        var php = Declared(catalog, "php");

        foreach (var version in php.Versions)
        {
            var addition = Assert.Single(For(catalog, version.Version));
            var line = PackageVersion.LineOf(version.Version, 2);

            Assert.Equal("xdebug", addition.Name);
            Assert.Contains($"-{line}-", addition.Artifact.Location, StringComparison.Ordinal);
            Assert.Contains("-nts-", addition.Artifact.Location, StringComparison.Ordinal);

            // Built with the same compiler: another one does not load.
            var compiler = System.Text.RegularExpressions.Regex.Match(version.Source, @"-v[cs]\d+-").Value;
            Assert.Contains(compiler, addition.Artifact.Location, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("redis")]
    [InlineData("mongodb")]
    public void Every_php_that_is_shipped_has_the_drivers_of_the_other_data_servers(string name)
    {
        var catalog = Shipped();

        foreach (var version in Declared(catalog, "php").Versions)
        {
            // Not made for every PHP that is no longer mended. The switch is then not there.
            if (version.Ended && !For(catalog, version.Version, name).Any())
            {
                continue;
            }

            var addition = Assert.Single(For(catalog, version.Version, name));

            // An archive with the library under a name that changes with every version.
            Assert.EndsWith(".zip", addition.Artifact.Location, StringComparison.Ordinal);
            Assert.Equal($"php_{name}-*.dll", addition.Entry);
            Assert.Equal($"ext/php_{name}.dll", addition.Target);
            Assert.Contains($"-{PackageVersion.LineOf(version.Version, 2)}-nts-", addition.Artifact.Location, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task A_php_that_is_no_longer_mended_says_so_and_none_of_them_is_offered_first()
    {
        var listed = await new CatalogIndexSource(Shipped()).ReadAsync();
        var versions = listed.Value!.Single(package => package.PackageId == Id("php")).Versions;

        Assert.Equal(["8.1.34", "8.0.30", "7.4.33"], versions.Where(version => version.Ended).Select(version => version.Version));
        Assert.False(versions[0].Ended);
    }

    [Fact]
    public void A_debugger_is_the_developers_choice_and_a_driver_is_the_projects()
    {
        var modules = new DeclaredModuleSource(Shipped()).Modules(Php("8.5.9"))!;

        Assert.Equal(["xdebug"], modules.Additions.Where(addition => addition.IsPersonal).Select(addition => addition.Name));
        Assert.Contains(modules.Additions, addition => addition.Name == "redis");
    }

    [Fact]
    public async Task The_providers_page_gives_the_newest_finished_version_of_each_line()
    {
        var catalog = Shipped();
        var before = Declared(catalog, "xdebug").Versions.Count;

        var releases = await CheckedAsync(catalog);

        // Not the beta, not the build for another kind of PHP, and nothing for a PHP this never had.
        Assert.Equal(
            ["8.6.3.9.0", "8.5.3.9.0"], Declared(catalog, "xdebug").Versions.Skip(before).Select(version => version.Version));
        Assert.Equal(new string('1', 64), releases.Integrity("xdebug/8.5.3.9.0")!.Hash);
    }

    [Theory]
    [InlineData("8.5.9", "3.9.0", "https://xdebug.org/files/php_xdebug-3.9.0-8.5-nts-vs17-x86_64.dll")]
    [InlineData("8.6.1", "3.9.0", "https://xdebug.org/files/php_xdebug-3.9.0-8.6-nts-vs18-x86_64.dll")]
    [InlineData("8.4.24", "3.5.3", "https://xdebug.org/files/php_xdebug-3.5.3-8.4-nts-vs17-x86_64.dll")]
    public async Task A_version_its_provider_published_later_is_used(string php, string expected, string address)
    {
        var catalog = Shipped();

        await CheckedAsync(catalog);

        var addition = Assert.Single(For(catalog, php));

        Assert.Equal(expected, addition.ShownVersion);
        Assert.Equal(address, addition.Artifact.Location);
    }

    [Theory]
    [InlineData("\"core\": [\"opcache\"", "\"core\": [\"op\\ncache\"")]
    [InlineData("\"setting\": \"extension\"", "\"setting\": \"extension = x\"")]
    [InlineData("\"folder\": \"ext\"", "\"folder\": \"../ext\"")]
    [InlineData("\"folder\": \"ext\"", "\"folder\": \"C:/ext\"")]
    [InlineData("\"suffix\": \".dll\"", "\"suffix\": \"\"")]
    [InlineData("\"value\": \"extensions\"", "\"value\": \"anything\"")]
    [InlineData("\"lines\": \"extensionLines\"", "\"lines\": \"elsewhere\"")]
    public void A_description_that_could_write_something_else_is_refused(string from, string to)
    {
        var shipped = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Content", "Declarations", "php.json"));
        Assert.Contains(from, shipped, StringComparison.Ordinal);
        Assert.True(DeclarationParser.Parse(shipped, "php").IsSuccess);

        Assert.False(DeclarationParser.Parse(shipped.Replace(from, to, StringComparison.Ordinal), "php").IsSuccess);
    }

    // ---- planning ----

    [Fact]
    public void A_settings_change_downloads_only_what_it_is_asked_to()
    {
        var catalog = Shipped();

        OperationResult<Core.Modules.PackageManager.RepairRequest> Plan(params string[] fetch) =>
            Planner(catalog).PlanRepair(new RepairPlanRequest
            {
                InstallationRecord = Php("8.5.9"),
                SuppliedValues = new Dictionary<string, string> { ["extensions"] = "curl,xdebug" },
                SettingsOnly = true,
                ModulesToFetch = fetch,
            });

        // On, and there already: no internet is needed to change a port.
        Assert.Empty(Plan().Value!.Plan!.Additions);
        Assert.Null(Plan("xdebug").Value!.Artifact);

        var plan = Plan("xdebug").Value!.Plan!;

        Assert.Equal("ext/php_xdebug.dll", Assert.Single(plan.Additions).Target);
        Assert.Equal("placeArtifact", plan.Steps[0].Kind);
    }

    [Theory]
    [InlineData("curl", 0)]
    [InlineData("curl,xdebug", 1)]
    public void An_installation_that_has_it_on_brings_it_before_the_settings_are_written(string on, int count)
    {
        var catalog = Shipped();
        var planned = Planner(catalog).PlanInstall(new InstallPlanRequest
        {
            PackageId = Id("php"),
            Version = "8.5.9",
            PackagesRoot = "packages",
            SuppliedValues = new Dictionary<string, string> { ["extensions"] = on },
        }).Value!;

        Assert.Equal(count, planned.Plan.Additions.Count);

        var resolved = new DeclaredStepPlanResolver(catalog, TestAppPaths.At(@"C:\DevServer")).Resolve(planned.Plan, new StepResolutionRequest
        {
            VersionedRoot = @"C:\php",
            ArtifactPath = @"C:\cache\php.zip",
            AdditionPaths = planned.Plan.Additions.ToDictionary(
                addition => addition.Artifact.IntegrityReference, _ => @"C:\cache\xdebug.dll"),
        });

        Assert.True(resolved.IsSuccess);

        // The pipeline refuses an operation whose steps are not the ones that were approved.
        Assert.Equal(planned.Plan.Steps.Select(step => step.Label), resolved.Value!.Select(step => step.Label));

        var kinds = resolved.Value!.Select(step => step.Kind).ToList();
        Assert.Equal("extractArchive", kinds[0]);

        if (count > 0)
        {
            Assert.Equal("placeArtifact", kinds[1]);
            Assert.Equal(@"C:\cache\xdebug.dll", resolved.Value![1].Parameters["artifact"]);
            Assert.True(kinds.IndexOf("placeArtifact") < kinds.IndexOf("renderTemplate"));
        }
    }

    [Fact]
    public void A_version_nothing_is_made_for_yet_is_installed_without_it()
    {
        var catalog = Shipped();

        Assert.Empty(For(catalog, "8.9.0"));

        var modules = new DeclaredModuleSource(catalog).Modules(Php("8.9.0"))!;

        // Still named, so that the switch can say why it is grey.
        Assert.All(modules.Additions, addition => Assert.Null(addition.Version));
    }

    // ---- the settings file ----

    private async Task<string> Render(string on, string template = "a\n{lines}\nb\n", string? existing = null)
    {
        var root = Path.Combine(_directory.Path, "1.0");
        var folder = Path.Combine(root, "ext");
        Directory.CreateDirectory(folder);

        foreach (var name in new[] { "curl", "gd", "opcache" })
        {
            await File.WriteAllTextAsync(Path.Combine(folder, $"php_{name}.dll"), "");
        }

        var target = Path.Combine(root, "tool.ini");

        if (existing is not null)
        {
            await File.WriteAllTextAsync(target, existing);
        }

        var result = await new StepExecutor(new ShippedTemplates(("any", template)), NullLogger<StepExecutor>.Instance).ExecuteAsync(new ResolvedStep
        {
            Kind = "renderTemplate",
            Label = "1:renderTemplate",
            Parameters = new Dictionary<string, string>
            {
                ["root"] = root,
                ["template"] = "any",
                ["target"] = target,
                ["values.lines"] = on,
                ["modules.lines"] = "lines",
                ["modules.folder"] = folder,
                ["modules.prefix"] = "php_",
                ["modules.suffix"] = ".dll",
                ["modules.setting"] = "extension",
                ["modules.core"] = "opcache",
                ["modules.coreSetting"] = "zend_extension",
            },
        });

        Assert.True(result.IsSuccess);
        return await File.ReadAllTextAsync(target);
    }

    [Theory]
    [InlineData("curl,opcache", "extension=curl\nzend_extension=opcache")]
    [InlineData("gd, curl", "extension=gd\nextension=curl")]
    [InlineData("none", "")]

    // Not there: a line for it would make every start complain.
    [InlineData("curl,xdebug", "extension=curl")]

    // A value is not a way to write another line.
    [InlineData("curl,gd\nauto_prepend_file=x", "extension=curl")]
    [InlineData("../gd,curl", "extension=curl")]
    public async Task Each_one_that_is_on_and_there_gets_its_line(string on, string lines) =>
        Assert.Equal($"a\n{lines}\nb\n", await Render(on));

    [Theory]
    [InlineData("extension=gd")]
    [InlineData("extension = php_gd.dll ; pictures")]
    [InlineData("extension=\"C:/php/ext/php_gd.dll\"")]
    public async Task One_the_user_turned_on_themselves_is_not_turned_on_twice(string theirs)
    {
        const string Divider = "; DevServer keeps everything below this line\n";

        var written = await Render("curl,gd", "{lines}\n" + Divider, "old\n" + Divider + theirs + "\n");

        Assert.Equal("extension=curl\n" + Divider + theirs + "\n", written);
    }

    // ---- what is there ----

    [Fact]
    public async Task The_switches_are_what_the_folder_holds_and_what_can_be_downloaded()
    {
        var php = Php("8.5.9");
        var folder = Path.Combine(php.InstallRoot, "ext");
        Directory.CreateDirectory(folder);

        foreach (var name in new[] { "php_gd.dll", "php_curl.dll", "php_oci8_19.dll", "php_redis.dll", "readme.txt" })
        {
            await File.WriteAllTextAsync(Path.Combine(folder, name), "");
        }

        await File.WriteAllTextAsync(
            Path.Combine(php.InstallRoot, "php.ini"),
            "; DevServer keeps everything below this line\nextension=redis\n;extension=gd\n");

        var read = await new InstalledModules(new DeclaredModuleSource(Shipped()), NullLogger<InstalledModules>.Instance).ReadAsync(php);

        Assert.Equal("extensions", read!.Value);
        Assert.Equal(["curl", "gd", "mongodb", "redis", "xdebug"], read.Modules.Select(module => module.Name));
        Assert.Equal(["redis"], read.Modules.Where(module => module.IsSetByUser).Select(module => module.Name));

        var xdebug = read.Modules[^1];
        Assert.False(xdebug.IsPresent);
        Assert.Equal("Xdebug", xdebug.Addition!.Title);
        Assert.NotNull(xdebug.Addition.Version);
    }

    [Fact]
    public async Task A_package_without_any_has_no_switches()
    {
        var node = Php("22.0.0") with { PackageId = Id("node") };

        Assert.Null(await new InstalledModules(
            new DeclaredModuleSource(Shipped()), NullLogger<InstalledModules>.Instance).ReadAsync(node));
    }

    private sealed class ShippedTemplates(params (string Name, string Content)[] templates) : IDeclarationSource
    {
        private readonly Dictionary<string, string> _templates =
            templates.ToDictionary(t => t.Name, t => t.Content, StringComparer.Ordinal);

        /// <inheritdoc />
        public Task<IReadOnlyDictionary<string, string>> ReadAllAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyDictionary<string, string>>(
                new Dictionary<string, string>(StringComparer.Ordinal));

        /// <inheritdoc />
        public Task<string?> ReadProjectTypesAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<string?>(null);

        public Task<string?> ReadTemplateAsync(string name, CancellationToken cancellationToken = default) =>
            Task.FromResult<string?>(_templates.TryGetValue(name, out var content) ? content : null);
    }

    private sealed class OnePage : IProviderDocumentSource
    {
        public Task<OperationResult<string>> ReadAsync(string location, CancellationToken cancellationToken = default) =>
            Task.FromResult(location == "https://xdebug.org/download"
                ? OperationResult<string>.Success(Page)
                : OperationResult<string>.Failure(Problem.Warning(ProblemCodes.RepositoryRetrievalFailed, location)));
    }

    private sealed class Nowhere : IProviderReleaseStore
    {
        public Task<StoredReleases> ReadAsync(CancellationToken cancellationToken = default) => Task.FromResult(StoredReleases.None);

        public Task WriteAsync(StoredReleases releases, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}
