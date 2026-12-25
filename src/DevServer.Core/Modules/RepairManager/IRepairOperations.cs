using DevServer.Core.Abstractions;
using DevServer.Core.Modules.HealthManager;

// The Package Manager's vocabulary, for the one thing this module hands it that it does not
// interpret: the declared repair work. `02` draws Repair Manager → Package Manager, and
// restating that request shape here would be a second description of it (§6.14 rule 3a).
using DevServer.Core.Modules.PackageManager;
using DevServer.Core.Modules.ServiceManager;
using DevServer.Core.Results;

namespace DevServer.Core.Modules.RepairManager;

/// <summary>
/// The Repair Manager's published contract: fix one reported finding, or say why not.
/// </summary>
/// <remarks>
/// <para>
/// One method, because `07` describes one thing: a repair restricted to the components
/// related to the reported issue, approved before it runs and verified after. Splitting
/// that into "prepare" and "apply" would make it possible to reach the second without the
/// first, and the first is where the approval lives.
/// </para>
/// <para>
/// The finding is passed in rather than re-derived. The user approved <em>that</em>
/// finding; a repair that re-ran detection and acted on whatever it found this time would
/// be acting outside what was approved.
/// </para>
/// </remarks>
public interface IRepairOperations
{
    /// <summary>
    /// Repairs one finding: approve, capture, repair, verify, and restore if it failed.
    /// </summary>
    /// <remarks>
    /// Never throws for a refusal, an unsupported finding, or a repair that did not work.
    /// All three are outcomes the caller must react to, and a result it can inspect is
    /// what makes reacting possible (`14` §17.3).
    /// </remarks>
    Task<RepairOutcome> RepairAsync(
        RepairCommand command,
        CancellationToken cancellationToken = default);
}

/// <summary>A request to repair one finding.</summary>
/// <remarks>
/// Everything the Core cannot derive arrives already resolved. The declared repair steps
/// and the configuration defaults both come from a declaration, and the Core does not read
/// declarations (Rule 3) — so the Package Definition layer resolves them and the caller
/// passes them through, exactly as it does for every other operation.
/// </remarks>
public sealed record RepairCommand
{
    /// <summary>The finding to act on, as it was reported and approved.</summary>
    public required DiagnosticFinding Finding { get; init; }

    /// <summary>
    /// The declared repair steps, resolved. Empty when <see cref="Plan"/> carries them
    /// instead.
    /// </summary>
    public IReadOnlyList<ResolvedStep> Steps { get; init; } = [];

    /// <summary>
    /// The declared repair work, for a repair whose steps cannot be resolved before it
    /// runs.
    /// </summary>
    /// <remarks>
    /// <b>CR-28.</b> A repair whose declared steps act on the artifact — which is every
    /// Package this build ships — cannot be resolved until the artifact has been retrieved,
    /// and retrieval follows approval (`14` §12.5). Carried through to the Package Manager
    /// unread, exactly as <see cref="Steps"/> is: the Core does not interpret a declaration
    /// (Rule 3), and this module least of all.
    /// </remarks>
    public StepPlan? Plan { get; init; }

    /// <summary>
    /// The artifact the repair must retrieve, or null when its declared steps need none.
    /// </summary>
    /// <remarks>
    /// Named by the Package Definition layer for the version on the installation record,
    /// never for the newest declared one (CR-28, `14` §10.4). Null is the ordinary answer
    /// for a repair that only re-renders configuration, and it means nothing is downloaded.
    /// </remarks>
    public DeclaredArtifact? Artifact { get; init; }

    /// <summary>
    /// The declared configuration defaults. Required for
    /// <see cref="RepairAction.ResetPackageConfiguration"/>.
    /// </summary>
    public IReadOnlyDictionary<string, string> ConfigurationDefaults { get; init; } =
        new Dictionary<string, string>();

    /// <summary>The revision of the declaration these were resolved from.</summary>
    public string? DeclarationRevision { get; init; }

    /// <summary>The rendered configuration files to capture before anything is altered.</summary>
    public IReadOnlyList<string> ConfigurationFiles { get; init; } = [];

    /// <summary>The declared service definition, when the Package declares one.</summary>
    public ServiceDefinitionSnapshot? ServiceDefinition { get; init; }
}

/// <summary>What a repair attempt came to.</summary>
/// <remarks>
/// <para>
/// Four questions, deliberately separate, because a caller has to be able to tell them
/// apart: was it allowed to run, did it run, did it work, and is the environment as it was.
/// Collapsing any pair produces the report `07` exists to prevent — most of all
/// "succeeded" standing for both "the steps ran" and "the problem is gone".
/// </para>
/// </remarks>
public sealed record RepairOutcome
{
    /// <summary>The finding the attempt concerned.</summary>
    public required DiagnosticFinding Finding { get; init; }

    /// <summary>The outcome of the attempt as a whole.</summary>
    public required OperationResult Result { get; init; }

    /// <summary>Whether the user approved it. False means nothing was touched.</summary>
    public required bool Approved { get; init; }

    /// <summary>
    /// Whether re-running the detection rule found the problem gone.
    /// </summary>
    /// <remarks>
    /// The one field that answers "did it work", and it is answered by the rule that
    /// raised the finding rather than by the repair's own report (`14` §13.4 rule 2). A
    /// repair that reports its own success proves nothing.
    /// </remarks>
    public required bool Verified { get; init; }

    /// <summary>
    /// The point captured before the repair ran, when one was captured.
    /// </summary>
    /// <remarks>
    /// Reported so a caller can say what recovery was available, and so a released point
    /// is distinguishable from one that was never taken.
    /// </remarks>
    public RestorePointId? RestorePoint { get; init; }

    /// <summary>
    /// True when the repair failed and the captured state was put back.
    /// </summary>
    public bool RolledBack { get; init; }

    /// <summary>
    /// The server after it was started again, or null when it did not run before the repair or the repair
    /// did not succeed.
    /// </summary>
    public ServiceReport? Restarted { get; init; }

    /// <summary>The verification run, for the caller to show and for the history.</summary>
    public DiagnosticReport? Verification { get; init; }
}
