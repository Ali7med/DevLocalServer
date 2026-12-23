using DevServer.Core.Domain;

namespace DevServer.Packages.Declarations;

/// <summary>
/// One step of a declared operation.
/// </summary>
/// <remarks>
/// <para>
/// The set of kinds is <b>closed</b>, and that closure is the answer to CR-1. The three
/// shapes in 17-PACKAGE_DECLARATION.md §4 — an archive, a server that initializes its
/// own data directory before it will start, and a vendor installer — do not differ in
/// their parameters; they differ in what must physically happen. No arrangement of
/// key-value pairs makes those one operation.
/// </para>
/// <para>
/// What the closure buys: the interpreter dispatches on <see cref="Kind"/> and never on
/// identity, so adding a tool stays a data addition while adding a <em>kind</em> is a
/// visible, reviewed change (Rule 15). What it forbids: any step carrying a command line
/// or a script. That would make this file an execution engine with JSON syntax, which is
/// C47 — and it would execute with whatever privilege the application holds.
/// </para>
/// </remarks>
public abstract record DeclaredStep
{
    public abstract StepKind Kind { get; }
}

/// <summary>The closed set of step kinds (17-PACKAGE_DECLARATION.md §3.5).</summary>
public enum StepKind
{
    ExtractArchive = 0,
    RunInstaller = 1,
    EnsureDirectory = 2,
    RenderTemplate = 3,
    Invoke = 4,
    DefineService = 5,
    PlaceArtifact = 6,
}

/// <summary>Expands the retrieved artifact into the versioned root.</summary>
public sealed record ExtractArchiveStep : DeclaredStep
{
    public override StepKind Kind => StepKind.ExtractArchive;

    /// <summary>Leading path components to drop, for archives with a wrapper directory.</summary>
    public int Strip { get; init; }

    /// <summary>
    /// Folders of the archive that are not extracted, named after stripping. For a vendor that
    /// packs a second program beside the one this Package is.
    /// </summary>
    public IReadOnlyList<string> Skip { get; init; } = [];

    /// <summary>
    /// Which part of the version this unpacks instead of the Package's own artifact. Never declared: the
    /// planner adds the step for each part (CR-80).
    /// </summary>
    internal string? Addition { get; init; }
}

/// <summary>
/// Puts the retrieved artifact into the versioned root under a declared name.
/// </summary>
/// <remarks>
/// <para>
/// The seventh kind, and the shape the first six could not express: a tool distributed as
/// <em>one already-runnable file</em> rather than as an archive to expand or an installer
/// to run. <see cref="ExtractArchiveStep"/> needs a container, <see cref="RunInstallerStep"/>
/// executes what it was handed, and neither describes "this file is the tool — put it
/// where the tool goes".
/// </para>
/// <para>
/// <b>It copies; it never executes.</b> That is the whole difference from
/// <see cref="RunInstallerStep"/>, and it is why this kind is the safe way to express a
/// single-file tool: the artifact has been verified against the shipped integrity index
/// before the step runs, and after it runs it is a file inside the versioned root that
/// this application has not launched. Anything that later runs it does so through
/// <see cref="InvokeStep"/> or <see cref="DefineServiceStep"/>, both of which the
/// validator confines to the package's own root.
/// </para>
/// <para>
/// Adding it is the visible, reviewed change `17` §1 requires of a new kind rather than
/// something a declaration author could reach for — and it is recorded as such rather
/// than slipped in beside the six.
/// </para>
/// </remarks>
public sealed record PlaceArtifactStep : DeclaredStep
{
    public override StepKind Kind => StepKind.PlaceArtifact;

    /// <summary>
    /// The name of the one file wanted, when the artifact is an archive. <c>*</c> stands for the part
    /// a vendor changes with every release. Null when the artifact is the file itself.
    /// </summary>
    public string? Entry { get; init; }

    /// <summary>
    /// Where the artifact goes, relative to the versioned root.
    /// </summary>
    /// <remarks>
    /// A name and not a directory, because the retrieved file's own name is a property of
    /// the download location rather than of the package: a vendor that renames its
    /// distribution file would silently rename the tool on every machine installed after
    /// the change, and everything pointing at the old name would stop working with no
    /// declaration having changed.
    /// </remarks>
    public required string Target { get; init; }

