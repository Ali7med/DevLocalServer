using System.Security.Cryptography;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Results;

namespace DevServer.Packages.Declarations;

/// <summary>
/// Reads the substitutions one operation's declared steps use, and reports which of them a
/// caller has to supply.
/// </summary>
/// <remarks>
/// <para>
/// The Package Definition layer's half of CR-29(b). A plan request has always carried
/// <c>SuppliedValues</c>, and nothing has ever said what belongs in one — so a Package
/// substituting <c>{port}</c> was planned, approved, started, and refused during
/// resolution, after the user had committed to it. The fact is stated by a declaration and
/// only this layer may read one (Rule 3, `14` §5.6), so this is where it is established.
/// </para>
/// <para>
/// The same arrangement as <see cref="CatalogIndexSource"/>,
/// <see cref="DeclaredServiceEndpointSource"/> and <see cref="DeclaredRequirementSource"/>,
/// and the fourth instance of it rather than a new pattern: a projection over the loaded
/// catalog, performing no IO, answering in names the Core can hold without knowing what a
/// declaration looks like.
/// </para>
/// <para>
/// <b>It reports; it never fills in.</b> A value with no suggestion stays absent, and the
/// operation that needs it is refused rather than run with a guess — writing an invented
/// port into a configuration file produces a service bound somewhere the developer never
/// chose and would not recognize (`05`, CR-13).
/// </para>
/// </remarks>
public sealed class DeclaredValueSource : IDeclaredValueSource
{
    /// <summary>The placeholder the version being operated on substitutes into.</summary>
    public const string VersionPlaceholder = "version";

    /// <summary>
    /// The placeholder the hosted data directory substitutes into.
    /// </summary>
    /// <remarks>
    /// CR-14 rule 2 puts it outside the versioned root so a removal cannot take the user's
    /// data with it. A declaration that mentions it is therefore declaring work outside its
    /// own root, which is what makes it an external path on the installation record —
    /// reported by a removal rather than deleted by one.
    /// </remarks>
    public const string DataDirectoryPlaceholder = "dataDir";

    /// <summary>
    /// The version's release line (CR-56). A database whose next line cannot read this one's
    /// files keeps them in a folder named after it, inside the shared data directory.
    /// </summary>
    public const string LinePlaceholder = "line";

    /// <summary>The line of a version, or the version itself when the Package declares no lines.</summary>
    internal static string LineOf(PackageDeclaration declaration, string version) =>
        declaration.Updates is { } feed ? UpdateFeedReader.LineOf(feed, version) : version;

    /// <summary>
    /// The folder with the tools there is one of (CR-30), so that a program can be told where the
    /// one it runs on is. No version is in it, so an update of that tool changes nothing here.
    /// </summary>
    public const string ProgramsPlaceholder = "programs";

    /// <summary>
    /// The placeholders an operation supplies about itself rather than the user
    /// configuring.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The line between "a value this operation knows" and "a setting the developer owns",
    /// stated once. Everything a declaration substitutes that is <em>not</em> in this set
    /// is a value a caller has to supply, which is what makes both CR-25 and CR-29b
    /// decidable from one rule: an update compares the user's stored values against the
    /// keys the new version declares, and a key list polluted with the version number would
    /// carry the old version's number into the new version's configuration file.
    /// </para>
    /// <para>
    /// The data directory is here rather than among the supplied values because it is a
    /// location this application derives (CR-29b) rather than a setting a developer states.
    /// A caller answers it through a typed member and is told it is needed through
    /// <see cref="DeclaredValues.RequiresDataDirectory"/>, so no layer above this one ever
    /// spells the placeholder.
    /// </para>
    /// </remarks>
    public static readonly string[] OperationSupplied =
    [
        ProgramsPlaceholder,
        DeclaredStepPlanResolver.RootPlaceholder,
        VersionPlaceholder,
        LinePlaceholder,
        DataDirectoryPlaceholder,
    ];

    private const string SecretLetters = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789";

    private const int SecretLength = 32;

    private readonly PackageCatalogProvider _provider;

    /// <summary>Creates a projection over the catalog startup loaded.</summary>
    /// <remarks>
    /// A provider rather than the catalog itself, for the reason
    /// <see cref="CatalogIndexSource"/> gives: the container is built at `14` §14.2 stage 6
    /// and the catalog is read at stage 10.
    /// </remarks>
    public DeclaredValueSource(PackageCatalogProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);

