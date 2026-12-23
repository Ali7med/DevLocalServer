using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Results;

namespace DevServer.Packages.Declarations;

/// <summary>
/// Projects the shipped declarations into the generic summaries the Core is allowed to
/// see.
/// </summary>
/// <remarks>
/// <para>
/// <b>This is the seam Rule 3 rests on.</b> The Core does not read declarations, and
/// search is where that temptation is strongest — "searching the catalog" reads exactly
/// like searching a list of declarations. It is not: this layer projects, and the module
/// searches what it was handed. A Core that could search declarations would be a Core that
/// knows the format, and the first Package needing a special case would get one there.
/// </para>
/// <para>
/// Nothing is re-parsed here. <see cref="PackageCatalog"/> has already loaded and
/// validated every declaration, so this type reads what the catalog holds. A second reader
/// would be a second interpretation of the format, and the two would disagree about
/// exactly the declaration nobody thought to test.
/// </para>
/// <para>
/// A summary carries identity, a name the declaration itself supplies, and stable codes.
/// No sentence and no translated text: a projection that carried one would freeze the
/// catalog into whichever language it was written in (§17.3 rule 5), and CR-7 would be
/// unsatisfiable for as long as it stayed there.
/// </para>
/// </remarks>
public sealed class CatalogIndexSource : IPackageIndexSource
{
    private readonly PackageCatalogProvider _provider;

    private PackageCatalog _catalog => _provider.Current;

    /// <summary>Creates an index over the catalog startup loaded.</summary>
    /// <remarks>
    /// <para>
    /// The catalog is handed in rather than loaded here because this layer performs no IO
    /// (§5.6). Loading it here would put a file read in the assembly the conformance suite
    /// scans precisely to keep platform work out of it.
    /// </para>
    /// <para>
    /// A provider rather than the catalog itself, because the container is built at §14.2
    /// stage 6 and the catalog is read at stage 10. Taking the catalog directly would make
    /// this type unregisterable — which is exactly the state it was in until the composition
    /// stage was written.
    /// </para>
    /// </remarks>
    /// <param name="provider">Holds the declarations this installation shipped with.</param>
    public CatalogIndexSource(PackageCatalogProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);

