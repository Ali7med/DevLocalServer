using DevServer.Core.Domain;

namespace DevServer.Packages.Declarations;

/// <summary>
/// What a Package declares about itself, per 17-PACKAGE_DECLARATION.md.
/// </summary>
/// <remarks>
/// <para>
/// This is the shape the whole Rule 3 / Rule 4 design rests on: per-technology knowledge
/// is <em>declared data interpreted by generic code</em>, so the Core manages a generic
/// Package and nothing in it names a tool.
/// </para>
/// <para>
/// No type in this file names a tool either, and that is checked rather than trusted —
/// the conformance suite scans this assembly for tool names and fails the build on one
/// occurrence (14-SOLUTION_ARCHITECTURE.md §5.6, §3.6).
/// </para>
/// </remarks>
public sealed record PackageDeclaration
{
    public required PackageId Id { get; init; }

    /// <summary>The display name. Never used as an identifier.</summary>
    public required string Name { get; init; }

    public required PackageType Type { get; init; }

    /// <summary>
    /// Where installations go and how many may coexist, per `17` §3.1 (CR-30).
    /// </summary>
    /// <remarks>
    /// Optional in the document and <see cref="PackagePlacement.Managed"/> when absent, so
    /// every declaration written before this field existed keeps behaving exactly as it did.
    /// The permissive value is the one that has to be asked for.
    /// </remarks>
    public PackagePlacement Placement { get; init; } = PackagePlacement.Managed;

    /// <summary>
    /// Whether its first version can be typed in a terminal right away, without being made the default
    /// by hand (CR-77).
    /// </summary>
    public bool OnPath { get; init; }

    /// <summary>The files in which a project says which version it wants, the first that is there (CR-77).</summary>
    public IReadOnlyList<string> VersionFiles { get; init; } = [];

    /// <summary>Whether only the Projects that use it find its programs.</summary>
    public bool OnlyWhereUsed { get; init; }

    /// <summary>
    /// A stable code describing the package, translated at the presentation boundary.
    /// </summary>
    public string? DescriptionCode { get; init; }

    /// <summary>
    /// The revision of this declaration, recorded into the installation record so a later
    /// operation can tell that the declaration has changed since the install
    /// (14-SOLUTION_ARCHITECTURE.md §10.4).
    /// </summary>
    public required string Revision { get; init; }

    public required IReadOnlyList<DeclaredVersion> Versions { get; init; }

    /// <summary>Packages that must be present, per `17` §3.3.</summary>
    public IReadOnlyList<DeclaredDependency> DependsOn { get; init; } = [];

    /// <summary>Packages this one is known not to work alongside.</summary>
    public IReadOnlyList<DeclaredConflict> IncompatibleWith { get; init; } = [];

    public required DiscoveryDeclaration Discovery { get; init; }

    /// <summary>
    /// The operations this Package supports, keyed by <see cref="OperationName"/>.
    /// </summary>
    /// <remarks>
    /// A dictionary rather than fixed properties because a Package need not declare every
    /// operation — a tool with nothing to repair declares no repair, and the workflow
    /// reports that as an unsupported operation rather than executing an empty list and
    /// reporting success.
    /// </remarks>
    public required IReadOnlyDictionary<string, IReadOnlyList<DeclaredStep>> Operations { get; init; }

    /// <summary>
    /// What this Package suggests for the values a developer decides, keyed by placeholder
    /// name.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A suggestion, never a setting. `17` §4.2 already states in prose that one shipped
    /// Package's port "is 3307, not 3306" — a decision nothing in the format could express,
    /// so the value existed in a document and nowhere a running application could read it.
    /// A caller offering a value the user has to invent from nothing is how a developer
    /// ends up typing 3306 and colliding with what CR-13 says they probably already have.
    /// </para>
    /// <para>
    /// <b>Optional, and empty for most Packages.</b> Everything shipped that only expands
    /// an archive substitutes nothing configurable and suggests nothing, and a declaration
    /// written before this member existed keeps behaving exactly as it did.
    /// </para>
    /// <para>
    /// Keyed without braces, matching the substitution names rather than their written
    /// form: a default is a value, and <c>{port}</c> is how a step refers to one. The
    /// validator refuses a key outside the set a caller may supply — the root, the version
    /// and the data directory are the operation's own, and a default for one of them would
    /// let shipped content overrule the operation about what it is doing.
    /// </para>
    /// <para>
    /// This does not make a declaration a configuration file. `05` keeps the authoritative
    /// values in the Package's own configuration under its versioned root; what is here is
    /// the starting point that seeds one, and every value in it is replaced the moment the
    /// user states their own.
    /// </para>
    /// </remarks>
    public IReadOnlyDictionary<string, string> Defaults { get; init; } =
        new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>
    /// The values that are suggested as random text, another for every installation (CR-84). For a key
    /// that keeps others out: one that is written here would be known to everybody.
    /// </summary>
    public IReadOnlyList<string> Secrets { get; init; } = [];

