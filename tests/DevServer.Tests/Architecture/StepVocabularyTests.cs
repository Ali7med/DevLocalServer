using System.Reflection;
using DevServer.Infrastructure.Packages.Steps;
using DevServer.Packages.Declarations;
using Xunit;

namespace DevServer.Tests.Architecture;

/// <summary>
/// Verifies that the resolver and the executor spell the step vocabulary identically.
/// </summary>
/// <remarks>
/// <para>
/// The two halves of every step live in different projects and cannot share a constant.
/// C2 keeps <c>DevServer.Core</c> from referencing <c>DevServer.Packages</c>, and
/// <c>ResolvedStep.Parameters</c> is a string dictionary precisely so the Core never
/// learns what a declaration is made of. The cost of that boundary is two copies of the
/// same words, connected by nothing the compiler can see.
/// </para>
/// <para>
/// So the words are compared here instead. A resolver that emitted <c>"extract"</c> while
/// the executor answered to <c>"extractArchive"</c> would compile, pass every unit test on
/// both sides — each half is correct in isolation — and fail only on a real machine, at
/// the point of installing something, as an unknown-kind error against a Package that is
/// perfectly well declared.
/// </para>
/// <para>
/// This test project is the only place that can see both, which is what makes it the right
/// place for the check rather than a comment asking people to remember.
/// </para>
/// </remarks>
public sealed class StepVocabularyTests
{
    private static IReadOnlyDictionary<string, string> ConstantsOf(Type type) =>
        type.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
            .Where(field => field is { IsLiteral: true, IsInitOnly: false } && field.FieldType == typeof(string))
            .ToDictionary(field => field.Name, field => (string)field.GetRawConstantValue()!, StringComparer.Ordinal);

    [Fact]
    public void The_resolver_and_the_executor_name_the_same_kinds()
    {
        var declared = ConstantsOf(typeof(StepResolver.Kinds));
        var executed = ConstantsOf(typeof(StepKinds));

        // The set is closed at seven (`17` §3.5). Asserting the count as well as the
        // contents means an eighth kind added to one side alone fails here rather than at
        // install — and means adding one at all cannot happen without this number being
        // changed by hand, which is the visible, reviewed change §1 requires.
        Assert.Equal(7, declared.Count);
        Assert.Equal(declared, executed);
    }

    [Fact]
    public void The_resolver_and_the_executor_name_the_same_parameters()
    {
        // Every name the resolver emits must be one the executor reads. The reverse is not
        // required — the executor may know a name no shipped declaration uses yet — so this
        // asserts containment in the direction that can actually break an installation.
        var emitted = ConstantsOf(typeof(StepResolver.Parameters));
        var read = ConstantsOf(typeof(StepParameters));

        foreach (var (name, value) in emitted)
        {
            Assert.True(
                read.TryGetValue(name, out var counterpart),
                $"The executor has no parameter named {name}; the resolver emits it as \"{value}\".");

            Assert.Equal(value, counterpart);
        }
    }

