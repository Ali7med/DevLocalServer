using System.Globalization;
using System.Reflection;
using DevServer.App.Presentation;
using DevServer.App.Resources;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Results;
using DevServer.Packages.Declarations;
using DevServer.Tests.Support;
using Xunit;

namespace DevServer.Tests.Presentation;

/// <summary>
/// That every condition and every approval effect this build can report has real text in
/// every shipped language.
/// </summary>
/// <remarks>
/// <para>
/// The defect this exists to catch is silent by construction, twice over.
/// <see cref="ProblemText"/> answers with the generic "an unrecognized condition was
/// reported" when a code has no text, and a key missing from the Arabic file falls back
/// to English rather than to nothing. Either way the screen looks finished and tells the
/// user less than it was supposed to — which is the outcome
/// 14-SOLUTION_ARCHITECTURE.md §17.3 rule 5 exists to prevent, and the outcome nobody
/// notices while writing the code that causes it.
/// </para>
/// <para>
/// Driven through <see cref="ProblemText"/> rather than through a key computed here.
/// A test that rebuilt the code-to-key mapping would agree with itself and go on passing
/// while the shell showed the fallback.
/// </para>
/// </remarks>
public sealed class LocalizedTextTests
{
    /// <summary>Every code <see cref="ProblemCodes"/> declares.</summary>
    /// <remarks>
    /// Reflected rather than listed, because a list is a thing someone adds a code without
    /// updating — which is precisely the omission being tested for.
    /// </remarks>
    public static TheoryData<string> EveryProblemCode
    {
        get
        {
            var data = new TheoryData<string>();

            // Named 'constant' rather than 'field': inside a property accessor 'field' is
            // a C# 14 keyword bound to the synthesized backing field, so the loop variable
            // would shadow a language construct rather than the reflected member.
            foreach (var constant in typeof(ProblemCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                if (constant is { IsLiteral: true, IsInitOnly: false } &&
                    constant.GetValue(null) is string code)
                {
                    data.Add(code);
                }
            }

            return data;
        }
    }

    /// <summary>Every kind an approval can name.</summary>
    public static TheoryData<ApprovalEffectKind> EveryEffectKind
    {
        get
        {
            var data = new TheoryData<ApprovalEffectKind>();

            foreach (var kind in Enum.GetValues<ApprovalEffectKind>())
            {
                data.Add(kind);
            }

            return data;
        }
    }

    [Theory]
    [MemberData(nameof(EveryProblemCode))]
    public void Every_problem_code_reads_as_itself_in_english_and_in_arabic(string code)
    {
        var problem = Problem.Error(code, component: "sample");

        var english = Describe(problem, "en");
        var arabic = Describe(problem, "ar");

        var fallback = In("en", () => Strings.Get("Problem_Unknown"));

        Assert.NotEqual(fallback, english);
        Assert.NotEqual(In("ar", () => Strings.Get("Problem_Unknown")), arabic);

        // Arabic is a shipped language, not a translation to be filled in later: a key the
        // Arabic file does not hold resolves to the English text without complaint, so
        // "there is text" and "there is Arabic text" are different assertions.
        Assert.NotEqual(english, arabic);
    }

    [Theory]
    [MemberData(nameof(EveryEffectKind))]
    public void Every_approval_effect_kind_reads_as_itself_in_english_and_in_arabic(ApprovalEffectKind kind)
    {
        // The key the approval builds. An effect with no text would put the raw key in
        // front of the user in the one dialog CR-14 rule 5 requires to say what a removal
        // breaks.
        var key = "Approval_Effect_" + kind;

        var english = In("en", () => Strings.Format(key, "sample"));
        var arabic = In("ar", () => Strings.Format(key, "sample"));

        Assert.NotEqual(key, english);
        Assert.NotEqual(key, arabic);
        Assert.NotEqual(english, arabic);

        // The target has to survive into the text. A line that dropped it would name a
        // kind of change without naming what it applies to.
        Assert.Contains("sample", english, StringComparison.Ordinal);
        Assert.Contains("sample", arabic, StringComparison.Ordinal);
    }

    [Fact]
    public void No_words_are_fixed_in_the_styles_that_outlive_a_change_of_language()
    {
        // They are read once. A button of theirs stayed English in an Arabic window, and the other way round.
        Assert.All(
            Directory.GetFiles(RepositoryFiles.Path("src", "DevServer.App", "Resources"), "*.xaml", SearchOption.AllDirectories),
            file => Assert.DoesNotContain("res:Strings.", File.ReadAllText(file), StringComparison.Ordinal));
    }

    [Fact]
    public void Every_value_the_shipped_catalog_asks_the_user_for_is_labelled_in_both_languages()
    {
        // CR-29b. The fields on the Packages screen come from the declarations, so the set
        // is open — but the set the shipped catalog actually uses is not, and a field it
        // asks for with no text falls back to the declaration's own word. That reads as
        // untranslated in an Arabic shell, which is the outcome §17.3 rule 5 exists to
        // prevent and the one nobody notices while writing the declaration that causes it.
        //
        // Driven from the shipped content rather than from a list, so a declaration that
        // starts substituting a new value fails here on the day it is added.
        var catalog = ShippedDeclarations.Catalog;

        var provider = new PackageCatalogProvider();
        provider.Set(catalog);

        var source = new DeclaredValueSource(provider);

        var names = catalog.Declarations
            .SelectMany(declaration => Enum.GetValues<PackageOperation>()
                .Select(operation => source.Required(declaration.Id, operation)))
            .Where(required => required.IsSuccess)
            .SelectMany(required => required.Value!.Values)
            .Select(value => value.Name)
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        Assert.NotEmpty(names);

        foreach (var name in names)
        {
            var english = In("en", () => PackageText.Value(name));
            var arabic = In("ar", () => PackageText.Value(name));

            // The raw name is the fallback, so getting it back means no key exists.
            Assert.NotEqual(name, english);
            Assert.NotEqual(name, arabic);
            Assert.NotEqual(english, arabic);
        }
    }

    [Fact]
    public void Every_place_a_shipped_declaration_shows_an_address_under_has_its_texts_in_both_languages()
    {
        var places = Directory
            .EnumerateFiles(Path.Combine(AppContext.BaseDirectory, "Content", "Declarations"), "*.json")
            .Select(file => DeclarationParser.Parse(File.ReadAllText(file), file).Value!)
            .SelectMany(declaration => declaration.Values.Values)
            .Select(value => value.Place)
            .OfType<string>()
            .ToArray();

        Assert.Equal(["files", "mail"], places.Order(StringComparer.Ordinal));

        foreach (var place in places)
        {
            var (english, arabic) = (In("en", () => PackageText.Place(place)), In("ar", () => PackageText.Place(place)));

            Assert.NotEmpty(english);
            Assert.NotEmpty(arabic);
            Assert.NotEqual(english, arabic);
            Assert.All(new[] { "en", "ar" }, culture => Assert.Contains("4711", In(culture, () => PackageText.PlaceHint(place, "4711")), StringComparison.Ordinal));
        }
    }

    [Fact]
    public void No_problem_code_registry_exists_outside_the_one()
    {
        // The drift this closes has happened three times: a wave needed a code while
        // ProblemCodes was held by another author, declared it beside the realization that
        // raises it, and shipped. Nothing fails when it happens — a code outside the
        // registry is simply absent from EveryProblemCode above, so the two theories in
        // this file never see it and the user meets it as "an unrecognized condition was
        // reported". The gap is invisible in exactly the way that keeps it from being
        // noticed, which is why it belongs to the build rather than to a convention.
        //
        // Reflected over the loaded assemblies rather than over a list of file paths: a
        // second holder is added by whoever could not reach the registry that day, and
        // they add it wherever they happen to be working.
        var offenders =
            from assembly in ReportingAssemblies
            from type in assembly.GetTypes()
            where type.Namespace != RegistryNamespace
            where IsASecondRegistry(type)
            orderby type.FullName
            select type.FullName!;

        Assert.Empty(offenders.ToArray());
    }

    /// <summary>Every assembly that can report a <see cref="Problem"/>.</summary>
    /// <remarks>
    /// Anchored on a type from each rather than on <c>AppDomain.GetAssemblies</c>, which
    /// answers with whatever the runtime has happened to load by the time this test runs —
    /// so an assembly whose only fault was not being touched yet would go unexamined, and
    /// the check would pass for the reason it was written to catch.
    /// </remarks>
    private static Assembly[] ReportingAssemblies { get; } =
    [
        typeof(ProblemCodes).Assembly,
        typeof(DevServer.Infrastructure.Logging.LoggingBootstrapper).Assembly,
        typeof(DevServer.Packages.PackagesAssemblyMarker).Assembly,
        typeof(ProblemText).Assembly,
    ];

    private const string RegistryNamespace = "DevServer.Core.Results";

    /// <summary>Whether a type is a second place codes are declared.</summary>
    /// <remarks>
    /// <para>
    /// Two tests, because the two ways this goes wrong do not look alike. The first is the
    /// name: <c>EnvironmentProblemCodes</c>, <c>EnvironmentStoreProblemCodes</c> and
    /// <c>RepositoryDefinitionProblemCodes</c> all announced themselves, and each survived
    /// review anyway.
    /// </para>
    /// <para>
    /// The second is the value, for the holder that renames itself out of the first check.
    /// A constant repeating a code the registry already declares is drift by definition —
    /// it is the shape the Environment area was in, where one condition existed as two
    /// constants in two assemblies and nothing connected them. Matched on values rather
    /// than on "the value contains a dot", which would condemn <c>readiness.kind</c> and
    /// <c>manifest.json</c>: a step parameter and a file name, neither ever shown to a user.
    /// </para>
    /// </remarks>
    private static bool IsASecondRegistry(Type type)
    {
        if (type is not { IsClass: true, IsAbstract: true, IsSealed: true })
        {
            return false;
        }

        if (type.Name.Contains("ProblemCode", StringComparison.Ordinal) ||
            type.Name.EndsWith("Codes", StringComparison.Ordinal))
        {
            return true;
        }

        return type
            .GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
            .Where(constant => constant is { IsLiteral: true, IsInitOnly: false })
            .Select(constant => constant.GetValue(null))
            .OfType<string>()
            .Any(RegisteredCodes.Contains);
    }

    /// <summary>Every value <see cref="ProblemCodes"/> declares.</summary>
    private static HashSet<string> RegisteredCodes { get; } =
        typeof(ProblemCodes)
            .GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(constant => constant is { IsLiteral: true, IsInitOnly: false })
            .Select(constant => constant.GetValue(null))
            .OfType<string>()
            .ToHashSet(StringComparer.Ordinal);

    [Fact]
    public void No_two_approval_effect_kinds_share_a_value()
    {
        var kinds = Enum.GetValues<ApprovalEffectKind>();

        // Two names for one number is not a style question. The wording is resolved by
        // appending the name to a resource key, and only one of the two names is ever
        // produced by ToString — so the other kind silently borrows the first one's text,
        // and a removal describes itself as something it is not.
        Assert.Equal(
            kinds.Length,
            kinds.Select(kind => (int)kind).Distinct().Count());
    }

    private static string Describe(Problem problem, string culture) =>
        In(culture, () => ProblemText.Describe(problem));

    /// <summary>Runs <paramref name="read"/> as the application would under one language.</summary>
    /// <remarks>
    /// Restored in a <c>finally</c> so a failed assertion cannot leave the culture set for
    /// whatever runs next on this thread — a cross-test failure that would point at the
    /// wrong test entirely.
    /// </remarks>
    private static string In(string culture, Func<string> read)
    {
        var previous = CultureInfo.CurrentUICulture;

        try
        {
            CultureInfo.CurrentUICulture = new CultureInfo(culture);
            return read();
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }
}