        _provider = provider;
    }

    /// <summary>Every Package the shipped catalog knows about.</summary>
    /// <remarks>
    /// <para>
    /// A declaration that failed validation is absent, because the catalog dropped it
    /// before this type ever saw it. That is the half of CR-10 nobody writes down: one
    /// broken Package must not deny the user the others, <em>and</em> it must not be
    /// offered either — an entry in the index is something the user can select, and
    /// selecting a declaration that could not be validated is an operation that fails after
    /// the environment has been touched.
    /// </para>
    /// <para>
    /// The reasons those declarations were dropped travel with the answer rather than
    /// being swallowed. A Package the user expects to see and cannot is a question they
    /// will ask, and the answer should already be on screen; the result still succeeds,
    /// because the rest of the catalog is usable.
    /// </para>
    /// <para>
    /// Synchronous work behind an asynchronous contract: the projection is over data
    /// already in memory. It is not moved to a thread — a thread hop that saves nothing
    /// costs a context switch on every keystroke of a search box.
    /// </para>
    /// </remarks>
    /// <param name="cancellationToken">Observed before the projection begins.</param>
    /// <returns>The summaries, carrying whatever the catalog reported while loading.</returns>
    public Task<OperationResult<IReadOnlyList<PackageSummary>>> ReadAsync(
        CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromResult(OperationResult<IReadOnlyList<PackageSummary>>.Cancelled());
        }

        IReadOnlyList<PackageSummary> summaries = 
        [
            // A module of another Package is switched on in that Package's settings.
            .. _catalog.Declarations.Where(declaration => declaration.PartOf is null).Select(Project),
        ];

        return Task.FromResult(_catalog.Problems.Count == 0
            ? OperationResult<IReadOnlyList<PackageSummary>>.Success(summaries)
            : OperationResult<IReadOnlyList<PackageSummary>>.SuccessWithProblems(
                summaries, [.. _catalog.Problems]));
    }

    /// <summary>Projects one declaration into what the Core may know about it.</summary>
    /// <remarks>
    /// Copied field by field rather than by handing the declaration over behind an
    /// interface. A projection that exposed the declaration would let a consumer reach one
    /// more property whenever a feature needed it, and Rule 3 would be gone one property at
    /// a time with no single change to point at.
    /// </remarks>
    private static PackageSummary Project(PackageDeclaration declaration) => new()
    {
        PackageId = declaration.Id,
        Name = declaration.Name,
        Type = declaration.Type,

        // The code, never text resolved from it. Resolving here would decide the language
        // in the layer that has no business knowing there is one.
        DescriptionCode = declaration.DescriptionCode,
        Revision = declaration.Revision,
        Versions = OrderNewestFirst(declaration.Versions),
        UpdateLine = declaration.Updates is { StaysInLine: true } feed ? feed.Line : null,
        ReleaseLine = declaration.Updates?.Line,
        VersionFiles = declaration.VersionFiles,
        OnlyWhereUsed = declaration.OnlyWhereUsed,
    };

    /// <summary>Orders the declared versions so the newest is first.</summary>
    /// <remarks>
    /// <para>
    /// Ordered with <see cref="PackageVersion"/> rather than by string. String ordering
    /// puts <c>8.3.9</c> after <c>8.3.14</c>, so whatever consumes the head of this list as
    /// "the latest version" would offer the user a downgrade and call it an update — the
    /// defect that class exists to prevent.
    /// </para>
    /// <para>
    /// Ordered once, here, rather than left to each consumer. Two consumers ordering the
    /// same list is two chances for one of them to reach for the string comparison that
    /// looks right on the versions anyone tests with.
    /// </para>
    /// </remarks>
    private static IReadOnlyList<PackageVersionSummary> OrderNewestFirst(
        IReadOnlyList<DeclaredVersion> versions)
    {
        var entries = new List<OrderedVersion>(versions.Count);

        for (var position = 0; position < versions.Count; position++)
        {
            var declared = versions[position];

            entries.Add(new OrderedVersion(
                declared,
                PackageVersion.TryParse(declared.Version, out var parsed) ? parsed : null,
                position));
        }

        entries.Sort(CompareNewestFirst);

        return [.. entries.Select(entry => new PackageVersionSummary
        {
            Version = entry.Declared.Version,
            Location = entry.Declared.Source,
            IntegrityReference = entry.Declared.Reference,
            Ended = entry.Declared.Ended,
        })];
    }

    /// <summary>Orders two declared versions, newest first.</summary>
    /// <remarks>
    /// <para>
    /// A version this build cannot order sorts last, whatever it says. Left anywhere else
    /// it could reach the head of the list and be read as the latest version, and "latest"
    /// would then mean "the one whose text nobody could interpret".
    /// </para>
    /// <para>
    /// Declared position breaks every tie, because <see cref="List{T}.Sort(Comparison{T})"/>
    /// is not stable: without it, two versions that compare equal — <c>8.3</c> and
    /// <c>8.3.0</c> are the same version — would swap places between runs and the index
    /// would stop being reproducible.
    /// </para>
    /// </remarks>
    private static int CompareNewestFirst(OrderedVersion left, OrderedVersion right)
    {
        if (left.Parsed is { } leftVersion && right.Parsed is { } rightVersion)
        {
            // Right against left: the descending order is what puts the newest first.
            var order = rightVersion.CompareTo(leftVersion);

            return order != 0 ? order : left.Position.CompareTo(right.Position);
        }

        if (left.Parsed is not null)
        {
            return -1;
        }

        if (right.Parsed is not null)
        {
            return 1;
        }

        return left.Position.CompareTo(right.Position);
    }

    /// <summary>A declared version with the ordering key it produced.</summary>
    /// <remarks>
    /// The key is computed once and carried, rather than recomputed inside the comparison.
    /// Parsing on every comparison is the version of this that quietly costs a catalog
    /// scan per keystroke once the catalog is larger than three Packages.
    /// </remarks>
    /// <param name="Declared">The version as the declaration states it.</param>
    /// <param name="Parsed">The ordering key, or null when the text cannot be ordered.</param>
    /// <param name="Position">Where it appeared in the declaration.</param>
    private readonly record struct OrderedVersion(
        DeclaredVersion Declared,
        PackageVersion? Parsed,
        int Position);
}