        _provider = provider;
    }

    /// <inheritdoc />
    public OperationResult<DeclaredValues> Required(PackageId packageId, PackageOperation operation)
    {
        if (!_provider.IsLoaded)
        {
            // Reading before §14.2 stage 10 is a defect and the provider throws for it.
            // Stated as a condition anyway so a caller building a form meets a reported
            // refusal rather than an exception from inside a question it was asking.
            return OperationResult<DeclaredValues>.Failure(
                Problem.Error(ProblemCodes.PackageNotInCatalog, packageId.Value));
        }

        var found = _provider.Current.Find(packageId);

        if (found.Value is not { } declaration)
        {
            return OperationResult<DeclaredValues>.Failure([.. found.Problems]);
        }

        var name = NameOf(operation);

        if (!declaration.Operations.TryGetValue(name, out var steps))
        {
            // Absent rather than empty (`17` §3.4). Answering "nothing is needed" for an
            // operation the Package does not support would have a caller offer a form for
            // work that is never going to run.
            return OperationResult<DeclaredValues>.Failure(
                Problem.Error(ProblemCodes.PlanOperationNotDeclared, packageId.Value, name));
        }

        return OperationResult<DeclaredValues>.Success(Required(declaration, steps));
    }

    /// <inheritdoc />
    public DeclaredSetting Setting(PackageId packageId, string name) =>
        ValueDeclaration.Describe(_provider.IsLoaded ? _provider.Current.Find(packageId).Value : null, name);

    /// <inheritdoc />
    public IReadOnlyList<string> Secrets(PackageId packageId) =>
        _provider.IsLoaded && _provider.Current.Find(packageId).Value is { } declaration ? declaration.Secrets : [];

    /// <summary>
    /// What one already-found operation needs, for a caller inside this layer that holds
    /// the declaration.
    /// </summary>
    /// <remarks>
    /// Shared with <see cref="DeclaredOperationPlanner"/> so the answer a screen is shown
    /// and the answer a plan is refused against are produced by one piece of code. Two
    /// copies would eventually disagree, and the way a user would find out is a form that
    /// looks complete and a plan that refuses anyway.
    /// </remarks>
    internal static DeclaredValues Required(
        PackageDeclaration declaration,
        IReadOnlyList<DeclaredStep> steps)
    {
        var referenced = ReferencedPlaceholders(steps);

        var values = referenced
            .Where(name => !OperationSupplied.Contains(name, StringComparer.Ordinal))
            .Select(name => new DeclaredValue
            {
                Name = name,
                Setting = ValueDeclaration.Describe(declaration, name),

                // GetValueOrDefault, so a Package that suggests nothing leaves the value
                // required rather than suggested — which is the fail-closed direction: the
                // caller is refused until someone decides, instead of the declaration
                // deciding by omission.
                //
                // A secret is another one at every question. It is kept with the settings of
                // the installation it was suggested for, and what is kept is used from then on.
                DefaultValue = declaration.Secrets.Contains(name, StringComparer.Ordinal)
                    ? RandomNumberGenerator.GetString(SecretLetters, SecretLength)
                    : declaration.Defaults.GetValueOrDefault(name),
            })
            .ToArray();

        return new DeclaredValues
        {
            Values = values,
            RequiresDataDirectory = referenced.Contains(DataDirectoryPlaceholder, StringComparer.Ordinal),
        };
    }

    /// <summary>The declared operation name one of the four asks about.</summary>
    /// <remarks>
    /// A mapping between two closed vocabularies rather than a branch on identity: the
    /// enumeration is what a caller above this layer may name, and the string is what a
    /// declaration writes (`17` §3.5). Exhaustive by construction — a member added to the
    /// enumeration and forgotten here fails to compile rather than silently reporting that
    /// the operation is not declared.
    /// </remarks>
    private static string NameOf(PackageOperation operation) => operation switch
    {
        PackageOperation.Install => OperationName.Install,
        PackageOperation.Update => OperationName.Update,
        PackageOperation.Repair => OperationName.Repair,
        PackageOperation.Remove => OperationName.Remove,
        _ => string.Empty,
    };

    /// <summary>
    /// Every placeholder the declared steps of one operation substitute into, in the order
    /// they first appear.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Read from the declaration rather than from a fixed list, because the fixed list is
    /// the thing that stops matching the format the first time `17` §3.5 rule 3's set gains
    /// a value. Names only — the validator has already rejected any placeholder outside the
    /// known set, so anything found here is one the interpreter understands.
    /// </para>
    /// <para>
    /// Ordered rather than a bare set, because a screen renders one field per value and a
    /// field order that changed between two reads of one unchanged declaration would move
    /// controls under the user's cursor.
    /// </para>
    /// </remarks>
    private static IReadOnlyList<string> ReferencedPlaceholders(IReadOnlyList<DeclaredStep> steps)
    {
        var names = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var text in steps.SelectMany(DeclaredText))
        {
            var index = 0;

            while (index < text.Length)
            {
                var open = text.IndexOf('{', index);

                if (open < 0)
                {
                    break;
                }

                var close = text.IndexOf('}', open);

                if (close < 0)
                {
                    break;
                }

                if (close > open + 1 && seen.Add(text[(open + 1)..close]))
                {
                    names.Add(text[(open + 1)..close]);
                }

                index = close + 1;
            }
        }

        return names;
    }

    /// <summary>Every value of a step that a placeholder can appear in.</summary>
    /// <remarks>
    /// A template's file name is excluded on purpose: it names shipped content beside the
    /// declaration, not a location on the user's machine, and nothing substitutes into it.
    /// </remarks>
    private static IEnumerable<string> DeclaredText(DeclaredStep step) => step switch
    {
        EnsureDirectoryStep directory => [directory.Path],
        RenderTemplateStep template => template.Values.Values.Append(template.Target),
        InvokeStep { Unless: { } unless } invoke => [.. invoke.Arguments, invoke.Executable, unless],
        InvokeStep invoke => invoke.Arguments.Append(invoke.Executable),
        DefineServiceStep service => service.Arguments
            .Append(service.Executable)
            .Append(service.WorkingDirectory)
            .Concat(service.Environment.Values)
            .Concat(service.Readiness.Port is { } port ? [port] : []),
        RunInstallerStep installer => installer.Arguments.Append(installer.TargetArgument),
        _ => [],
    };
}
