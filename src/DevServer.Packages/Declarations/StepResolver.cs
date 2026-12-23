using DevServer.Core.Abstractions;
using DevServer.Core.Results;

namespace DevServer.Packages.Declarations;

/// <summary>
/// Turns declared steps into resolved ones: every placeholder substituted, every path
/// absolute, ready for an executor that understands none of this.
/// </summary>
/// <remarks>
/// <para>
/// This is the seam Rule 3 is built on. Everything above it works with a generic
/// <see cref="ResolvedStep"/>; everything below it — the declaration format, the
/// placeholder vocabulary, which parameter a kind carries — lives here and nowhere else.
/// Without it the Core would have to read declarations, and the technology-independence
/// the whole architecture rests on would be a comment rather than a boundary.
/// </para>
/// <para>
/// Resolution happens before execution, deliberately (`14` §5.4). An executor handed a
/// raw declaration would resolve <c>{root}</c> itself, which puts path construction in
/// the layer least able to validate it and gives every executor its own chance to get
/// containment wrong. Here there is one place to get it right.
/// </para>
/// <para>
/// <b>An unresolved placeholder is a failure, not text.</b> Passing <c>{port}</c>
/// through would write the literal characters into a configuration file and produce a
/// first-start failure pointing nowhere near the cause — a class of defect that costs
/// hours precisely because the evidence looks like a problem with the tool.
/// </para>
/// </remarks>
public static class StepResolver
{
    /// <summary>
    /// The kind names, spelled as `17` §3.5 prints them and the executor expects them.
    /// </summary>
    /// <remarks>
    /// Duplicated rather than shared, because C2 keeps the Core from referencing this
    /// project and the executor lives in a third. Nothing in the type system connects the
    /// two spellings — so the conformance suite compares them instead, and fails the build
    /// if they ever drift.
    /// </remarks>
    public static class Kinds
    {
        public const string ExtractArchive = "extractArchive";
        public const string PlaceArtifact = "placeArtifact";
        public const string RunInstaller = "runInstaller";
        public const string EnsureDirectory = "ensureDirectory";
        public const string RenderTemplate = "renderTemplate";
        public const string Invoke = "invoke";
        public const string DefineService = "defineService";
    }

    /// <summary>The parameter names a resolved step carries. Same reasoning as
    /// <see cref="Kinds"/>.</summary>
    public static class Parameters
    {
        public const string Root = "root";
        public const string PreviousRoot = "previousRoot";
        public const string Archive = "archive";
        public const string Artifact = "artifact";

        /// <summary>The name of the one file to take out of the artifact, when that is an archive.</summary>
        public const string Entry = "entry";
        public const string Strip = "strip";

        /// <summary>Folders left in the archive, separated by a character no file name may hold.</summary>
        public const string Skip = "skip";
        public const string Installer = "installer";
        public const string Path = "path";
        public const string Template = "template";
        public const string Target = "target";
        public const string ValuePrefix = "values.";
        public const string Executable = "executable";
        public const string Unless = "unless";
        public const string ServiceWorkingDirectory = "service.workingDirectory";
        public const string ServiceDisplayName = "service.displayName";
        public const string ServiceStartType = "service.startType";
        public const string ServiceAccount = "service.account";
        public const string ReadinessKind = "readiness.kind";
        public const string ReadinessPort = "readiness.port";
        public const string ReadinessTimeout = "readiness.timeout";

        /// <summary>
        /// Prefix under which a service's declared <c>environment</c> map arrives (CR-42).
        /// </summary>
        /// <remarks>
        /// Flattened with a prefix for the same reason <see cref="ValuePrefix"/> is: a
        /// <see cref="ResolvedStep"/> carries one level of parameters, and a variable named
        /// <c>root</c> or <c>executable</c> must not collide with the step's own parameters.
        /// Nothing here interprets the names on the far side of the prefix — they are the
        /// tool's, and this layer stays free of tool knowledge.
        /// </remarks>
        public const string EnvironmentPrefix = "environment.";

        /// <summary>
        /// How the names in one template value become the lines that turn modules on. The executor
        /// writes them, because which files are there is only known once the archive is out.
        /// </summary>
        public const string ModulesPrefix = "modules.";
    }

