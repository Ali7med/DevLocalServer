using DevServer.Core.Domain;

// The module whose requests this contract produces. The direction is the one
// `IProjectStore` already takes — a contract declared in L3 and realized outside the Core
// may speak the vocabulary of the module it serves, because the alternative is a second
// description of the same request that the two layers would eventually disagree about
// (§5.5, §6.14 rule 3a).
using DevServer.Core.Modules.PackageManager;
using DevServer.Core.Results;

namespace DevServer.Core.Abstractions;

/// <summary>
/// Composes the request a package operation takes, out of a declaration nothing above this
/// contract is allowed to read.
/// </summary>
/// <remarks>
/// <para>
/// <b>Nothing produced one before this contract existed.</b>
/// <see cref="IPackageOperations.InstallAsync"/> takes a fully specified
/// <see cref="InstallRequest"/> — a location, an integrity reference, the work to do, the
/// configuration to seed — and every one of those values is stated by a declaration. Only
/// the Package Definition layer may read a declaration (Rule 3, §5.6), so only the Package
/// Definition layer can produce the request. Until it did, the module had a published
/// contract that no code in the solution could call; the tests hand-built the request, and
/// a green suite is exactly what that looks like from the inside.
/// </para>
/// <para>
/// Declared here rather than beside the module for the reason §5.5 gives for the approval
/// contract: the consumer is above L4 and the realization is outside the Core, so the
/// contract belongs to the layer both can see. It follows
/// <see cref="IPackageIndexSource"/>'s precedent exactly — L2 projects declarations into
/// something another layer can hold, and the format never crosses the seam.
/// </para>
/// <para>
/// <b>What a planner does not do is decide.</b> It reads what is declared and reports what
/// it found; it never invents a version, never substitutes a value the user did not give,
/// and never lowers a bar. A version the catalog does not declare is reported, not guessed
/// — offering the nearest one would install something other than what was asked for, under
/// a name the user chose deliberately.
/// </para>
/// <para>
/// Synchronous, for the same reason <see cref="IStepPlanResolver"/> is: this is a
/// projection over a catalog already in memory, and §5.6 forbids this layer any IO at all.
/// An asynchronous signature would advertise work the implementation is not permitted to
/// perform.
/// </para>
/// </remarks>
public interface IPackageOperationPlanner
{
    /// <summary>
    /// What one operation needs supplied before it can be planned at all.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>CR-29(b)'s remaining half, surfaced where a caller composing a plan can reach
    /// it.</b> Every request below carries <c>SuppliedValues</c> and, until this member
    /// existed, nothing said which values belonged in one. A Package whose declaration
    /// substitutes a value the caller never supplied was planned, approved, started, and
    /// only then refused during step resolution — after consent, which is the ordering C23
    /// exists to forbid.
    /// </para>
    /// <para>
    /// Asked <em>before</em> a plan rather than answered by one: a screen reads this,
    /// offers the developer each value with whatever the declaration suggests already in
    /// it, and asks for a plan afterwards. The four members below refuse when it was not
    /// answered — see <see cref="Results.ProblemCodes.PlanValueNotSupplied"/> — so the
    /// guarantee does not rest on every caller remembering to ask.
    /// </para>
    /// <para>
    /// Surfaced here rather than reached directly, for the reason the projection exists at
    /// all: the answer comes from <see cref="IDeclaredValueSource"/>, realized in the only
    /// layer permitted to read a declaration (Rule 3). A caller already holds the planner
    /// in order to compose a request, and asking it what that request needs is one
    /// question about one operation rather than two contracts a caller has to know to use
    /// together.
    /// </para>
    /// </remarks>
    OperationResult<DeclaredValues> RequiredValues(PackageId packageId, PackageOperation operation);

    /// <summary>Composes the request that installs one declared version.</summary>
    /// <remarks>
    /// The steps travel as a <see cref="StepPlan"/> rather than resolved, because they
    /// cannot be resolved yet: the artifact they act on is retrieved inside the operation,
    /// after the user approves (§12.5). See <see cref="IStepPlanResolver"/> for why that
    /// ordering is not negotiable.
    /// </remarks>
    OperationResult<InstallRequest> PlanInstall(InstallPlanRequest request);

    /// <summary>Composes the request that installs a newer version beside the current one.</summary>
    /// <remarks>
    /// Planned from the declaration's <c>update</c> operation, not its <c>install</c> one.
    /// The two differ in the shipped catalog and differ for a reason — an update must not
    /// re-run an initializer over a data directory that already holds the user's data — so
    /// planning an update from the install steps would be data loss caused by the operation
    /// the user chose in order to stay current.
    /// </remarks>
    OperationResult<UpdateRequest> PlanUpdate(UpdatePlanRequest request);

