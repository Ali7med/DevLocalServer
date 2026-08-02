using System.Globalization;
using DevServer.App.Resources;
using DevServer.Packages.Declarations;
using Xunit;

namespace DevServer.Tests.Presentation;

/// <summary>
/// That the catalog states why something a developer will look for is not in it, and that
/// stating it did not quietly turn it into a Package.
/// </summary>
/// <remarks>
/// <para>
/// <b>CR-33.</b> Redis is deferred pending a solution, not dropped: there is no official
/// native Windows build, and the vendor's own documentation directs Windows users to WSL2.
/// A developer who searches this application and finds nothing concludes it is unfinished;
/// one who finds a sentence has learned something true, and learned it here rather than
/// after an hour of their own searching.
/// </para>
/// <para>
/// Both halves are pinned, because each is one edit away from undoing the other. A line
/// that disappears leaves the hole CR-33 was answered to close. A line that grows into a
/// declaration offers a product this project decided it cannot honestly ship — under a name
/// that would not be the product's own.
/// </para>
/// </remarks>
public sealed class CatalogAbsenceTests
{
    private const string DeferredName = "Redis";

    [Theory]
    [InlineData("en", "Windows")]
    [InlineData("ar", "ويندوز")]
    public void The_catalog_says_why_the_deferred_item_is_absent(string language, string platform)
    {
        // Read through the same accessor the screen reads through, under the same culture
        // mechanism, so a key present in one file and missing from the other is caught —
        // a missing Arabic key falls back to English and the page looks finished.
        var previous = CultureInfo.CurrentUICulture;

        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);

            var heading = Strings.Browse_Absent_Heading;
            var line = Strings.Browse_Absent_Redis;

            // Strings.Get answers with the key itself when there is no text, so a page can
            // display a resource name and still look populated.
            Assert.NotEqual(nameof(Strings.Browse_Absent_Heading), heading);
            Assert.NotEqual(nameof(Strings.Browse_Absent_Redis), line);

            Assert.Contains(DeferredName, line, StringComparison.Ordinal);

            // The two facts that make the sentence worth reading rather than merely present:
            // what is missing, and where the vendor sends Windows users instead. A line
            // reduced to "not available" would pass a test that only asked for text. The
            // platform is spelled per language — the Arabic file writes it in Arabic, and a
            // test that demanded the Latin word would be asking the translation to be a
            // worse translation.
            Assert.Contains(platform, line, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("WSL2", line, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    [Fact]
    public void The_page_that_browses_the_catalog_actually_shows_it()
    {
        // A string nothing displays is a string that satisfies a review and tells no user
        // anything. Read from the source, because the markup is compiled to BAML and the
        // question is which page references the key.
        var view = Path.Combine(
            SolutionRoot, "src", "DevServer.App", "Views", "PackageBrowserView.xaml");

        Assert.True(File.Exists(view), $"The browse page is not at {view}");

        var markup = File.ReadAllText(view);

        Assert.Contains(nameof(Strings.Browse_Absent_Heading), markup, StringComparison.Ordinal);
        Assert.Contains(nameof(Strings.Browse_Absent_Redis), markup, StringComparison.Ordinal);
    }

    [Fact]
    public void Saying_it_did_not_make_it_a_package()
    {
        // The other half of CR-33, and the one a well-meaning edit undoes. It is a sentence
        // on a page: no declaration, so nothing plans, retrieves or installs it; no entry in
        // the trust root, so nothing could be verified against it; and no row anywhere that
        // a user could tick or click.
        var declarations = Path.Combine(AppContext.BaseDirectory, "Content", "Declarations");

        Assert.True(Directory.Exists(declarations), $"Shipped declarations are not at {declarations}");

        var catalog = PackageCatalog.Load(Directory.EnumerateFiles(declarations, "*.json")
            .ToDictionary(file => Path.GetFileName(file), File.ReadAllText, StringComparer.Ordinal));

        foreach (var declaration in catalog.Declarations)
        {
            Assert.DoesNotContain(DeferredName, declaration.Id.Value, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(DeferredName, declaration.Name, StringComparison.OrdinalIgnoreCase);
        }

        var index = Path.Combine(AppContext.BaseDirectory, "Content", "Integrity", "index.json");

        Assert.True(File.Exists(index), $"The integrity index is not at {index}");
        Assert.DoesNotContain(
            DeferredName, File.ReadAllText(index), StringComparison.OrdinalIgnoreCase);
    }

    private static readonly string SolutionRoot = FindSolutionRoot();

    private static string FindSolutionRoot()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);

        while (current is not null && !File.Exists(Path.Combine(current.FullName, "DevServer.slnx")))
        {
            current = current.Parent;
        }

        Assert.True(current is not null, $"No DevServer.slnx above {AppContext.BaseDirectory}.");

        return current!.FullName;
    }
}