    /// <summary>
    /// The name this resolver gives a parsed kind.
    /// </summary>
    /// <remarks>
    /// Public because planning and resolution now happen at two different moments — an
    /// install is described to the user before its artifact exists and resolved after — and
    /// both descriptions must use the same words. A planner that spelled the kinds itself
    /// would be the second spelling this file's <see cref="Kinds"/> documentation warns
    /// about, with nothing in the type system connecting the two.
    /// </remarks>
    public static string NameOf(StepKind kind) => kind switch
    {
        StepKind.ExtractArchive => Kinds.ExtractArchive,
        StepKind.PlaceArtifact => Kinds.PlaceArtifact,
        StepKind.RunInstaller => Kinds.RunInstaller,
        StepKind.EnsureDirectory => Kinds.EnsureDirectory,
        StepKind.RenderTemplate => Kinds.RenderTemplate,
        StepKind.Invoke => Kinds.Invoke,
        StepKind.DefineService => Kinds.DefineService,

        // Unreachable while the set is closed. Answered with the enum's own name rather
        // than thrown on, so a kind added and forgotten here produces a label that fails
        // the plan-against-steps check visibly instead of taking down the planner.
        _ => kind.ToString(),
    };

    /// <summary>Whether carrying a kind out changes the environment.</summary>
    /// <remarks>
    /// Only <see cref="StepKind.DefineService"/> does not: recording a definition changes
    /// nothing on the machine. It drives whether the operation needs approval at all (C23),
    /// so an operation that only defined a service must not ask the user to approve an
    /// effect that does not occur — and the answer has to be available while planning,
    /// before any step can be resolved.
    /// </remarks>
    public static bool ModifiesEnvironment(StepKind kind) => kind != StepKind.DefineService;

    /// <summary>Whether carrying a kind out requires the retrieved artifact.</summary>
    /// <remarks>
    /// <para>
    /// The kinds that act on the downloaded file, and the same ones that report
    /// <see cref="ProblemCodes.StepArtifactMissing"/> below when handed none. Stated once,
    /// here, because CR-28 gives the answer a second reader: a planner has to know
    /// <em>before</em> the operation runs whether it will need to retrieve, so that a
    /// repair whose steps need no archive downloads nothing and a repair whose steps do can
    /// name the retrieval in its approval.
    /// </para>
    /// <para>
    /// Derived from the kind rather than from a list held by the planner, so the day a
    /// seventh kind consumes the artifact there is one place that decides — not two, one of
    /// which would go on planning a retrieval-free operation that then fails at resolution
    /// with the environment already approved.
    /// </para>
    /// </remarks>
    public static bool NeedsArtifact(StepKind kind) =>
        kind is StepKind.ExtractArchive or StepKind.RunInstaller or StepKind.PlaceArtifact;

    /// <summary>The steps that carry a changed setting: the files rendered from it, and the service.</summary>
    public static IReadOnlyList<DeclaredStep> SettingsOf(IReadOnlyList<DeclaredStep> steps) =>
        [.. steps.Where(step => step.Kind is StepKind.EnsureDirectory or StepKind.RenderTemplate or StepKind.DefineService)];

    /// <summary>
    /// Resolves every step of one operation, or reports why it could not.
    /// </summary>
    /// <remarks>
    /// All steps or none. A partially resolved operation would run its first few steps and
    /// then stop on the one whose value was missing, leaving the environment changed for a
    /// reason that was knowable before anything started.
    /// </remarks>
    public static OperationResult<IReadOnlyList<ResolvedStep>> Resolve(
        IReadOnlyList<DeclaredStep> steps,
        StepResolutionContext context)
    {
        ArgumentNullException.ThrowIfNull(steps);
        ArgumentNullException.ThrowIfNull(context);

        var resolved = new List<ResolvedStep>(steps.Count);
        var problems = new List<Problem>();

        for (var index = 0; index < steps.Count; index++)
        {
            var step = ResolveOne(steps[index], index, context, problems);

            if (step is not null)
            {
                resolved.Add(step);
            }
        }

        return problems.Count > 0
            ? OperationResult<IReadOnlyList<ResolvedStep>>.Failure([.. problems])
            : OperationResult<IReadOnlyList<ResolvedStep>>.Success(resolved);
    }

