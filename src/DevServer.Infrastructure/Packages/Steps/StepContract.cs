namespace DevServer.Infrastructure.Packages.Steps;

/// <summary>
/// The kind names this executor answers to.
/// </summary>
/// <remarks>
/// <para>
/// The names are the ones 17-PACKAGE_DECLARATION.md §3.5 prints and the shipped
/// declarations use, spelled identically. The set is closed: seven entries, and an eighth
/// kind is a reviewed change to the format rather than a value someone can put in a
/// declaration (Rule 15). <see cref="PlaceArtifact"/> is what that review looks like when
/// it happens — it was added for a tool distributed as a single already-runnable file,
/// which none of the original six could express.
/// </para>
/// <para>
/// Matching is case-insensitive. Casing is not the closure the rule protects — the
/// membership is — and a resolver that spelled a kind from an enumeration name rather
/// than from the declaration text would otherwise turn a correct Package into an
/// unknown-kind failure at the point of install.
/// </para>
/// </remarks>
internal static class StepKinds
{
    /// <summary>Expands the retrieved artifact into the versioned root.</summary>
    internal const string ExtractArchive = "extractArchive";

    /// <summary>Puts the retrieved artifact into the versioned root under a declared name.</summary>
    internal const string PlaceArtifact = "placeArtifact";

    /// <summary>Runs the retrieved artifact, after verification, as a silent installer.</summary>
    internal const string RunInstaller = "runInstaller";

    /// <summary>Creates a directory inside the boundary the step was given.</summary>
    internal const string EnsureDirectory = "ensureDirectory";

    /// <summary>Writes a text file from a shipped template.</summary>
    internal const string RenderTemplate = "renderTemplate";

    /// <summary>Runs an executable the Package itself provides.</summary>
    internal const string Invoke = "invoke";

    /// <summary>Records how a controllable process is started and observed.</summary>
    internal const string DefineService = "defineService";
}

/// <summary>
/// The parameter names a resolved step carries, per kind.
/// </summary>
/// <remarks>
/// <para>
/// These are the declaration's own names (`17` §3.5) wherever the declaration has one:
/// <c>strip</c>, <c>path</c>, <c>template</c>, <c>target</c>, <c>executable</c>. Keeping
/// the spelling identical means a reader can hold the JSON and this file side by side and
/// see the same words, which is the only thing stopping the two from drifting — nothing
/// in the type system connects them, because <c>ResolvedStep.Parameters</c> is a string
/// dictionary by design (C2 keeps the Core from referencing the Package layer).
/// </para>
/// <para>
/// Four names have no counterpart in the declaration and are supplied by resolution:
/// <see cref="Root"/>, <see cref="Archive"/>, <see cref="Artifact"/> and
/// <see cref="Installer"/>. The declaration
/// cannot carry them — the artifact's location and the versioned root are properties of
/// the operation, not of the Package — and §3.5 rule 3 forbids a declaration from
/// naming values outside the fixed substitution set.
/// </para>
/// </remarks>
internal static class StepParameters
{
    /// <summary>
    /// The boundary every path this step writes must remain inside.
    /// </summary>
    /// <remarks>
    /// Supplied per step rather than assumed to be the versioned root, because it is not
    /// always the versioned root. The shipped MariaDB declaration runs
    /// <c>ensureDirectory {dataDir}</c>, and CR-14 rule 2 puts the data directory
    /// <em>outside</em> the root so removal cannot take the user's databases with it. An
    /// executor that hard-coded the versioned root as the boundary would refuse the step
    /// the catalog actually ships. Which boundary applies is a decision, and decisions
    /// belong to the workflow (§5.7); this enforces whichever one it is handed.
    /// </remarks>
    internal const string Root = "root";

    /// <summary>The installed root an update replaces, whose user settings are carried on.</summary>
    internal const string PreviousRoot = "previousRoot";

    /// <summary>The absolute path of the retrieved, already verified archive.</summary>
    internal const string Archive = "archive";

    /// <summary>
    /// The absolute path of the retrieved, already verified artifact, for a step that
    /// copies it rather than expanding or running it.
    /// </summary>
    /// <remarks>
    /// A third name for the same downloaded file, beside <see cref="Archive"/> and
    /// <see cref="Installer"/>, and named for what the step does with it rather than
    /// shared. Reusing one name would make a step's parameters stop saying what kind of
    /// thing the step expects, and the executor reads them by name.
    /// </remarks>
    internal const string Artifact = "artifact";

    internal const string Entry = "entry";

    /// <summary>Leading path components to drop from each archive entry.</summary>
    internal const string Strip = "strip";

    /// <summary>Folders to leave in the archive, separated by a character no file name may hold.</summary>
    internal const string Skip = "skip";

    /// <summary>The absolute path of the retrieved, already verified installer.</summary>
    internal const string Installer = "installer";

    /// <summary>The directory to create.</summary>
    internal const string Path = "path";

    /// <summary>The shipped template's name. Never a path.</summary>
    internal const string Template = "template";

    /// <summary>The file to write.</summary>
    internal const string Target = "target";

    /// <summary>
    /// Prefix under which the declaration's <c>values</c> map arrives.
    /// </summary>
    /// <remarks>
    /// Flattened with a prefix because <c>ResolvedStep.Parameters</c> is one level deep.
    /// The prefix keeps a declared value named <c>root</c> or <c>target</c> from colliding
    /// with the step's own parameters — without it, a template value could quietly
    /// redirect the file the step writes.
    /// </remarks>
    internal const string ValuePrefix = "values.";

    /// <summary>The executable to run, or to record as a service's process.</summary>
    internal const string Executable = "executable";

    /// <summary>What says the work is done already. Absent for a step that always runs.</summary>
    internal const string Unless = "unless";

    /// <summary>The folder it is started in. Absent when that is the installed root (CR-81).</summary>
    internal const string ServiceWorkingDirectory = "service.workingDirectory";

    /// <summary>What the Services applet shows. Absent when the declaration states none.</summary>
    internal const string ServiceDisplayName = "service.displayName";

    /// <summary>When Windows starts the service, as a <see cref="Core.Domain.ServiceStartType"/> name.</summary>
    internal const string ServiceStartType = "service.startType";

    /// <summary>Which built-in account it runs as, as a <see cref="Core.Domain.ServiceAccount"/> name.</summary>
    internal const string ServiceAccount = "service.account";

    /// <summary>How readiness is observed: <c>processAlive</c> or <c>port</c>.</summary>
    internal const string ReadinessKind = "readiness.kind";

    /// <summary>The port readiness observes, when the kind is <c>port</c>.</summary>
    internal const string ReadinessPort = "readiness.port";

    /// <summary>How long readiness may take, as a <c>TimeSpan</c>.</summary>
    internal const string ReadinessTimeout = "readiness.timeout";

    /// <summary>
    /// Prefix under which a service's declared environment map arrives (CR-42).
    /// </summary>
    /// <remarks>
    /// The executor's spelling of the resolver's <c>EnvironmentPrefix</c>. Kept identical by
    /// hand and by <c>StepVocabularyTests</c>, exactly as <see cref="ValuePrefix"/> is —
    /// nothing in the type system connects the two, so the words are compared in a test that
    /// fails the build if they drift.
    /// </remarks>
    internal const string EnvironmentPrefix = "environment.";

    /// <summary>What <see cref="ModuleLines"/> needs to turn names into lines.</summary>
    internal const string ModulesPrefix = "modules.";
}
