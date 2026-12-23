using DevServer.Core.Domain;
using DevServer.Core.Modules.PackageManager;
using DevServer.Core.Results;

namespace DevServer.Core.Abstractions;

/// <summary>
/// Turns a plan the Core carries but cannot read into the resolved steps an executor can
/// carry out, once the operation knows where it is installing and what it retrieved.
/// </summary>
/// <remarks>
/// <para>
/// <b>This contract exists because of an ordering that cannot be rearranged.</b> `14`
/// §12.5 fixes the trust chain: approve, then retrieve, then verify, then run the steps.
/// But two of the six step kinds `17` §3.5 defines — the two every shipped declaration
/// uses — resolve against the retrieved artifact's path, and that path does not exist
/// until retrieval has happened. A caller therefore <em>cannot</em> hand the module a
/// list of resolved steps: producing one would require retrieving first, and retrieving
/// first would put the download before the user's consent.
/// </para>
/// <para>
/// Two shapes were available and only one survives contact with the ordering.
/// </para>
/// <list type="number">
/// <item>
/// <b>Rejected — the caller retrieves, resolves, then installs.</b> It reads as the
/// simpler design and it breaks the property the suite already asserts: approval would
/// follow the download, so a declined installation would have already cost the user their
/// bandwidth. `14` §12.5 rule 1 and C23 both stand against it.
/// </item>
/// <item>
/// <b>Built — the request carries the declared plan and the Core resolves late.</b> The
/// module holds a <see cref="StepPlan"/> it cannot interpret, approves against what the
/// plan says it will do, retrieves and verifies, and only then asks this contract to turn
/// the plan into <see cref="ResolvedStep"/>s. The ordering is untouched and Rule 3 is
/// intact, because the Core still never reads a declaration — it holds an opaque handle
/// and hands it back.
/// </item>
/// </list>
/// <para>
/// Declared in L3 and realized in L2, following the precedent
/// <see cref="IPackageIndexSource"/> set: the Package Definition layer projects its
/// declarations into something the Core can hold without knowing the format, and the Core
/// speaks only in the projection (`14` §5.6, §2.2). A Core that could resolve a
/// declaration would be a Core that knows what one looks like, and the first Package
/// needing a special case would get one there.
/// </para>
/// <para>
/// Synchronous, like <see cref="IServiceEndpointSource"/>: resolution is a projection over
/// data already in memory. An asynchronous signature would promise IO this layer is
/// forbidden to perform (§5.6) and would buy a thread hop in the middle of an operation
/// that is already holding the user's attention.
/// </para>
/// </remarks>
public interface IStepPlanResolver
{
    /// <summary>
    /// Resolves every step of the plan, or reports why it could not.
    /// </summary>
    /// <remarks>
    /// <para>
    /// All steps or none, for the reason resolution has always had: a partially resolved
    /// operation runs its first few steps and stops on the one whose value was missing,
    /// leaving the environment changed for a reason that was knowable before anything
    /// started.
    /// </para>
    /// <para>
    /// A failure here is an <em>expected outcome</em> and travels as data (§17.2 class 1).
    /// The shipped content fails closed on purpose — a plan asked to resolve without the
    /// artifact its kinds require reports that and installs nothing — and turning that into
    /// an exception would make the correct refusal look like a defect.
    /// </para>
    /// </remarks>
    /// <param name="plan">The declared work, as the Package Definition layer planned it.</param>
    /// <param name="request">What the operation knows that the plan could not carry.</param>
    /// <returns>The steps to run, in declared order, or the conditions that stopped it.</returns>
    OperationResult<IReadOnlyList<ResolvedStep>> Resolve(StepPlan plan, StepResolutionRequest request);
}

/// <summary>
/// One operation's declared work, in the only terms the Core is allowed to hold it in.
/// </summary>
/// <remarks>
/// <para>
/// An opaque handle, not a document. It names <em>which</em> declared operation of
/// <em>which</em> Package at <em>which</em> revision, and projects what that operation
/// will do into <see cref="PlannedStep"/>s so the Core can count them and describe them to
/// the user. It carries no declaration, no step parameters and no format detail — the
/// resolver reads those from the catalog when it is handed this back.
/// </para>
/// <para>
/// <see cref="DeclarationRevision"/> is what makes handing it back safe. The catalog is
/// shipped content read once at §14.2 stage 10, but nothing in the type system stops it
/// being reloaded between the moment an operation is planned and the moment its steps are
/// resolved. Resolution therefore refuses a plan whose revision no longer matches the
/// declaration behind it, rather than resolving against steps the user was never shown
/// (Rule 12, §10.4).
/// </para>
/// </remarks>
public sealed record StepPlan
{
    /// <summary>The Package whose declaration this plan came from.</summary>
    public required PackageId PackageId { get; init; }

    /// <summary>
    /// The declared operation this plan is for: install, update, repair or remove.
    /// </summary>
    /// <remarks>
    /// A string rather than an enumeration, for the same reason
    /// <see cref="ResolvedStep.Kind"/> is one: the set of operation names is declared data
    /// owned by the Package Definition layer, and importing that layer's constants would
    /// make the Core depend on the declaration format (Rule 3).
    /// </remarks>
    public required string Operation { get; init; }

