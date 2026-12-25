using System.Globalization;
using System.Resources;
using DevServer.App.Presentation;
using DevServer.App.Resources;
using DevServer.Core.Abstractions;
using DevServer.Core.Results;
using DevServer.Packages.Declarations;
using Xunit;

namespace DevServer.Tests.Packages;

/// <summary>The shipped list of reasons why a first page fails.</summary>
public sealed class ShippedPageProblemsTests
{
    private static PageProblems Shipped()
    {
        var parsed = DeclaredPageProblems.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Content", "PageProblems.json")));

        Assert.True(parsed.IsSuccess, string.Join(", ", parsed.Problems.Select(problem => problem.Detail)));
        return parsed.Value!;
    }

    [Fact]
    public void Every_reason_is_said_in_both_languages()
    {
        var texts = new ResourceManager("DevServer.App.Resources.Strings", typeof(Strings).Assembly);

        Assert.All(Shipped().Causes, cause =>
        {
            var english = texts.GetString(SiteText.KeyOf(cause.Id), CultureInfo.InvariantCulture);
            var arabic = texts.GetString(SiteText.KeyOf(cause.Id), CultureInfo.GetCultureInfo("ar"));
            Assert.False(string.IsNullOrEmpty(english), cause.Id);
            Assert.False(string.IsNullOrEmpty(arabic), cause.Id);
            Assert.NotEqual(english, arabic);
            Assert.Equal(english!.Contains("{0}", StringComparison.Ordinal), arabic!.Contains("{0}", StringComparison.Ordinal));
            Assert.Equal(english.Contains("{1}", StringComparison.Ordinal), arabic.Contains("{1}", StringComparison.Ordinal));
        });
    }

    [Fact]
    public void Every_package_a_reason_is_about_is_in_the_catalogue()
    {
        var shipped = Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "Content", "Declarations"), "*.json").Select(Path.GetFileNameWithoutExtension).ToHashSet();

        Assert.All(Shipped().Causes.Select(cause => cause.Package).OfType<DevServer.Core.Domain.PackageId>(), package => Assert.Contains(package.Value, shipped));
    }

    [Fact]
    public void What_can_be_right_is_only_wrong_where_a_reason_says_what_else_is_so() =>
        Assert.All(
            Shipped().Causes.Where(cause => cause.Status.Any(status => status is > 0 and < 500)),
            cause => Assert.True(cause.Says.Count > 0 || cause.LeadsTo is not null || cause.Without.Count > 0, cause.Id));

    [Theory]
    [InlineData('[')]
    [InlineData(' ')]
    [InlineData('a')]
    [InlineData('\'')]
    public void No_line_keeps_a_search_busy(char letter)
    {
        var problems = Shipped();
        var line = "C:\\x " + new string(letter, 8_000) + "!";
        var clock = System.Diagnostics.Stopwatch.StartNew();

        foreach (var pattern in problems.Causes.SelectMany(cause => cause.Says.Select(mark => mark.Text)).Concat(problems.Messages).Concat(problems.Places))
        {
            try
            {
                pattern.IsMatch(line);
            }
            catch (System.Text.RegularExpressions.RegexMatchTimeoutException)
            {
                // Then nothing is found in it.
            }
        }

        Assert.InRange(clock.ElapsedMilliseconds, 0, 20_000);
    }

    [Theory]
    [InlineData("")]
    [InlineData("{}")]
    [InlineData("""{ "causes": [{ "id": "a" }] }""")]
    [InlineData("""{ "causes": [{ "id": "A b", "says": ["x"] }] }""")]
    [InlineData("""{ "causes": [{ "id": "a", "says": ["("] }] }""")]
    [InlineData("""{ "causes": [{ "id": "a", "says": ["x"] }, { "id": "a", "says": ["y"] }] }""")]
    [InlineData("""{ "causes": [{ "id": "a", "says": ["x"], "remedy": "delete" }] }""")]
    [InlineData("""{ "causes": [{ "id": "a", "says": ["x"], "remedy": "3" }] }""")]
    [InlineData("""{ "causes": [{ "id": "a", "says": ["x"], "remedy": "turnOnModule" }] }""")]
    [InlineData("""{ "causes": [{ "id": "a", "says": ["x"], "remedy": "startServer" }] }""")]
    [InlineData("""{ "causes": [{ "id": "a", "without": ["../index.php"] }] }""")]
    public void A_wrong_list_is_refused_as_a_whole(string content) =>
        Assert.Equal(ProblemCodes.PageProblemsUnreadable, Assert.Single(DeclaredPageProblems.Parse(content).Problems).Code);
}