    /// <summary>Composes the request that repairs one installed version.</summary>
    /// <remarks>
    /// <para>
    /// <b>CR-28 changed this.</b> A repair used to be resolved here against no artifact,
    /// which reported every declaration whose repair acts on one — all three that ship —
    /// before approval and before a restore point. It now plans like an installation: the
    /// work travels as a <see cref="StepPlan"/> and is resolved after the artifact has been
    /// retrieved and verified (§12.5 rule 4).
    /// </para>
    /// <para>
    /// The artifact named on the request is the <em>installed</em> version's, read from the
    /// record. A catalog that no longer declares that version supplies none and the repair
    /// is refused with <c>plan.installed_version_not_declared</c>, because repairing from a
    /// different version would be an update performed under the name of a repair (§10.4,
    /// CR-14). A repair whose declared steps need no artifact is planned with none, and
    /// downloads nothing.
    /// </para>
    /// </remarks>
    OperationResult<RepairRequest> PlanRepair(RepairPlanRequest request);

    /// <summary>The settings files this installation's declaration writes. Empty when it writes none.</summary>
    IReadOnlyList<string> SettingsFiles(InstallationRecord record);

    /// <summary>Composes the request that removes one installed version.</summary>
    /// <remarks>
    /// A Package that declares no removal is planned with no steps, and that is the normal
    /// case rather than a failure: the deletion is derived from the installation record and
    /// no step kind deletes anything (`17` §3.5).
    /// </remarks>
    OperationResult<RemovalRequest> PlanRemoval(RemovalPlanRequest request);

    /// <summary>Composes the request that looks for an already-installed copy.</summary>
    /// <remarks>
    /// <para>
    /// <b>CR-17's plan, produced the same way every other request on this contract is.</b>
    /// <see cref="IPackageOperations.DiscoverAsync"/> takes a
    /// <see cref="DiscoveryRequest"/> whose <see cref="DiscoveryRequest.Plan"/> and
    /// <see cref="DiscoveryRequest.VersionProbe"/> are stated by the declaration's own
    /// <c>discovery</c> block — where to look and how to confirm a version are facts about
    /// the Package, not a caller's to invent. Only the Package Definition layer may read
    /// one (Rule 3), so this composes the request the same way <see cref="PlanInstall"/>
    /// composes an installation's.
    /// </para>
    /// <para>
    /// Nothing here is a caller's to decide — discovery runs before anything is installed,
    /// so there is no version, no supplied value and no data directory to carry, unlike
    /// every other member on this contract. A <see cref="PackageId"/> is the whole
    /// question.
    /// </para>
    /// </remarks>
    OperationResult<DiscoveryRequest> PlanDiscovery(PackageId packageId);
}

/// <summary>What a caller must decide before an installation can be planned.</summary>
public sealed record InstallPlanRequest
{
    /// <summary>The Package to install.</summary>
    public required PackageId PackageId { get; init; }

    /// <summary>
    /// The declared version to install, exactly as the catalog states it.
    /// </summary>
    /// <remarks>
    /// Matched literally rather than interpreted. A planner that accepted "the latest" or
    /// resolved a range would be a second selection rule beside the one
    /// <see cref="IPackageOperations.AvailableUpdateAsync"/> already owns, and the day the
    /// two disagreed the user would be offered a version the operation refuses.
    /// </remarks>
    public required string Version { get; init; }

    /// <summary>Where installed versions live: <see cref="IAppPaths.PackagesDirectory"/>.</summary>
    /// <remarks>
    /// The base directory, never the destination. The versioned root is derived from it
    /// inside the module, which is what makes version isolation hold by construction
    /// (`03`) instead of depending on every caller composing the same path the same way.
    /// </remarks>
    public required string PackagesRoot { get; init; }

    /// <summary>
    /// Where Packages that declare <see cref="PackagePlacement.Shared"/> go:
    /// <see cref="IAppPaths.SharedProgramsDirectory"/>.
    /// </summary>
    /// <remarks>
    /// CR-30. Optional because most Packages never need it, and a plan for a
    /// <see cref="PackagePlacement.Shared"/> Package without one is refused rather than
    /// falling back to the packages root — a shared tool quietly installed into this
    /// application's data would be off the user's <c>PATH</c>, which is the entire reason
    /// the placement exists.
    /// </remarks>
    public string? SharedProgramsRoot { get; init; }