    [Fact]
    public void The_set_of_substitutions_a_declaration_may_name_is_closed()
    {
        // `17` §3.5 rule 3, protected the way the step kinds above are and for the same
        // reason: a declaration that could introduce its own substitution names would be a
        // language, and this format is deliberately not one. Pinned by NAME rather than by
        // count, because a count passes for the wrong six — and the names are what a
        // declaration author actually writes.
        //
        // IT MOVED FROM FOUR TO SIX ON 2026-08-01, AND THIS IS THE REVIEW. CR-35 makes the
        // binding between two Packages a rendered configuration file, and such a file needs
        // two facts nothing could say: which directory the server publishes, and where the
        // runtime it hands dynamic requests to is listening. Both are facts about one
        // machine's installation. The alternative was a literal path in shipped content,
        // which is correct on the machine it was typed on and silently wrong everywhere
        // else — so they are supplied values, refused before approval when nobody answers
        // (CR-29b) rather than guessed at during an operation the user already consented to.
        //
        // SEVEN ON 2026-12-23 (CR-56): `{line}`, the leading numbers of `{version}`. A database whose
        // next major version cannot read this one's files needs a folder for each, and the format
        // could name the whole version or nothing. It is worked out from the version, never supplied.
        //
        // EIGHT ON 2026-12-23 (CR-64): `{mailPort}`. A mail catcher listens twice, for the page and for
        // the mail, and one name can hold one port.
        //
        // TEN ON 2026-12-23 (CR-71): `{programs}`, the folder with the tools there is one of. A server
        // that runs on another tool has to be told where that is, and no version is in the answer, so
        // an update of the tool leaves every registration right.
        //
        // NINE ON 2026-12-23 (CR-62): `{extensions}`, the list of modules that are on. It is one value
        // like the others, so it is saved, undone and carried through an update the way they are; what
        // it may hold is words, and the renderer writes a line only for one whose file is there.
        //
        // ELEVEN ON 2026-12-23 (CR-81): `{filesPort}`. A file store listens twice, for its page and for the
        // files, as a mail catcher does.
        //
        // TWELVE ON 2026-12-23 (CR-84): `{key}`. A server that every page of every website can reach needs
        // something they do not know, and a word in shipped content is known to everybody.
        //
        // Read by reflection because the field is private, and it is private because
        // nothing outside the validator may decide what a declaration is allowed to name.
        var known = typeof(DeclarationValidator)
            .GetField("KnownPlaceholders", BindingFlags.NonPublic | BindingFlags.Static)
            ?.GetValue(null) as string[];

        Assert.NotNull(known);

        Assert.Equal(
            new[] { "{dataDir}", "{documentRoot}", "{extensions}", "{filesPort}", "{key}", "{line}", "{mailPort}", "{port}", "{programs}", "{root}", "{runtimeAddress}", "{version}" },
            known!.OrderBy(name => name, StringComparer.Ordinal).ToArray());
    }

    [Fact]
    public void Every_substitution_is_either_the_operation_s_own_or_one_a_caller_supplies()
    {
        // The partition the whole supplied-value channel rests on. A name that is in neither
        // half is unreachable; a name that is in both would let shipped content overrule an
        // operation about which version it is installing. DeclaredValueSource decides the
        // question by subtraction — everything not operation-supplied is caller-supplied —
        // so this asserts that the subtraction is over a set the validator actually accepts.
        //
        // The check that matters is the direction: every name the operation supplies must be
        // one a declaration may write. An operation supplying something no declaration can
        // name would be a value nothing reads.
        var known = (string[])typeof(DeclarationValidator)
            .GetField("KnownPlaceholders", BindingFlags.NonPublic | BindingFlags.Static)!
            .GetValue(null)!;

        foreach (var name in DeclaredValueSource.OperationSupplied)
        {
            Assert.Contains($"{{{name}}}", known, StringComparer.Ordinal);
        }

        // And the other half is not empty, because a format in which every substitution is
        // the operation's own is one where no developer decides anything.
        var supplied = known
            .Where(placeholder => !DeclaredValueSource.OperationSupplied
                .Contains(placeholder.Trim('{', '}'), StringComparer.Ordinal))
            .ToArray();

        Assert.NotEmpty(supplied);
    }

    [Fact]
    public void Every_kind_the_declaration_layer_can_parse_has_a_resolver_name()
    {
        // StepKind is the parsed set; StepResolver.Kinds is what resolution produces. A
        // kind the parser accepts and the resolver cannot name would be a declaration that
        // validates, installs, and silently omits one of its steps.
        var resolved = ConstantsOf(typeof(StepResolver.Kinds)).Keys;

        Assert.Equal(
            Enum.GetNames<StepKind>().OrderBy(name => name, StringComparer.Ordinal),
            resolved.OrderBy(name => name, StringComparer.Ordinal));
    }
}
