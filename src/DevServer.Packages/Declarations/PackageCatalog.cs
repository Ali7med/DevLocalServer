using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Results;

namespace DevServer.Packages.Declarations;

/// <summary>
/// The declarations available to this installation, loaded once and looked up by
/// identifier.
/// </summary>
/// <remarks>
/// <para>
/// Built from content the Infrastructure layer supplies, because this layer performs no
/// IO (§5.6). The composition root wires a reader to this loader; the catalog itself
/// never knows a file exists.
/// </para>
/// <para>
/// <b>An invalid declaration is excluded and reported; the rest stay usable</b>
/// (CR-10, §14.2 stage 10). One malformed file must not deny the user every other
/// package — a catalog that refuses to load at all turns a typo in one declaration into
/// an application that cannot manage anything.
/// </para>
/// </remarks>
public sealed class PackageCatalog
{
    private readonly Dictionary<string, PackageDeclaration> _declarations;

    private PackageCatalog(
        Dictionary<string, PackageDeclaration> declarations,
        IReadOnlyList<Problem> problems)
    {
        _declarations = declarations;
        Problems = problems;
    }

    /// <summary>Every declaration that loaded, in identifier order.</summary>
    public IEnumerable<PackageDeclaration> Declarations =>
        _declarations.Values.OrderBy(d => d.Id.Value, StringComparer.Ordinal);

    public int Count => _declarations.Count;

    /// <summary>
    /// Declarations that were rejected, and why.
    /// </summary>
    /// <remarks>
    /// Surfaced rather than logged and forgotten: a package the user expects to see and
    /// cannot is a question they will ask, and the answer should already be on screen.
    /// </remarks>
    public IReadOnlyList<Problem> Problems { get; }

    /// <summary>
    /// Builds a catalog from declaration documents, keyed by where each came from.
    /// </summary>
    public static PackageCatalog Load(IEnumerable<KeyValuePair<string, string>> documents)
    {
        ArgumentNullException.ThrowIfNull(documents);

        var declarations = new Dictionary<string, PackageDeclaration>(StringComparer.Ordinal);
        var problems = new List<Problem>();

        foreach (var (origin, content) in documents)
        {
            var parsed = DeclarationParser.Parse(content, origin);

            if (!parsed.IsSuccess || parsed.Value is null)
            {
                problems.AddRange(parsed.Problems);
                continue;
            }

            var declaration = parsed.Value;

            if (!declarations.TryAdd(declaration.Id.Value, declaration))
            {
                // Two declarations claiming one identifier: whichever loaded second would
                // silently win or silently lose depending on enumeration order, and Rule
                // 12 does not permit either. Both are reported and the first is kept.
                problems.Add(Problem.Error(
                    ProblemCodes.DeclarationDuplicateId,
                    declaration.Id.Value,
                    origin));
            }
        }

        return new PackageCatalog(declarations, problems);
    }

    /// <summary>This catalog with versions its providers have published since (CR-54).</summary>
    public PackageCatalog With(IEnumerable<ProviderRelease> releases)
    {
        ArgumentNullException.ThrowIfNull(releases);

        var declarations = new Dictionary<string, PackageDeclaration>(_declarations, StringComparer.Ordinal);

        foreach (var release in releases)
        {
            var declaration = declarations[release.PackageId.Value];

            declarations[release.PackageId.Value] = declaration with
            {
                Versions =
                [
                    .. declaration.Versions,
                    new DeclaredVersion
                    {
                        Version = release.Version,
                        Source = release.Source,
                        Alternatives = release.Alternatives,
                        Reference = release.Reference,
                        Parts = [.. release.Parts.Select(part => new DeclaredPart(part.Name, part.Source, release.ReferenceOf(part)))],
                    },
                ],
            };
        }

        return new PackageCatalog(declarations, Problems);
    }

    /// <summary>Finds a declaration, or reports that there is none.</summary>
    public OperationResult<PackageDeclaration> Find(PackageId id) =>
        _declarations.TryGetValue(id.Value, out var declaration)
            ? OperationResult<PackageDeclaration>.Success(declaration)
            : OperationResult<PackageDeclaration>.Failure(
                Problem.Error(ProblemCodes.PackageNotInCatalog, id.Value));
}
