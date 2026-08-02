using DevServer.Core.Domain;
using DevServer.Packages.Declarations;
using Xunit;

namespace DevServer.Tests.Packages;

/// <summary>
/// Verifies the catalog's loading policy, which is CR-10: an invalid declaration is
/// excluded and reported while the rest stay usable.
/// </summary>
public sealed class PackageCatalogTests
{
    private static string Valid(string id) => $$"""
        {
          "id": "{{id}}",
          "name": "Sample",
          "type": "Runtime",
          "revision": "1",
          "versions": [{ "version": "1.0.0", "source": "s.zip", "reference": "{{id}}/1.0.0" }],
          "discovery": { "path": ["sample.exe"] },
          "operations": { "install": [{ "kind": "extractArchive", "strip": 0 }] }
        }
        """;

    [Fact]
    public void One_bad_declaration_does_not_deny_the_user_the_others()
    {
        // The failure this prevents is disproportionate: a typo in one shipped file would
        // otherwise leave the application unable to manage any package at all.
        var documents = new Dictionary<string, string>
        {
            ["a.json"] = Valid("alpha"),
            ["broken.json"] = "{ not json",
            ["b.json"] = Valid("beta"),
        };

        var catalog = PackageCatalog.Load(documents);

        Assert.Equal(2, catalog.Count);
        Assert.Contains(catalog.Problems, p => p.Code == "DeclarationMalformed");
    }

    [Fact]
    public void A_duplicate_identifier_is_reported_rather_than_silently_resolved()
    {
        // Whichever loaded second would win or lose depending on enumeration order, and
        // Rule 12 permits neither.
        var documents = new Dictionary<string, string>
        {
            ["first.json"] = Valid("alpha"),
            ["second.json"] = Valid("alpha"),
        };

        var catalog = PackageCatalog.Load(documents);

        Assert.Equal(1, catalog.Count);
        Assert.Contains(catalog.Problems, p => p.Code == "DeclarationDuplicateId");
    }

    [Fact]
    public void A_missing_package_is_a_reported_outcome_not_an_exception()
    {
        var catalog = PackageCatalog.Load(new Dictionary<string, string>());

        Assert.True(PackageId.TryCreate("absent", out var id));

        var found = catalog.Find(id.Value);

        Assert.False(found.IsSuccess);
        Assert.Contains(found.Problems, p => p.Code == "PackageNotInCatalog");
    }

    [Fact]
    public void Declarations_are_returned_in_a_stable_order()
    {
        // Rule 12: the same catalog produces the same list. Dictionary enumeration order
        // is not a guarantee, and a package list that reorders itself between launches
        // reads as a defect to the user.
        var documents = new Dictionary<string, string>
        {
            ["z.json"] = Valid("zulu"),
            ["a.json"] = Valid("alpha"),
            ["m.json"] = Valid("mike"),
        };

        var catalog = PackageCatalog.Load(documents);

        Assert.Equal(
            ["alpha", "mike", "zulu"],
            catalog.Declarations.Select(d => d.Id.Value));
    }
}
