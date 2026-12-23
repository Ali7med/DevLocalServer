using DevServer.Core.Abstractions;
using DevServer.Core.Results;
using DevServer.Packages.Declarations;
using Xunit;

namespace DevServer.Tests.Packages;

/// <summary>
/// The projection that keeps the Core out of the declaration format
/// (00-ARCHITECTURE_RULES.md Rule 3, 14-SOLUTION_ARCHITECTURE.md §5.6).
/// </summary>
/// <remarks>
/// <para>
/// Every declaration here is a document written in the test, never a file read from the
/// shipped catalog. A test bound to shipped content fails the day a real version is added,
/// and the version that gets removed to make it pass again is the shipped one.
/// </para>
/// <para>
/// The assertions are about what the index does <em>not</em> carry as much as what it
/// does. A summary that grew a sentence would still satisfy every ordering test in this
/// file, and the catalog would be in one language from then on.
/// </para>
/// </remarks>
public sealed class CatalogIndexTests
{
    [Fact]
    public async Task Versions_come_out_newest_first()
    {
        // The ordering string comparison gets wrong: "8.3.14" sorts before "8.3.9" as text
        // and after it as a version. Whatever reads the head of this list as "the latest
        // version" would otherwise offer the user 8.3.9 and call it an update.
        var index = IndexOver(Declaration("alpha", "8.3.9", "11.4.4", "8.2.0", "8.3.14"));

        var result = await index.ReadAsync();

        Assert.True(result.IsSuccess);

        var summary = Assert.Single(result.Value!);

        Assert.Equal(
            new[] { "11.4.4", "8.3.14", "8.3.9", "8.2.0" },
            summary.Versions.Select(version => version.Version));
    }

    [Fact]
    public async Task A_version_that_cannot_be_ordered_never_reaches_the_head_of_the_list()
    {
        // "latest" is text, not a version, so nothing can say where it belongs. Sorted
        // anywhere but last it could be read as the newest version there is — and "latest"
        // would then mean "the one whose text nobody could interpret".
        var index = IndexOver(Declaration("alpha", "1.0", "nightly", "2.0"));

        var result = await index.ReadAsync();

        var summary = Assert.Single(result.Value!);

        Assert.Equal(
            new[] { "2.0", "1.0", "nightly" },
            summary.Versions.Select(version => version.Version));
    }

    [Fact]
    public async Task An_invalid_declaration_is_absent_while_the_valid_ones_remain()
    {
        // CR-10, both halves. One broken declaration must not deny the user the other
        // Packages — and it must not be offered either, because an entry in the index is
        // something the user can select, and selecting one that failed validation is an
        // operation that fails after the environment has been touched.
        var index = IndexOver(
            Declaration("alpha", "1.0"),
            WithoutName("broken"),
            Declaration("zeta", "2.0"));

        var result = await index.ReadAsync();

        // Still a success: the rest of the catalog is usable.
        Assert.True(result.IsSuccess);

        Assert.Equal(
            new[] { "alpha", "zeta" },
            result.Value!.Select(summary => summary.PackageId.Value));

        // Reported rather than swallowed. A Package the user expects to see and cannot is
        // a question they will ask, and the answer should already be on screen.
        Assert.Contains(result.Problems, problem => problem.Code == ProblemCodes.DeclarationNameMissing);
    }

    [Fact]
    public async Task The_index_carries_no_display_sentence()
    {
        // §17.3 rule 5. Everything a summary holds is identity, the name the declaration
        // itself gives, or a stable code. A description resolved to text here would decide
        // the catalog's language in the layer that has no business knowing there is one,
        // and CR-7 would be unsatisfiable for as long as it stayed.
        var index = IndexOver(Declaration("alpha", "1.0"));

        var result = await index.ReadAsync();
        var summary = Assert.Single(result.Value!);

        Assert.Equal("package.alpha.description", summary.DescriptionCode);

        // The property set is asserted, not merely the values: a sentence added to the
        // summary later would pass every other test in this file.
        Assert.Equal(
            new[] { "DescriptionCode", "Name", "OnlyWhereUsed", "PackageId", "ReleaseLine", "Revision", "Type", "UpdateLine", "VersionFiles", "Versions" },
            PropertyNamesOf<PackageSummary>());

        Assert.Equal(
            new[] { "Ended", "IntegrityReference", "Location", "Version" },
            PropertyNamesOf<PackageVersionSummary>());
    }

    [Fact]
    public async Task Nothing_is_projected_once_the_read_is_cancelled()
    {
        var index = IndexOver(Declaration("alpha", "1.0"));

        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        var result = await index.ReadAsync(cancellation.Token);

        Assert.True(result.IsCancelled);
        Assert.Null(result.Value);
    }

    /// <summary>An index over a catalog loaded from the given documents.</summary>
    /// <remarks>
    /// Goes through the provider because that is how the application composes it: the
    /// container is built at §14.2 stage 6 and the catalog is read at stage 10, so the
    /// index takes the holder rather than the catalog.
    /// </remarks>
    private static IPackageIndexSource IndexOver(params string[] documents)
    {
        var provider = new PackageCatalogProvider();

        provider.Set(PackageCatalog.Load(
            documents.Select((content, position) =>
                KeyValuePair.Create($"declaration-{position}.json", content))));

        return new CatalogIndexSource(provider);
    }

    /// <summary>The public property names of a type, in ordinal order.</summary>
    private static string[] PropertyNamesOf<T>() =>
        [.. typeof(T).GetProperties().Select(property => property.Name).OrderBy(name => name, StringComparer.Ordinal)];

    /// <summary>A declaration that validates, offering the versions given.</summary>
    /// <remarks>
    /// Minimal on purpose: only what 17-PACKAGE_DECLARATION.md §3.5 requires, so a test
    /// that fails is failing about the projection rather than about a field somebody added
    /// to the fixture.
    /// </remarks>
    private static string Declaration(string id, params string[] versions)
    {
        var declared = string.Join(",\n    ", versions.Select(version =>
            $$"""
            { "version": "{{version}}", "source": "https://dist.example.test/{{id}}-{{version}}.zip", "reference": "{{id}}/{{version}}" }
            """));

        return $$"""
        {
          "id": "{{id}}",
          "name": "The {{id}} package",
          "type": "CommandLineTool",
          "descriptionCode": "package.{{id}}.description",
          "revision": "3",
          "versions": [
            {{declared}}
          ],
          "operations": { "install": [ { "kind": "extractArchive", "strip": 1 } ] }
        }
        """;
    }

    /// <summary>A declaration that fails validation, for want of a name to show.</summary>
    /// <remarks>
    /// The name is what is missing because it is the least dramatic failure available: a
    /// declaration rejected for a path that escapes its root would prove the same thing
    /// about the index while inviting the reader to think the index does the checking.
    /// </remarks>
    private static string WithoutName(string id) =>
        $$"""
        {
          "id": "{{id}}",
          "type": "CommandLineTool",
          "revision": "1",
          "versions": [
            { "version": "1.0", "source": "https://dist.example.test/{{id}}-1.0.zip", "reference": "{{id}}/1.0" }
          ],
          "operations": { "install": [ { "kind": "extractArchive", "strip": 0 } ] }
        }
        """;
}