    /// <summary>What kind of setting each value is, for those the declaration describes (`17` §3.18).</summary>
    public IReadOnlyDictionary<string, ValueDeclaration> Values { get; init; } =
        new Dictionary<string, ValueDeclaration>(StringComparer.Ordinal);

    /// <summary>How this Package serves one site per Project, or null when it serves none (CR-53).</summary>
    public SitesDeclaration? Sites { get; init; }

    /// <summary>Where newer versions are found, or null when only the shipped ones are known (CR-54).</summary>
    public UpdateFeed? Updates { get; init; }

    /// <summary>What makes this Package a page to open in a browser, or null (CR-56).</summary>
    public ToolDeclaration? Tool { get; init; }

    /// <summary>
    /// The path of its own page on its service's port, or null when it has none (CR-64). It serves
    /// the page itself, which is what sets it apart from <see cref="Tool"/>.
    /// </summary>
    public string? Page { get; init; }

    /// <summary>The logs it writes.</summary>
    public IReadOnlyList<LogDeclaration> Logs { get; init; } = [];

    /// <summary>The parts its settings file turns on one by one, or null.</summary>
    public ModulesDeclaration? Modules { get; init; }

    /// <summary>How it gives a local site a public address, when that is what it is for (CR-73).</summary>
    public TunnelDeclaration? Tunnel { get; init; }

    /// <summary>How its pages send what they show with dump(), when it can (CR-72).</summary>
    public DumpsDeclaration? Dumps { get; init; }

    /// <summary>How the databases inside it are listed, made, saved and loaded, or null when it holds none (CR-65).</summary>
    public DatabasesDeclaration? Databases { get; init; }

    /// <summary>
    /// The Package this is one module of. It is never listed, installed or removed by itself: it
    /// is here to have versions, a provider and something to verify it against.
    /// </summary>
    public PackageId? PartOf { get; init; }

    /// <summary>
    /// Whether it is this developer's own choice, as a debugger is, and never something a Project needs.
    /// </summary>
    public bool IsPersonal { get; init; }
}

/// <summary>The operation names a declaration may define. Closed.</summary>
public static class OperationName
{
    public const string Install = "install";
    public const string Update = "update";
    public const string Repair = "repair";
    public const string Remove = "remove";

    public static readonly IReadOnlyList<string> All = [Install, Update, Repair, Remove];
}

/// <summary>One installable version.</summary>
public sealed record DeclaredVersion
{
    /// <summary>Whether whoever makes it has stopped mending it (CR-76).</summary>
    public bool Ended { get; init; }

    public required string Version { get; init; }

    /// <summary>The artifact to retrieve, named relative to the resolved repository.</summary>
    public required string Source { get; init; }

    /// <summary>
    /// Other addresses serving the same file, tried in order when <see cref="Source"/> fails.
    /// </summary>
    public IReadOnlyList<string> Alternatives { get; init; } = [];

    /// <summary>
    /// The entry in the shipped integrity index that holds the expected hash.
    /// </summary>
    /// <remarks>
    /// A reference, never the hash itself. A declaration that supplied both the download
    /// location and its own expected hash would verify nothing — it would only confirm
    /// that the file matches what that same file said it should be (C45).
    /// </remarks>
    public required string Reference { get; init; }

    /// <summary>
    /// Further archives it is made of, unpacked over the first the same way (CR-80). For a vendor that
    /// publishes the parts, and a whole with a great deal nobody needs.
    /// </summary>
    public IReadOnlyList<DeclaredPart> Parts { get; init; } = [];
}

/// <param name="Name">What it is called in its reference.</param>
/// <param name="Reference">Its own entry in the integrity index.</param>
public sealed record DeclaredPart(string Name, string Source, string Reference);

/// <summary>
/// A Package that must be present, with an optional inclusive version range.
/// </summary>
/// <remarks>
/// Verification, not resolution: `03` asks whether the requirement is met, and does not
/// ask this application to install something the user did not choose (Rule 10). A
/// missing dependency is reported so the user can act on it.
/// </remarks>
public sealed record DeclaredDependency
{
    public required PackageId PackageId { get; init; }

    /// <summary>Lowest acceptable version, inclusive. Absent means unbounded below.</summary>
    public string? Minimum { get; init; }

    /// <summary>Highest acceptable version, inclusive. Absent means unbounded above.</summary>
    public string? Maximum { get; init; }
}

/// <summary>A Package this one is known not to work alongside.</summary>
public sealed record DeclaredConflict
{
    public required PackageId PackageId { get; init; }

    /// <summary>
    /// A stable code, never a sentence — the presentation layer chooses the wording
    /// (§17.3 rule 5), which is what lets the reason be explained in either language.
    /// </summary>
    public required string ReasonCode { get; init; }
}
