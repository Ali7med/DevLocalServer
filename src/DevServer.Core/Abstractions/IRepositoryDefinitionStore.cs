using DevServer.Core.Results;

namespace DevServer.Core.Abstractions;

/// <summary>
/// Reads and writes the Repository Definitions (`10`, JSON).
/// </summary>
/// <remarks>
/// <para>
/// JSON rather than SQLite because `10` names Repository Definitions in its JSON list, and
/// because they are configuration a user edits — the same rule that placed Package
/// Configuration (CR-5).
/// </para>
/// <para>
/// <b>Version 1 has two repositories and neither has a configurable address, and that is a
/// consequence of CR-6 rather than an omission here.</b> The Official Repository is the
/// shipped catalog, and every version names its own vendor location inside its
/// declaration; a configurable base URL would put location composition back in the
/// application, which is exactly what CR-6 rejected — the application composing a download
/// location is the application deciding where code comes from. What remains configurable is
/// what a user can meaningfully decide: whether a repository is consulted at all, and in
/// what order.
/// </para>
/// <para>
/// <b>Where the cache lives is not among them, and this remark used to say it was.</b>
/// CR-6 gives this build one cache — the application's own download directory — so
/// <see cref="RepositoryDefinition.Directory"/> states that location rather than choosing
/// it, and a Local Cache definition naming anywhere else is refused. The sentence is
/// corrected here rather than left standing: it was the only text in this build that
/// promised the setting worked, and a comment promising what the code refuses is the same
/// silent disagreement moved into a different file. Whether relocation ought to be
/// possible at all is <b>CR-27</b>.
/// </para>
/// </remarks>
public interface IRepositoryDefinitionStore
{
    /// <summary>
    /// Every defined repository, in the order they are consulted.
    /// </summary>
    /// <remarks>
    /// Order is data rather than a rule in code, because it is the one part of selection a
    /// user can reasonably change — and because the cache-before-network default of
    /// Section 12.6 should be visible where it can be read, not buried in a comparison.
    /// </remarks>
    Task<OperationResult<IReadOnlyList<RepositoryDefinition>>> ReadAsync(
        CancellationToken cancellationToken = default);

    /// <summary>Replaces the definitions.</summary>
    Task<OperationResult> WriteAsync(
        IReadOnlyList<RepositoryDefinition> definitions,
        CancellationToken cancellationToken = default);
}

/// <summary>One configured repository.</summary>
public sealed record RepositoryDefinition
{
    /// <summary>A stable identifier, used in reports and never shown raw.</summary>
    public required string Id { get; init; }

    public required RepositoryKind Kind { get; init; }

    /// <summary>
    /// Whether this repository is consulted.
    /// </summary>
    /// <remarks>
    /// The setting that makes offline work possible: a developer on a train disables the
    /// official repository and still installs anything already cached. Disabling is not the
    /// same as unavailable — one is a choice and the other is a condition, and a report that
    /// conflated them would tell the user their network was broken when they had switched
    /// it off themselves.
    /// </remarks>
    public bool Enabled { get; init; } = true;

    /// <summary>
    /// Where the cache lives, for <see cref="RepositoryKind.LocalCache"/>. Null otherwise.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Null for the official repository by construction, not by convention: it has no
    /// single location to configure, because each version names its own (CR-6).
    /// </para>
    /// <para>
    /// <b>Required for a Local Cache Repository, and required to name the application's
    /// own download directory.</b> CR-6 defines the Local Cache Repository as exactly
    /// that directory — one place, which is why one <see cref="IArtifactCache"/> is
    /// registered and why one type decides the cache layout (§12.6). A definition naming
    /// somewhere else describes a cache no code in this build can address, so a store
    /// refuses it with
    /// <see cref="DevServer.Core.Results.ProblemCodes.RepositoryDefinitionsCacheDirectoryUnsupported"/>
    /// rather than storing a value nothing will ever read.
    /// </para>
    /// <para>
    /// It is present rather than removed because it is what makes the file <em>say</em>
    /// where artifacts are kept; a user who opens it can see the directory instead of
    /// inferring it. Whether they should also be able to change it is a product question
    /// no approved document answers — raised as <b>CR-27</b>.
    /// </para>
    /// </remarks>
    public string? Directory { get; init; }
}

/// <summary>The repository types `06` defines for Version 1. Closed.</summary>
public enum RepositoryKind
{
    /// <summary>
    /// The shipped catalog, whose declarations name each version's vendor location.
    /// </summary>
    /// <remarks>
    /// "Official" describes the trust arrangement, not a server: the catalog and the
    /// integrity index ship with the application, and the artifacts come from the vendors
    /// (CR-6). There is no address here to point somewhere else.
    /// </remarks>
    Official = 0,

    /// <summary>Artifacts already retrieved and verified on this machine.</summary>
    /// <remarks>
    /// A location, not a trust root: an artifact taken from it is verified against the same
    /// shipped index as one taken from the network (Section 12.6).
    /// </remarks>
    LocalCache = 1,
}
