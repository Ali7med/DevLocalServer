using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Results;
using DevServer.Packages.Declarations;
using Xunit;

namespace DevServer.Tests.Packages;

/// <summary>What a declaration says about its values (`17` §3.18).</summary>
public sealed class ValueDeclarationTests
{
    private static PackageId Id(string value) => PackageId.TryCreate(value, out var id) ? id.Value : default;

    private static OperationResult<PackageDeclaration> Parse(string? values) => DeclarationParser.Parse(Text(values), "sample.json");

    private static string Text(string? values) =>
        $$"""
        {
          "id": "sample", "name": "Sample", "type": "DevelopmentTool", "revision": "1",
          "versions": [{ "version": "1.0", "source": "sample.zip", "reference": "sample/1.0" }],
          "discovery": { "path": ["sample.exe"] },
          {{(values is null ? string.Empty : $"\"values\": {values},")}}
          "operations": {
            "install": [
              { "kind": "extractArchive" },
              { "kind": "defineService", "executable": "sample.exe",
                "arguments": ["{port}", "{mailPort}", "{filesPort}", "{key}", "{documentRoot}", "{runtimeAddress}", "{extensions}"] }
            ]
          }
        }
        """;

    private static DeclaredValueSource Source(string? values)
    {
        var provider = new PackageCatalogProvider();
        provider.Set(PackageCatalog.Load(new Dictionary<string, string> { ["sample.json"] = Text(values) }));

        return new DeclaredValueSource(provider);
    }

    [Fact]
    public void What_a_declaration_says_counts_and_not_the_name()
    {
        var source = Source("""{ "key": { "kind": "port", "place": "admin" }, "filesPort": { "kind": "text" } }""");

        Assert.Equal(new DeclaredSetting(DeclaredValueKind.Port, "admin"), source.Setting(Id("sample"), "key"));
        Assert.Equal(new DeclaredSetting(DeclaredValueKind.Text), source.Setting(Id("sample"), "filesPort"));

        // The form reads it with the values an operation needs.
        var needed = source.Required(Id("sample"), PackageOperation.Install).Value!.Values;
        Assert.Equal(new DeclaredSetting(DeclaredValueKind.Port, "admin"), needed.Single(value => value.Name == "key").Setting);
    }

    [Theory]
    [InlineData("port", DeclaredValueKind.Port)]
    [InlineData("mailPort", DeclaredValueKind.Port)]
    [InlineData("filesPort", DeclaredValueKind.Port)]
    [InlineData("documentRoot", DeclaredValueKind.Folder)]
    [InlineData("runtimeAddress", DeclaredValueKind.Address)]
    [InlineData("extensions", DeclaredValueKind.Modules)]
    [InlineData("key", DeclaredValueKind.Text)]
    public void A_value_nothing_is_said_about_is_what_its_name_always_meant(string name, DeclaredValueKind kind)
    {
        Assert.Equal(new DeclaredSetting(kind), Source(null).Setting(Id("sample"), name));

        // Also for an installation whose declaration is no longer shipped.
        Assert.Equal(new DeclaredSetting(kind), Source(null).Setting(Id("gone"), name));
    }

    [Theory]
    [InlineData("""{ "port": { "kind": "prot" } }""")]                          // no such kind
    [InlineData("""{ "port": { "kind": 1 } }""")]
    [InlineData("""{ "port": "port" }""")]
    [InlineData("""["port"]""")]
    [InlineData("""{ "adminPort": { "kind": "port" } }""")]                     // no such value
    [InlineData("""{ "version": { "kind": "text" } }""")]                       // the operation's own
    [InlineData("""{ "documentRoot": { "kind": "folder", "place": "files" } }""")]
    [InlineData("""{ "mailPort": { "kind": "port", "place": "" } }""")]
    [InlineData("""{ "mailPort": { "kind": "port", "place": "Mail box" } }""")]
    [InlineData("""{ "extensions": { "kind": "modules" } }""")]                 // no modules to switch
    public void What_cannot_be_meant_is_refused(string values)
    {
        var parsed = Parse(values);

        Assert.False(parsed.IsSuccess);
        Assert.Equal(ProblemCodes.DeclarationValueInvalid, Assert.Single(parsed.Problems).Code);
    }

    [Fact]
    public void A_kind_that_is_not_said_beside_a_place_is_told_by_the_name() =>
        Assert.Equal(
            new DeclaredSetting(DeclaredValueKind.Port, "mail"),
            Source("""{ "mailPort": { "place": "mail" } }""").Setting(Id("sample"), "mailPort"));
}
