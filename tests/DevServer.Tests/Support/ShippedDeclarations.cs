using DevServer.Packages.Declarations;
using Xunit;

namespace DevServer.Tests.Support;

/// <summary>
/// The declarations as they are copied beside the executable, read once in a run. Reading and validating all of them
/// for every test took most of the time of the tests.
/// </summary>
/// <remarks>A catalog cannot be changed. A test that changes a declaration reads its own from <see cref="Documents"/>.</remarks>
internal static class ShippedDeclarations
{
    private static readonly Lazy<IReadOnlyDictionary<string, string>> Read = new(() =>
    {
        var directory = Path.Combine(AppContext.BaseDirectory, "Content", "Declarations");

        Assert.True(
            Directory.Exists(directory),
            $"Shipped declarations were not copied to the output at {directory}. " +
            "The content items in DevServer.App.csproj are what put them there.");

        return Directory.EnumerateFiles(directory, "*.json")
            .ToDictionary(file => Path.GetFileName(file), File.ReadAllText, StringComparer.Ordinal)
            .AsReadOnly();
    });

    private static readonly Lazy<PackageCatalog> Loaded = new(() => PackageCatalog.Load(Documents));

    /// <summary>Their text, by the name of the file.</summary>
    public static IReadOnlyDictionary<string, string> Documents => Read.Value;

    public static PackageCatalog Catalog => Loaded.Value;

    /// <summary>A provider of its own: a test may offer more versions through it.</summary>
    public static PackageCatalogProvider Provider()
    {
        var provider = new PackageCatalogProvider();
        provider.Set(Catalog);

        return provider;
    }
}
