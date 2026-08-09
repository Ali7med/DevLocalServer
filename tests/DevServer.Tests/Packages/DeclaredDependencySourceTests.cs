using DevServer.Core.Domain;
using DevServer.Core.Results;
using DevServer.Packages.Declarations;
using Xunit;

namespace DevServer.Tests.Packages;

/// <summary>
/// Verifies <see cref="DeclaredDependencySource"/> against the declarations this build
/// actually ships (T-210, `13` slice 2.10) — the same discipline
/// <see cref="OperationPlanningTests"/> applies to planning: driven from the real catalog
/// rather than a hand-built sample, so a shape the source cannot project is caught here
/// instead of at the one Package whose declaration happens to use it.
/// </summary>
public sealed class DeclaredDependencySourceTests
{
    private static string ContentDirectory => Path.Combine(AppContext.BaseDirectory, "Content");

    private static DeclaredDependencySource Shipped()
    {
        var directory = Path.Combine(ContentDirectory, "Declarations");

        Assert.True(
            Directory.Exists(directory),
            $"Shipped declarations were not copied to the output at {directory}.");

        var catalog = PackageCatalog.Load(
            Directory.EnumerateFiles(directory, "*.json")
                .ToDictionary(file => Path.GetFileName(file) ?? file, File.ReadAllText, StringComparer.Ordinal));

        var provider = new PackageCatalogProvider();
        provider.Set(catalog);

        return new DeclaredDependencySource(provider);
    }

    private static PackageId Id(string value)
    {
        Assert.True(PackageId.TryCreate(value, out var id));
        return id.Value;
    }

    [Fact]
    public void Apache_declares_it_requires_php()
    {
        var declared = Shipped().Own(Id("apache"));

        Assert.True(declared.IsSuccess);
        var dependencies = declared.Value!;
        var requirement = Assert.Single(dependencies.Requires);

        Assert.Equal("php", requirement.PackageId.Value);

        // The shipped declaration names no range (`dependsOn: [{ "id": "php" }]`) — any
        // installed version satisfies it, which is a real shape T-210's check must accept
        // rather than a gap this test papers over.
        Assert.Null(requirement.Minimum);
        Assert.Null(requirement.Maximum);
        Assert.Empty(dependencies.ConflictsWith);
    }

    [Fact]
    public void A_package_with_no_dependsOn_declares_nothing_required()
    {
        var declared = Shipped().Own(Id("php"));

        Assert.True(declared.IsSuccess);
        var dependencies = declared.Value!;
        Assert.Empty(dependencies.Requires);
        Assert.Empty(dependencies.ConflictsWith);
    }

    [Fact]
    public void An_unknown_package_is_refused_rather_than_answered_as_dependency_free()
    {
        var declared = Shipped().Own(Id("not-a-real-package"));

        Assert.Null(declared.Value);
        Assert.Contains(declared.Problems, problem => problem.Code == ProblemCodes.PackageNotInCatalog);
    }
}