    /// <summary>
    /// The values the user supplied, keyed by the declaration's placeholder names.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A port the user chose, for instance. Which names belong here is not guesswork and
    /// never was the caller's to know: <see cref="IPackageOperationPlanner.RequiredValues"/>
    /// reports them, together with whatever the declaration suggests for each.
    /// </para>
    /// <para>
    /// A value the declaration substitutes that this dictionary does not hold and no
    /// default covers is <b>refused while planning</b>
    /// (<see cref="Results.ProblemCodes.PlanValueNotSupplied"/>) — before approval, with
    /// nothing on the machine touched. It used to be reported at resolution instead, which
    /// is after the user consented to an operation that could not have succeeded; and it is
    /// never defaulted here, because writing a guessed port into a configuration file
    /// produces a service bound somewhere the developer never chose and would not
    /// recognize (`05`, CR-13).
    /// </para>
    /// </remarks>
    public IReadOnlyDictionary<string, string> SuppliedValues { get; init; } =
        new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>
    /// Where this Package's data lives, when it hosts data the installation does not own.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Outside the versioned root by design (CR-14 rule 2), so removal cannot take the
    /// user's databases with it. Supplied by the caller rather than derived here, because
    /// this layer performs no IO and knows no application folder (§5.6); it becomes an
    /// external path on the installation record so removal reports it instead of deleting
    /// it.
    /// </para>
    /// <para>
    /// Whether this operation needs one is
    /// <see cref="DeclaredValues.RequiresDataDirectory"/>, and a plan that needs one and
    /// has none is refused rather than resolved into a literal <c>{dataDir}</c>
    /// (<see cref="Results.ProblemCodes.PlanDataDirectoryNotSupplied"/>). Left null for
    /// every Package that only expands into its own root: a location recorded for one that
    /// hosts no data would have a removal announce that it kept a directory nothing ever
    /// created.
    /// </para>
    /// </remarks>
    public string? DataDirectory { get; init; }
}

/// <summary>What a caller must decide before an update can be planned.</summary>
public sealed record UpdatePlanRequest
{
    /// <summary>The installation being updated from. It is neither modified nor removed.</summary>
    public required InstallationRecord Current { get; init; }

    /// <summary>The declared version to move to.</summary>
    public required string TargetVersion { get; init; }

    /// <summary>Where installed versions live: <see cref="IAppPaths.PackagesDirectory"/>.</summary>
    public required string PackagesRoot { get; init; }

    /// <summary>Where shared tools live: <see cref="IAppPaths.SharedProgramsDirectory"/>.</summary>
    /// <remarks>
    /// Handed over on an update as on an installation (CR-30). Without it a shared tool was
    /// updated into the packages folder, off the search path: reported as updated while every
    /// shell went on running the old one.
    /// </remarks>
    public string? SharedProgramsRoot { get; init; }

    /// <inheritdoc cref="InstallPlanRequest.SuppliedValues" />
    public IReadOnlyDictionary<string, string> SuppliedValues { get; init; } =
        new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>
    /// Where this Package's data lives. Shared with the version being updated from.
    /// </summary>
    /// <remarks>
    /// One data directory across both versions, which is why the shipped declarations keep
    /// their initializers out of the update operation entirely: an initializer in an update
    /// points at data that already exists just as surely as one in a repair.
    /// </remarks>
    public string? DataDirectory { get; init; }
}

/// <summary>What a caller must decide before a repair can be planned.</summary>
public sealed record RepairPlanRequest
{
    /// <summary>The installation to repair. Its root is where the steps resolve against.</summary>
    public required InstallationRecord InstallationRecord { get; init; }

    /// <inheritdoc cref="InstallPlanRequest.SuppliedValues" />
    public IReadOnlyDictionary<string, string> SuppliedValues { get; init; } =
        new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>The rendered configuration to capture before the repair alters it.</summary>
    public IReadOnlyList<string> ConfigurationFiles { get; init; } = [];

    /// <summary>
    /// Only what depends on <see cref="SuppliedValues"/>: the settings files and the service. The
    /// program itself is left alone, so nothing is retrieved (CR-59).
    /// </summary>
    public bool SettingsOnly { get; init; }

    /// <summary>
    /// The modules to download and put in place, by name. Asked for rather than worked out: only
    /// the caller knows which of them are already there, and a settings change must not need the
    /// internet for one that is.
    /// </summary>
    public IReadOnlyCollection<string> ModulesToFetch { get; init; } = [];
}

/// <summary>What a caller must decide before a removal can be planned.</summary>
public sealed record RemovalPlanRequest
{
    /// <summary>The installation to remove.</summary>
    public required InstallationRecord InstallationRecord { get; init; }

    /// <inheritdoc cref="InstallPlanRequest.SuppliedValues" />
    public IReadOnlyDictionary<string, string> SuppliedValues { get; init; } =
        new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>The rendered configuration to capture before deleting it.</summary>
    public IReadOnlyList<string> ConfigurationFiles { get; init; } = [];

    /// <summary>
    /// Installed Packages that require this one, established by the caller.
    /// </summary>
    /// <remarks>
    /// Named in the approval, never used to block (CR-14 rule 5). Established by the caller
    /// rather than here because it is a fact about what is installed on this machine, which
    /// the Version Manager answers and a declaration cannot.
    /// </remarks>
    public IReadOnlyList<PackageId> Dependants { get; init; } = [];
}
