using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.PackageManager;
using DevServer.Core.Results;
using DevServer.Packages.Declarations;
using DevServer.Tests.Support;
using Xunit;

namespace DevServer.Tests.Packages;

/// <summary>A key of its own for every installation (CR-84).</summary>
public sealed class SecretsTests
{
    private const string Search = "meilisearch";

    private static PackageId Id(string value) => PackageId.TryCreate(value, out var id) ? id.Value : default;

    private static PackageCatalogProvider Shipped()
    {
        var provider = new PackageCatalogProvider();
        provider.Set(PackageCatalog.Load(Directory
            .GetFiles(Path.Combine(AppContext.BaseDirectory, "Content", "Declarations"), "*.json")
            .ToDictionary(file => Path.GetFileName(file), File.ReadAllText)));
        return provider;
    }

    private static InstallRequest Plan(PackageCatalogProvider provider, params (string Name, string Value)[] supplied) =>
        new DeclaredOperationPlanner(provider, new DeclaredValueSource(provider)).PlanInstall(new InstallPlanRequest
        {
            PackageId = Id(Search),
            Version = provider.Current.Find(Id(Search)).Value!.Versions[0].Version,
            PackagesRoot = @"C:\packages",
            DataDirectory = @"C:\data",
            SuppliedValues = supplied.ToDictionary(value => value.Name, value => value.Value),
        }).Value!;

    [Fact]
    public void Every_installation_gets_another_key_and_keeps_the_one_it_has()
    {
        var provider = Shipped();
        var (first, second) = (Plan(provider), Plan(provider));

        Assert.Equal(32, first.ConfigurationDefaults["key"].Length);
        Assert.All(first.ConfigurationDefaults["key"], letter => Assert.True(char.IsAsciiLetterOrDigit(letter)));
        Assert.NotEqual(first.ConfigurationDefaults["key"], second.ConfigurationDefaults["key"]);

        Assert.Equal("the-key-it-has-already", Plan(provider, ("key", "the-key-it-has-already")).ConfigurationDefaults["key"]);
    }

    [Fact]
    public void The_server_is_started_with_the_key_that_is_kept_and_does_not_show_it()
    {
        var provider = Shipped();
        var request = Plan(provider);
        var key = request.ConfigurationDefaults["key"];
        var service = new DeclaredServiceSource(provider, TestAppPaths.At(@"C:\DevServer")).Service(
            FakeVersionManager.Record(Id(Search), request.Version) with { DataDirectory = @"C:\data" }, request.ConfigurationDefaults)!;

        Assert.Equal(key, service.Environment["MEILI_MASTER_KEY"]);

        // What a program was started with, every other program can read.
        Assert.DoesNotContain(service.Arguments, argument => argument.Contains(key, StringComparison.Ordinal));
    }

    [Fact]
    public void One_from_before_there_was_a_key_is_still_a_service()
    {
        var service = new DeclaredServiceSource(Shipped(), TestAppPaths.At(@"C:\DevServer")).Service(
            FakeVersionManager.Record(Id(Search), "1.60.2") with { DataDirectory = @"C:\data" },
            new Dictionary<string, string> { ["port"] = "7700" });

        Assert.Equal(7700, service?.ReadinessPort);
        Assert.Empty(service!.Environment["MEILI_MASTER_KEY"]);
    }

    [Theory]
    [InlineData("[\"key\"]", true)]
    [InlineData("[\"anything\"]", false)]     // nothing writes it
    [InlineData("[\"version\"]", false)]      // the operation's own
    [InlineData("[\"port\"]", false)]         // the same for everybody already
    public void A_secret_is_a_setting_and_has_no_default(string secrets, bool works)
    {
        var shipped = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Content", "Declarations", $"{Search}.json"));
        Assert.Contains("\"secrets\": [\"key\"]", shipped, StringComparison.Ordinal);

        var parsed = DeclarationParser.Parse(shipped.Replace("\"secrets\": [\"key\"]", $"\"secrets\": {secrets}", StringComparison.Ordinal), Search);

        Assert.Equal(works, parsed.IsSuccess);
        Assert.Equal(works ? 0 : 1, parsed.Problems.Count(problem => problem.Code == ProblemCodes.DeclarationDefaultNotConfigurable));
    }

    [Fact]
    public void A_new_project_is_told_the_key()
    {
        var types = DeclaredProjectTypes.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Content", "ProjectTypes.json"))).Value!;

        foreach (var settings in types.SelectMany(type => type.Settings?.With ?? []).Where(settings => settings.Packages.Contains(Id(Search))))
        {
            Assert.Equal("{key}", settings.Values["MEILISEARCH_KEY"]);
        }
    }
}
