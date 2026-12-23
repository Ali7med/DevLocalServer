using System.Globalization;
using DevServer.App.Resources;
using DevServer.Packages.Declarations;
using Xunit;

namespace DevServer.Tests.Presentation;

/// <summary>
/// That the catalog says what to choose instead of the product everybody looks for, and that no
/// Package pretends to be it.
/// </summary>
/// <remarks>
/// <b>CR-33, answered by CR-71.</b> There is no official Redis for Windows. A developer who finds
/// nothing concludes this application is unfinished; one who installs something else under that name
/// was told a lie. So there is a sentence, and a server under its own name.
/// </remarks>
public sealed class CatalogAbsenceTests
{
    private const string SoughtName = "Redis";

    [Theory]
    [InlineData("en", "Windows")]
    [InlineData("ar", "ويندوز")]
    public void The_catalog_says_what_to_choose_instead(string language, string platform)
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

            Assert.Contains(SoughtName, line, StringComparison.Ordinal);

            // Why it is not here, and what is. The platform is spelled per language.
            Assert.Contains(platform, line, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("Garnet", line, StringComparison.Ordinal);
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
    public void No_package_is_called_what_it_is_not()
    {
        var declarations = Path.Combine(AppContext.BaseDirectory, "Content", "Declarations");

        Assert.True(Directory.Exists(declarations), $"Shipped declarations are not at {declarations}");

        var catalog = PackageCatalog.Load(Directory.EnumerateFiles(declarations, "*.json")
            .ToDictionary(file => Path.GetFileName(file), File.ReadAllText, StringComparer.Ordinal));

        // A driver of PHP is named after what it speaks to, and is not listed as a Package.
        foreach (var declaration in catalog.Declarations.Where(declaration => declaration.PartOf is null))
        {
            Assert.DoesNotContain(SoughtName, declaration.Id.Value, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(SoughtName, declaration.Name, StringComparison.OrdinalIgnoreCase);
        }

        Assert.Contains(catalog.Declarations, declaration => declaration.Id.Value == "garnet");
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
