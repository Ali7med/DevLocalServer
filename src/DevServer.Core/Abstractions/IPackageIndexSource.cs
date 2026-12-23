using DevServer.Core.Domain;
using DevServer.Core.Results;

namespace DevServer.Core.Abstractions;

/// <summary>
/// Supplies what the Repository Manager may know about a Package without reading a
/// declaration.
/// </summary>
/// <remarks>
/// <para>
/// The Core does not read declarations (Rule 3), and search is the place that temptation
/// is strongest — searching "the catalog" reads exactly like searching a list of
/// declarations. It is not: the Package Definition layer projects its declarations into
/// these summaries, and the module searches summaries. A Core that could search
/// declarations would be a Core that knows the format, and the first Package needing a
/// special case would get one here.
/// </para>
/// <para>
/// Everything in a summary is either identity or a stable code. No sentence, no display
/// string, nothing that would freeze the catalog into one language (§17.3 rule 5).
/// </para>
/// </remarks>
public interface IPackageIndexSource
{
    /// <summary>Every Package the shipped catalog knows about.</summary>
    /// <remarks>
    /// The whole index rather than a query, because Version 1's catalog is three Packages
    /// and pushing the filter down would buy nothing while giving this contract a query
    /// language to grow. When the catalog is large enough for that to matter, the shape of
    /// the query will be known instead of guessed.
    /// </remarks>
    Task<OperationResult<IReadOnlyList<PackageSummary>>> ReadAsync(
        CancellationToken cancellationToken = default);
}

/// <summary>What the catalog knows about one Package.</summary>
public sealed record PackageSummary
{
    public required PackageId PackageId { get; init; }

    /// <summary>The display name, as the declaration gives it. Never an identifier.</summary>
    public required string Name { get; init; }

    public required PackageType Type { get; init; }

    /// <summary>A stable code describing the Package, translated at the boundary.</summary>
    public string? DescriptionCode { get; init; }

    /// <summary>The revision of the declaration this was projected from.</summary>
    public required string Revision { get; init; }

    /// <summary>Every declared version, newest first.</summary>
    public required IReadOnlyList<PackageVersionSummary> Versions { get; init; }

    /// <summary>
    /// How many leading numbers an update may not change, or null when it may move anywhere
    /// newer (CR-56).
    /// </summary>
    public int? UpdateLine { get; init; }

    /// <summary>
    /// How many leading numbers name a release line, or null when its declaration does not say (CR-75).
    /// </summary>
    public int? ReleaseLine { get; init; }

    /// <summary>The files in which a project says which version it wants, the first that is there (CR-77).</summary>
    public IReadOnlyList<string> VersionFiles { get; init; } = [];

    /// <summary>
    /// Whether its programs belong only to the Projects that use it, because they come with others
    /// that carry the names of everyday ones (CR-80).
    /// </summary>
    public bool OnlyWhereUsed { get; init; }
}

/// <summary>What the catalog knows about one declared version.</summary>
public sealed record PackageVersionSummary
{
    /// <summary>Whether whoever makes it has stopped mending it (CR-76).</summary>
    public bool Ended { get; init; }

    public required string Version { get; init; }

    /// <summary>Where the artifact lives, as the declaration names it.</summary>
    public required string Location { get; init; }

    /// <summary>The entry in the shipped integrity index holding the expected hash.</summary>
    public required string IntegrityReference { get; init; }
}