    /// <summary>
    /// Which addition this places instead of the Package's own artifact. Never declared: the
    /// planner adds the step for a module that has to be downloaded (CR-62).
    /// </summary>
    internal string? Addition { get; init; }
}

/// <summary>Runs the retrieved artifact, after verification, as a silent installer.</summary>
public sealed record RunInstallerStep : DeclaredStep
{
    public override StepKind Kind => StepKind.RunInstaller;

    /// <summary>Arguments that make the installer silent and user-scoped.</summary>
    public required IReadOnlyList<string> Arguments { get; init; }

    /// <summary>
    /// The argument that directs the installer at the versioned root.
    /// </summary>
    /// <remarks>
    /// Separate from <see cref="Arguments"/> because it is the one argument the
    /// interpreter substitutes a resolved path into, and keeping it distinct means a
    /// declaration cannot smuggle a path into the others.
    /// </remarks>
    public required string TargetArgument { get; init; }

    /// <summary>How long the installer may take before it is stopped and reported.</summary>
    /// <remarks>
    /// Declared, and defaulted higher than every other kind, because a vendor installer is
    /// the longest and least predictable step the format has. The five-minute default that
    /// suits <see cref="InvokeStep"/> is shorter than some installers legitimately take —
    /// and a bound that is too short does not fail safely: it kills a vendor installer
    /// part-way through writing to the machine, which is the one failure this application
    /// cannot clean up after, because what it half-did is not in any record.
    /// </remarks>
    public TimeSpan Timeout { get; init; } = TimeSpan.FromMinutes(20);
}

/// <summary>Creates a directory under the package root.</summary>
public sealed record EnsureDirectoryStep : DeclaredStep
{
    public override StepKind Kind => StepKind.EnsureDirectory;

    public required string Path { get; init; }
}

/// <summary>Writes a text file from a declared template, substituting resolved values.</summary>
public sealed record RenderTemplateStep : DeclaredStep
{
    public override StepKind Kind => StepKind.RenderTemplate;

    /// <summary>The template, shipped alongside the declaration.</summary>
    public required string Template { get; init; }

    public required string Target { get; init; }

    public IReadOnlyDictionary<string, string> Values { get; init; } =
        new Dictionary<string, string>(StringComparer.Ordinal);
}

/// <summary>
/// Runs an executable this package provides.
/// </summary>
/// <remarks>
/// This is how a tool that must initialize itself before first use is expressed. The
/// executable is always inside the package's own installed root — validated, not
/// assumed — and arguments are a list, so there is no shell, nothing to escape, and
/// nothing to inject.
/// </remarks>
public sealed record InvokeStep : DeclaredStep
{
    public override StepKind Kind => StepKind.Invoke;

    /// <summary>Relative to the installed root. An absolute path is a validation error.</summary>
    public required string Executable { get; init; }

    public required IReadOnlyList<string> Arguments { get; init; }

    /// <summary>How long the step may take before it is reported and stopped.</summary>
    public TimeSpan Timeout { get; init; } = TimeSpan.FromMinutes(5);

    /// <summary>
    /// A file or folder that says the work is done already, so that the step does nothing, or null.
    /// For creating a database: a removal keeps the data, and the next installation has to use it.
    /// </summary>
    public string? Unless { get; init; }
}

/// <summary>Declares a controllable process: how to start it, and how to know it is ready.</summary>
/// <remarks>
/// <para>
/// <b>There is no <c>kind</c> here, and the absence is the point.</b> CR-34 chose one
/// generic service host over registration fields plus a kind saying whether a tool registers
/// itself, because the alternative does not solve the problem it was offered for: some tools
/// have a self-registration switch and some never will, so a declared kind ends with
/// <em>both</em> mechanisms in the solution and the difference between two tools living in a
/// code path — Rule 3 erosion by exactly the route the conformance scan exists to catch.
/// Every controllable service in this catalog is registered as one image plus arguments, and
/// no workflow ever learns that two of them differ.
/// </para>
/// <para>
/// That sentence is enforced rather than trusted:
/// <c>ServiceRegistrationConformanceTests</c> pins the members below by name, so
/// reintroducing a kind means editing a test that says why there is not one.
/// </para>
/// <para>
/// <b>Nor is there a service name.</b> It is derived by the application from identity and
/// version (<see cref="DevServer.Core.Domain.ServiceName"/>, CR-34 consequence 2), so two
/// declarations cannot collide on one and an entry stranded by a failed removal is
/// attributable by inspection.
/// </para>
/// </remarks>
public sealed record DefineServiceStep : DeclaredStep
{
    public override StepKind Kind => StepKind.DefineService;