    private static ResolvedStep? ResolveOne(
        DeclaredStep step,
        int index,
        StepResolutionContext context,
        List<Problem> problems) => step switch
        {
            ExtractArchiveStep archive => ResolveExtract(archive, index, context, problems),
            PlaceArtifactStep place => ResolvePlaceArtifact(place, index, context, problems),
            RunInstallerStep installer => ResolveInstaller(installer, index, context, problems),
            EnsureDirectoryStep directory => ResolveEnsureDirectory(directory, index, context, problems),
            RenderTemplateStep template => ResolveTemplate(template, index, context, problems),
            InvokeStep invoke => ResolveInvoke(invoke, index, context, problems),
            DefineServiceStep service => ResolveService(service, index, context, problems),

            // Unreachable while the set is closed, and reported rather than ignored
            // anyway: a kind added to the format and forgotten here would otherwise be
            // silently dropped, installing a Package while omitting a step it required.
            _ => Report(problems, ProblemCodes.StepKindNotResolvable, context, step.Kind.ToString()),
        };

    private static ResolvedStep? ResolveExtract(
        ExtractArchiveStep step,
        int index,
        StepResolutionContext context,
        List<Problem> problems)
    {
        var artifact = step.Addition is { } addition ? context.AdditionPaths.GetValueOrDefault(addition) : context.ArtifactPath;

        if (artifact is null)
        {
            // The artifact is retrieved by the operation, not named by the declaration.
            // Reaching here without one means the workflow ordered retrieval after the
            // steps, which would extract nothing and report success.
            return Report(problems, ProblemCodes.StepArtifactMissing, context, Kinds.ExtractArchive);
        }

        return new ResolvedStep
        {
            Kind = Kinds.ExtractArchive,
            Label = Label(index, Kinds.ExtractArchive),
            Parameters = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                [Parameters.Root] = context.VersionedRoot,
                [Parameters.Archive] = artifact,
                [Parameters.Strip] = step.Strip.ToString(System.Globalization.CultureInfo.InvariantCulture),
                [Parameters.Skip] = string.Join('|', step.Skip),
            },
        };
    }

    /// <summary>Resolves where the retrieved file is to be put.</summary>
    /// <remarks>
    /// The target is joined here rather than by the executor, for the same reason
    /// <see cref="ResolveInvoke"/> joins an executable: the declaration guarantees a
    /// relative path and the validator has enforced it, so this is the last point at which
    /// both halves are known to be trustworthy together. The executor still checks
    /// containment against the root it is handed — resolution is code, and a check that
    /// stopped at validation would be trusting it.
    /// </remarks>
    private static ResolvedStep? ResolvePlaceArtifact(
        PlaceArtifactStep step,
        int index,
        StepResolutionContext context,
        List<Problem> problems)
    {
        var artifact = step.Addition is { } addition
            ? context.AdditionPaths.GetValueOrDefault(addition)
            : context.ArtifactPath;

        if (artifact is null)
        {
            return Report(problems, ProblemCodes.StepArtifactMissing, context, Kinds.PlaceArtifact);
        }

        if (!TrySubstitute(step.Target, context, out var target, problems))
        {
            return null;
        }

        var parameters = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [Parameters.Root] = context.VersionedRoot,
            [Parameters.Artifact] = artifact,
            [Parameters.Target] = System.IO.Path.Combine(context.VersionedRoot, target),
        };

        if (step.Entry is { } entry)
        {
            parameters[Parameters.Entry] = entry;
        }

        return new ResolvedStep
        {
            Kind = Kinds.PlaceArtifact,
            Label = Label(index, Kinds.PlaceArtifact),
            Parameters = parameters,
        };
    }

    private static ResolvedStep? ResolveInstaller(
        RunInstallerStep step,
        int index,
        StepResolutionContext context,
        List<Problem> problems)
    {
        if (context.ArtifactPath is null)
        {
            return Report(problems, ProblemCodes.StepArtifactMissing, context, Kinds.RunInstaller);
        }

        // The target argument goes last and is substituted separately from the rest, so a
        // declaration cannot smuggle a path into an argument that was never meant to carry
        // one. The validator already requires it to contain {root}.
        var arguments = new List<string>(step.Arguments.Count + 1);

        if (!TrySubstituteAll(step.Arguments, context, arguments, problems)
            || !TrySubstitute(step.TargetArgument, context, out var target, problems))
        {
            return null;
        }

        arguments.Add(target);

        return new ResolvedStep
        {
            Kind = Kinds.RunInstaller,
            Label = Label(index, Kinds.RunInstaller),
            Parameters = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                [Parameters.Root] = context.VersionedRoot,
                [Parameters.Installer] = context.ArtifactPath,
            },
            Arguments = arguments,

            // A vendor installer is the longest and least predictable step in the format,
            // and the five-minute default is shorter than some of them legitimately take.
            // `17` §3.5 now declares a timeout for this kind for exactly that reason.
            Timeout = step.Timeout,
        };
    }

    private static ResolvedStep? ResolveEnsureDirectory(
        EnsureDirectoryStep step,
        int index,
        StepResolutionContext context,
        List<Problem> problems)
    {
        if (!TrySubstitute(step.Path, context, out var path, problems))
        {
            return null;
        }

        // The boundary is the directory's own resolved parent, not the versioned root.
        // The shipped MariaDB declaration creates {dataDir}, which CR-14 rule 2 puts
        // outside the root so removal cannot take the user's databases with it — a
        // resolver that always handed the versioned root would refuse the step the catalog
        // actually ships.
        var boundary = path.StartsWith(context.VersionedRoot, StringComparison.OrdinalIgnoreCase)
            ? context.VersionedRoot
            : path;

        return new ResolvedStep
        {
            Kind = Kinds.EnsureDirectory,
            Label = Label(index, Kinds.EnsureDirectory),
            Parameters = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                [Parameters.Root] = boundary,
                [Parameters.Path] = path,
            },
        };
    }

    private static ResolvedStep? ResolveTemplate(
        RenderTemplateStep step,
        int index,
        StepResolutionContext context,
        List<Problem> problems)
    {
        if (!TrySubstitute(step.Target, context, out var target, problems))
        {
            return null;
        }

        var parameters = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [Parameters.Root] = context.VersionedRoot,
            [Parameters.Template] = step.Template,
            [Parameters.Target] = target,
        };

        if (context.PreviousRoot is { } previousRoot)
        {
            parameters[Parameters.PreviousRoot] = previousRoot;
        }

        foreach (var (name, value) in step.Values)
        {
            if (!TrySubstitute(value, context, out var resolved, problems))
            {
                return null;
            }

            // Prefixed, so a declared value named "root" or "target" cannot collide with
            // the step's own parameters and quietly redirect the file being written.
            parameters[Parameters.ValuePrefix + name] = Portable(resolved);
        }

        if (context.Modules is { } modules && step.Values.ContainsKey(modules.Lines))
        {
            parameters[Parameters.ModulesPrefix + "lines"] = modules.Lines;
            parameters[Parameters.ModulesPrefix + "folder"] = System.IO.Path.Combine(context.VersionedRoot, modules.Folder);
            parameters[Parameters.ModulesPrefix + "prefix"] = modules.Prefix;
            parameters[Parameters.ModulesPrefix + "suffix"] = modules.Suffix;
            parameters[Parameters.ModulesPrefix + "setting"] = modules.Setting;
            parameters[Parameters.ModulesPrefix + "core"] = string.Join(',', modules.Core);
            parameters[Parameters.ModulesPrefix + "coreSetting"] = modules.CoreSetting;
        }

        return new ResolvedStep
        {
            Kind = Kinds.RenderTemplate,
            Label = Label(index, Kinds.RenderTemplate),
            Parameters = parameters,
        };
    }

    /// <summary>
    /// Rewrites a value bound for a configuration file in the portable spelling.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Found by driving a real installation, 2026-08-02, and it made nginx unusable for
    /// every user.</b> A rendered value is written into another program's configuration
    /// language, and every language a shipped template is written in gives the backslash a
    /// meaning of its own inside a quoted string. nginx resolved
    /// <c>"...\packages\nginx\1.31.3/conf/mime.types"</c> to a path whose
    /// <c>\n</c> had become a line break — <c>packages</c>, a newline, then <c>ginx</c> — and
    /// refused to start. The versioned root of this Package always contains
    /// <c>\nginx</c>, so the failure was not a corner case: it was every installation, on
    /// every machine. Apache is stricter still and documents forward slashes as the only
    /// spelling it accepts; MySQL and MariaDB say the same of <c>datadir</c>.
    /// </para>
    /// <para>
    /// Rewritten here rather than escaped in each template, because escaping is per
    /// language — <c>\\</c> for nginx, something else for the next one — and a template
    /// author cannot escape a value they never see. The forward slash needs no escape in
    /// any of them and is accepted by Windows itself, so one spelling is correct
    /// everywhere. The shipped templates already assumed it: every one of them writes
    /// <c>"{root}/logs/error.log"</c> with the separator it appends spelled this way.
    /// </para>
    /// <para>
    /// Confined to <see cref="Parameters.ValuePrefix"/> values, which are the only strings
    /// that reach a configuration file. A step's own <c>root</c>, <c>target</c>,
    /// <c>archive</c> and <c>executable</c> are filesystem paths handed to the operating
    /// system and are left exactly as they were derived.
    /// </para>
    /// </remarks>
    private static string Portable(string value) =>
        value.Replace('\\', '/');

    private static ResolvedStep? ResolveInvoke(
        InvokeStep step,
        int index,
        StepResolutionContext context,
        List<Problem> problems)
    {
        var arguments = new List<string>(step.Arguments.Count);

        if (!TrySubstituteAll(step.Arguments, context, arguments, problems))
        {
            return null;
        }

        var parameters = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [Parameters.Root] = context.VersionedRoot,

            // Combined here rather than by the executor: the declaration guarantees a
            // relative path and the validator enforces it, so this is the last point
            // at which both halves are known to be trustworthy together.
            [Parameters.Executable] = System.IO.Path.Combine(context.VersionedRoot, step.Executable),
        };

        if (step.Unless is { } declared)
        {
            if (!TrySubstitute(declared, context, out var unless, problems))
            {
                return null;
            }

            parameters[Parameters.Unless] = unless;
        }

        return new ResolvedStep
        {
            Kind = Kinds.Invoke,
            Label = Label(index, Kinds.Invoke),
            Parameters = parameters,
            Arguments = arguments,
            Timeout = step.Timeout,
        };
    }

    private static ResolvedStep? ResolveService(
        DefineServiceStep step,
        int index,
        StepResolutionContext context,
        List<Problem> problems)
    {
        var arguments = new List<string>(step.Arguments.Count);

        if (!TrySubstituteAll(step.Arguments, context, arguments, problems))
        {
            return null;
        }

        var parameters = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [Parameters.Root] = context.VersionedRoot,
            [Parameters.Executable] = System.IO.Path.Combine(context.VersionedRoot, step.Executable),

            // The registration facts CR-3(c) named, carried through so that the definition a
            // restore point captures (`17` §3.5 rule 9) is the whole definition. A capture
            // that held the executable and not the start type would restore a service that
            // runs the right tool under a policy the user did not choose — which reads as
            // correct until the next boot.
            [Parameters.ServiceStartType] = step.StartType.ToString(),
            [Parameters.ServiceAccount] = step.Account.ToString(),
            [Parameters.ReadinessKind] = step.Readiness.Kind == ReadinessKind.Port ? "port" : "processAlive",
            [Parameters.ReadinessTimeout] = step.Readiness.Timeout.ToString(),
        };

        if (step.WorkingDirectory.Length > 0)
        {
            if (!TrySubstitute(step.WorkingDirectory, context, out var workingDirectory, problems))
            {
                return null;
            }

            parameters[Parameters.ServiceWorkingDirectory] = workingDirectory;
        }

        // Emitted only when the declaration states one. An empty parameter would be a
        // display name of no characters rather than the absence of one, and the fallback to
        // the Package's own name belongs where the declaration is readable.
        if (step.DisplayName.Length > 0)
        {
            parameters[Parameters.ServiceDisplayName] = step.DisplayName;
        }

        if (step.Readiness.Port is not null)
        {
            if (!TrySubstitute(step.Readiness.Port, context, out var port, problems))
            {
                return null;
            }

            parameters[Parameters.ReadinessPort] = port;
        }

        // The declared environment (CR-42), each value substituted the way an argument is —
        // so {port} works in a variable exactly as it does in an argument — and prefixed so a
        // variable named for one of the step's own parameters cannot overwrite it. Not run
        // through Portable: these are process-environment values, not paths written into a
        // configuration file, so the backslash rewrite that ValuePrefix values get would
        // corrupt a Windows path an author legitimately put in one.
        foreach (var (name, value) in step.Environment)
        {
            if (!TrySubstitute(value, context, out var resolved, problems))
            {
                return null;
            }

            parameters[Parameters.EnvironmentPrefix + name] = resolved;
        }

        return new ResolvedStep
        {
            Kind = Kinds.DefineService,
            Label = Label(index, Kinds.DefineService),
            Parameters = parameters,
            Arguments = arguments,

            // Recording a definition changes nothing on the machine. Marked so, because
            // ModifiesEnvironment drives whether the operation needs approval and a restore
            // point — and an operation that only defined a service would otherwise ask the
            // user to approve an effect that does not occur (C23).
            ModifiesEnvironment = false,
        };
    }

    // ---- substitution ----

    private static bool TrySubstituteAll(
        IReadOnlyList<string> values,
        StepResolutionContext context,
        List<string> into,
        List<Problem> problems)
    {
        foreach (var value in values)
        {
            if (!TrySubstitute(value, context, out var resolved, problems))
            {
                return false;
            }

            into.Add(resolved);
        }

        return true;
    }

    /// <summary>
    /// Replaces every <c>{placeholder}</c>, or reports the first one it cannot.
    /// </summary>
    /// <remarks>
    /// The validator has already rejected placeholder <em>names</em> outside the known
    /// set, so anything unresolved here is a value the operation did not supply — a
    /// Package that declares <c>{port}</c> installed without one, for instance. That is a
    /// caller defect, and reporting it is what stops it becoming a literal brace in a
    /// configuration file.
    /// </remarks>
    private static bool TrySubstitute(
        string value,
        StepResolutionContext context,
        out string resolved,
        List<Problem> problems)
    {
        resolved = value;

        foreach (var (name, replacement) in context.Values)
        {
            resolved = resolved.Replace("{" + name + "}", replacement, StringComparison.Ordinal);
        }

        var open = resolved.IndexOf('{', StringComparison.Ordinal);

        if (open < 0)
        {
            return true;
        }

        var close = resolved.IndexOf('}', open);
        var placeholder = close > open ? resolved[open..(close + 1)] : resolved[open..];

        problems.Add(Problem.Error(ProblemCodes.StepValueUnresolved, context.Component, placeholder));
        return false;
    }

    private static ResolvedStep? Report(
        List<Problem> problems,
        string code,
        StepResolutionContext context,
        string detail)
    {
        problems.Add(Problem.Error(code, context.Component, detail));
        return null;
    }

    /// <summary>
    /// A stable label naming the step's position and kind.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Position included because a declaration may run the same kind twice, and Rule 13's
    /// partial-completion report has to say <em>which</em> of them completed. Two steps
    /// sharing a label would produce a report the user cannot act on.
    /// </para>
    /// <para>
    /// Public because a plan built before retrieval and the steps resolved after it must
    /// carry the same labels: that identity is what lets the pipeline confirm the work it
    /// is about to run is the work the user approved. One rule, in one place — two rules
    /// would drift, and the drift would surface as an operation refusing itself.
    /// </para>
    /// </remarks>
    public static string Label(int index, string kind) =>
        string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{index + 1}:{kind}");
}