    /// <summary>Only the steps that write settings, out of those the operation declares (CR-59).</summary>
    public bool SettingsOnly { get; init; }

    /// <summary>The revision of the declaration this plan was projected from.</summary>
    public required string DeclarationRevision { get; init; }

    /// <summary>Files fetched besides the Package's own artifact, one step for each (CR-62).</summary>
    public IReadOnlyList<PlannedAddition> Additions { get; init; } = [];

    /// <summary>
    /// What the operation will do, in declared order.
    /// </summary>
    /// <remarks>
    /// Projected at planning time rather than derived from the resolved steps, because the
    /// user has to be told what will happen <em>before</em> anything is retrieved, and
    /// resolution cannot run that early. This list is what the approval enumerates
    /// (§12.5), and the resolved steps are checked against it before any of them runs.
    /// </remarks>
    public required IReadOnlyList<PlannedStep> Steps { get; init; }

    /// <summary>
    /// The substitution values the planner already knows, keyed as the declaration names
    /// them.
    /// </summary>
    /// <remarks>
    /// Carried, never read. The Core neither adds to this nor interprets a key of it —
    /// doing either would put a placeholder name into the technology-neutral core, which
    /// is exactly how Rule 3 dies one property at a time. What the operation learns later
    /// — the versioned root it derived, the artifact it verified — travels as typed members
    /// of <see cref="StepResolutionRequest"/> instead, so the Core never has to spell a
    /// placeholder to supply one.
    /// </remarks>
    public IReadOnlyDictionary<string, string> Values { get; init; } =
        new Dictionary<string, string>(StringComparer.Ordinal);
}

/// <summary>
/// One step as the plan describes it, before it can be resolved.
/// </summary>
/// <remarks>
/// Deliberately not a <see cref="ResolvedStep"/> with empty parameters. A resolved step is
/// something an executor may be handed; this is not, and a type that could be mistaken for
/// one would eventually be passed to <see cref="IStepExecutor"/> by a caller who saw the
/// familiar shape and did not look at which list it came from.
/// </remarks>
public sealed record PlannedStep
{
    /// <summary>The kind, as the Package Definition layer names it.</summary>
    public required string Kind { get; init; }

    /// <summary>
    /// The stable label this step will report under, identical to the one resolution
    /// produces.
    /// </summary>
    /// <remarks>
    /// The same rule generates both, in one place in L2. That is what lets the pipeline
    /// check that the steps it is about to run are the steps the user approved: two lists
    /// built by two rules would drift, and the drift would show up as an operation that
    /// ran something nobody was shown.
    /// </remarks>
    public required string Label { get; init; }

    /// <summary>
    /// What the step acts on, as the declaration names it. Null when the label says it
    /// better.
    /// </summary>
    /// <remarks>
    /// The <em>declared</em> target, not the resolved absolute path — approval necessarily
    /// precedes resolution, so no resolved path exists yet to show. Nothing is lost in
    /// safety by that: the resolved path is confirmed to stay inside its intended root by
    /// the resolver and again by the executor (C37, §12.5 rule 3). What is lost is display
    /// precision, and the alternative was to show the user nothing at all.
    /// </remarks>
    public string? Target { get; init; }

    /// <summary>Whether carrying this step out changes the environment.</summary>
    /// <remarks>
    /// Drives whether the operation needs approval at all (C23). A plan whose every step
    /// only reads must not put a dialog in front of the user — prompting to read is how a
    /// user is trained to dismiss the prompt that matters.
    /// </remarks>
    public bool ModifiesEnvironment { get; init; } = true;
}

/// <summary>
/// What resolution needs that a plan cannot carry, because the operation had not happened
/// yet when the plan was made.
/// </summary>
/// <remarks>
/// Both members are properties of <em>this run</em> rather than of the Package, and both
/// are typed rather than folded into <see cref="StepPlan.Values"/> — a dictionary entry
/// would require the Core to spell the placeholder name, and the Core does not know that
/// declarations have placeholders.
/// </remarks>
public sealed record StepResolutionRequest
{
    /// <summary>The versioned root this operation targets, absolute.</summary>
    /// <remarks>
    /// Derived by the Version Manager from the packages root, never chosen by a caller.
    /// One derivation is what makes version isolation hold by construction (`03`) rather
    /// than by every caller composing the same path the same way.
    /// </remarks>
    public required string VersionedRoot { get; init; }

    /// <summary>
    /// The retrieved and already verified artifact, or null for an operation that
    /// retrieves none.
    /// </summary>
    /// <remarks>
    /// Null is legitimate — a repair or a removal of a Package whose declared steps need no
    /// archive downloads nothing — and a step that does need it reports its absence rather
    /// than proceeding without it. Nothing unverified ever reaches this member: the value
    /// comes from the retrieval contract, which verifies before it answers (§12.5 rule 3,
    /// §12.6).
    /// </remarks>
    public string? ArtifactPath { get; init; }

    /// <summary>Where each of <see cref="StepPlan.Additions"/> is, by its integrity reference.</summary>
    public IReadOnlyDictionary<string, string> AdditionPaths { get; init; } =
        new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>
    /// The installed root an update replaces, so what the user wrote there can be carried on.
    /// Null for every other operation.
    /// </summary>
    public string? PreviousRoot { get; init; }
}