    /// <summary>Relative to the installed root.</summary>
    public required string Executable { get; init; }

    public required IReadOnlyList<string> Arguments { get; init; }

    /// <summary>
    /// Environment variables the service process is started with, name to value.
    /// </summary>
    /// <remarks>
    /// <para>
    /// CR-42. Some tools are configured by an environment variable that no argument and no
    /// rendered <c>.ini</c> directive substitutes for — <c>php-cgi</c>'s request-recycle count
    /// is the case that raised this — so the declaration carries it as <b>data</b>, a map read
    /// by this layer, carried through the step contract and applied by the generic host to the
    /// child it launches. No tool name enters the Core or this layer to make it work: the map
    /// is opaque here, exactly as <see cref="Arguments"/> is.
    /// </para>
    /// <para>
    /// <b>It reaches the child only through the service image path.</b> The registration writes
    /// these into the image path as a closed host option, and the host sets them on the child's
    /// environment before start — arguments in, no channel. The host consults <em>no</em>
    /// ambient environment of its own, so nothing an unelevated caller can set on the service
    /// account's environment can inject one; the variables are the declaration's and only the
    /// declaration's.
    /// </para>
    /// <para>
    /// Empty when the declaration states none, which is every service in the shipped catalog
    /// but one. Adding it is a data addition and not a new member's worth of mechanism, which
    /// is why <c>ServiceRegistrationConformanceTests</c> names it alongside the others rather
    /// than treating its arrival as a second registration path.
    /// </para>
    /// </remarks>
    public IReadOnlyDictionary<string, string> Environment { get; init; } =
        new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>
    /// The folder it is started in, or nothing for the installed root. For a tool that cannot be given a
    /// path with a space in it: it is started in its data folder and told to use the folder it is in (CR-81).
    /// </summary>
    public string WorkingDirectory { get; init; } = string.Empty;

    /// <summary>
    /// What the Services applet shows, or nothing to use the Package's own display name.
    /// </summary>
    /// <remarks>
    /// Optional rather than required, because for a Package declaring one service the answer
    /// is already in the declaration's <c>name</c> and repeating it would be a second place
    /// for it to be wrong. It earns its place the moment a Package declares two services,
    /// where one name appearing twice in the operating system's own list would identify
    /// neither of them.
    /// </remarks>
    public string DisplayName { get; init; } = string.Empty;

    /// <summary>
    /// When Windows starts it. <see cref="ServiceStartType.Manual"/> when unstated.
    /// </summary>
    /// <remarks>
    /// The silent default is the one under which nothing happens until somebody asks, which
    /// is CR-16 rather than a preference.
    /// </remarks>
    public ServiceStartType StartType { get; init; } = ServiceStartType.Manual;

    /// <summary>Which built-in account it runs as.</summary>
    /// <remarks>
    /// <see cref="ServiceAccount.LocalSystem"/> when unstated — the only one that can reach a
    /// data directory under the user's own profile, and the reason CR-36 is raised rather
    /// than answered here.
    /// </remarks>
    public ServiceAccount Account { get; init; } = ServiceAccount.LocalSystem;

    /// <summary>
    /// How the application knows the service is actually serving.
    /// </summary>
    /// <remarks>
    /// A started process is not a ready service. Without a readiness check the
    /// application would report Running the moment the process exists, and a Project
    /// start would proceed against a database that has not finished opening its files.
    /// </remarks>
    public required ReadinessDeclaration Readiness { get; init; }
}

/// <summary>How readiness is observed.</summary>
public sealed record ReadinessDeclaration
{
    public required ReadinessKind Kind { get; init; }

    /// <summary>The port to observe, when the kind is <see cref="ReadinessKind.Port"/>.</summary>
    public string? Port { get; init; }

    public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(30);
}

/// <summary>The closed set of readiness checks.</summary>
public enum ReadinessKind
{
    /// <summary>The process started and stayed running. The weakest signal.</summary>
    ProcessAlive = 0,

    /// <summary>Something is accepting connections on the declared port.</summary>
    Port = 1,
}