/// <summary>What resolution needs that the declaration cannot carry.</summary>
/// <remarks>
/// These are properties of the <em>operation</em>, not of the Package: where this version
/// is being installed, where its artifact landed, which port the user chose. `17` §3.5
/// rule 3 forbids a declaration from naming values outside the fixed substitution set for
/// exactly this reason — a declaration that could invent substitution names would be a
/// language, and the format is deliberately not one.
/// </remarks>
public sealed record StepResolutionContext
{
    /// <summary>The installed root an update replaces, or null for every other operation.</summary>
    public string? PreviousRoot { get; init; }

    /// <summary>The versioned root this operation targets, absolute.</summary>
    public required string VersionedRoot { get; init; }

    /// <summary>
    /// The retrieved, already verified artifact. Null for an operation that retrieves none.
    /// </summary>
    /// <remarks>
    /// Null is legitimate — repair and remove do not download anything — and a step that
    /// needs it reports its absence rather than proceeding without it.
    /// </remarks>
    public string? ArtifactPath { get; init; }

    /// <summary>
    /// The substitution values, keyed <em>without</em> braces: <c>root</c>, <c>dataDir</c>,
    /// <c>version</c>, <c>port</c>.
    /// </summary>
    /// <summary>Where each downloaded addition is, by its integrity reference.</summary>
    public IReadOnlyDictionary<string, string> AdditionPaths { get; init; } =
        new Dictionary<string, string>(StringComparer.Ordinal);

    public ModulesDeclaration? Modules { get; init; }

    public required IReadOnlyDictionary<string, string> Values { get; init; }

    /// <summary>The Package this concerns, for reporting.</summary>
    public required string Component { get; init; }
}
