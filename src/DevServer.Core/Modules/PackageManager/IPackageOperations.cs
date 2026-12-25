using DevServer.Core.Abstractions;
using DevServer.Core.Domain;

// The one module edge `02` draws into the Repository Manager, used here for its published
// vocabulary: an update's candidates are versions the Repository System reported on, and
// restating them in a type of this module's own would be a second description of
// availability that could disagree with the first.
using DevServer.Core.Modules.RepositoryManager;
using DevServer.Core.Results;

namespace DevServer.Core.Modules.PackageManager;

/// <summary>
/// The Package Manager's published contract.
/// </summary>
/// <remarks>
/// <para>
/// One contract for the module, covering what §6.13 assigns to it: install, update,
/// repair, remove, discover, verify dependencies, and report the state of a Package.
/// It sits at the root of the module namespace and its workflows live beneath — the
/// arrangement §6.14 rules 2 and 5a define, so that "reached only through its published
/// contract" is decidable by a test rather than asserted in a document.
/// </para>
/// <para>
/// Every state-modifying operation passes through one pipeline (Rule 6). There is no
/// shortcut path: an install that bypassed the pipeline would also bypass approval, the
/// restore point and the partial-completion report Rule 13 requires.
/// </para>
/// </remarks>
public interface IPackageOperations
{
    /// <summary>Runs a declared operation for a Package.</summary>
    /// <remarks>
    /// The result always describes how far the operation got, so a caller can tell the
    /// user what changed even when the answer is "some of it".
    /// </remarks>
    Task<OperationResult> ExecuteAsync(
        PackageOperationRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Finds a Package already installed on the operating system.
    /// </summary>
    /// <remarks>
    /// `03` requires detecting supported tools already present and registering them
    /// <em>without reinstalling</em>. A developer who already has a tool should not be
    /// asked to install a second copy of it, and doing so would put two versions on the
    /// machine that this application believes it owns.
    /// </remarks>
    Task<DiscoveryOutcome> DiscoverAsync(
        DiscoveryRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Checks that a Package's dependencies are satisfied and nothing conflicts.
    /// </summary>
    /// <remarks>
    /// Verification, not resolution. `03` asks whether the requirements are met; it does
    /// not ask this application to install something the user did not choose (Rule 10).
    /// </remarks>
    Task<DependencyReport> VerifyDependenciesAsync(
        DependencyCheckRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Checks what <paramref name="packageId"/> itself declares it requires and conflicts
    /// with, against what is installed.
    /// </summary>
    /// <remarks>
    /// The declared half of the same question <see cref="VerifyDependenciesAsync"/>
    /// answers generically: this composes the request from the Package's own declaration
    /// (`13` slice 2.10) rather than asking a caller to already know what it requires, so
    /// a check made before the user commits to installing something needs nothing but the
    /// PackageId. Failure here means the declaration could not be read, not that a
    /// requirement is unmet - an unmet requirement is a successful report that says so.
    /// </remarks>
    Task<OperationResult<DependencyReport>> VerifyOwnDependenciesAsync(
        PackageId packageId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Installs one version: retrieve and verify, then run the declared steps, then
    /// initialize configuration and record what happened.
    /// </summary>
    /// <remarks>
    /// The artifact is retrieved <em>after</em> the user approves and <em>before</em> the
    /// first declared step. Approving first means a declined installation costs no
    /// bandwidth; verifying before the first step means nothing unverified is ever
    /// unpacked (Section 12.5 rule 3).
    /// </remarks>
    Task<InstallReport> InstallAsync(
        InstallRequest request,
        IProgress<RetrievalProgress>? progress = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// What the user would be asked to approve by <see cref="InstallAsync"/>, for a question that covers several.
    /// </summary>
    ApprovalRequest DescribeInstall(InstallRequest request);

    /// <summary>
    /// Answers whether a newer version of an installed Package can be had, and which one an
    /// update would take.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The first two verbs of `13` slice 4.5 — <b>detect</b> and <b>select</b> — and they
    /// are one call because they are one question. A caller given the candidates and left
    /// to pick would be a second selection rule, and the day it disagreed with this one the
    /// user would be offered a version the update refuses.
    /// </para>
    /// <para>
    /// It answers from the Repository Manager's version listing, which decides availability
    /// from the shipped catalog, the shipped integrity index and the local cache — so
    /// asking whether an update exists costs no network traffic and works offline
    /// (Section 12.2).
    /// </para>
    /// <para>
    /// <b>Nothing is selected that could not be verified.</b> A version whose artifact has
    /// no published digest is reported and never chosen: the trust chain is not optional
    /// (Section 12.5), and an update that verifies nothing is worse than no update, because
    /// the user believes they are on a newer version and the check that would have caught a
    /// substituted artifact never ran.
    /// </para>
    /// </remarks>
    Task<UpdateAvailability> AvailableUpdateAsync(
        PackageId packageId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Installs a newer version alongside the current one, carrying forward the
    /// configuration the new version still declares.
    /// </summary>
    /// <remarks>
    /// An update installs; it does not replace (`17` §4.4). The previous version stays
    /// installed with its own configuration, so a carried value that turns out to be wrong
    /// for the new version costs nothing that cannot be gone back to. Removing the old
    /// version is a separate operation with its own approval.
    /// </remarks>
    Task<UpdateReport> UpdateAsync(
        UpdateRequest request,
        IProgress<RetrievalProgress>? progress = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Removes one installed version: declared steps first, then the derived deletion.
    /// </summary>
    /// <remarks>
    /// A method of its own rather than a call to <see cref="ExecuteAsync"/> with the word
    /// "remove", because removal's work is not declared and its report is not the same
    /// shape — what it kept is as important as what it deleted. It still passes through
    /// the one pipeline (Rule 6), so it is approved, protected by a restore point and
    /// recorded exactly like every other operation.
    /// </remarks>
    Task<RemovalReport> RemoveAsync(
        RemovalRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>Repairs one installed version and verifies the result.</summary>
    /// <remarks>
    /// <para>
    /// The verification is what distinguishes this from running repair steps. `13` slice
    /// 2.13 requires it, because a repair that reports success without checking tells the
    /// user to stop investigating a problem that is still there.
    /// </para>
    /// <para>
    /// <b>CR-28: a repair retrieves.</b> When its declared steps act on the artifact —
    /// which they do for every Package this build ships — the artifact is retrieved by the
    /// same path an installation uses, after the user approves and before the first step,
    /// under one approval that names the retrieval among its effects. The version retrieved
    /// is the one on the installation record; the newest declared version is not a
    /// substitute for it.
    /// </para>
    /// </remarks>
    Task<RepairReport> RepairAsync(
        RepairRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>Reports the current state and version of a Package.</summary>
    Task<PackageStatus> StatusAsync(
        PackageId packageId,
        CancellationToken cancellationToken = default);
}

/// <summary>One requested package operation.</summary>
public sealed record PackageOperationRequest
{
    public required PackageId PackageId { get; init; }

    /// <summary>The declared operation to run: install, update, repair or remove.</summary>
    public required string Operation { get; init; }

    /// <summary>What the user is asked to approve, when it is not the whole operation.</summary>
    public string? ApprovedAs { get; init; }

    /// <summary>The version the operation concerns, when it concerns one.</summary>
    public string? Version { get; init; }

    /// <summary>
    /// The steps to carry out, already resolved by the Package Definition layer. Empty
    /// when <see cref="Plan"/> carries them instead.
    /// </summary>
    /// <remarks>
    /// Resolved before they arrive, because the Core must not know how a declaration is
    /// shaped — that knowledge lives in L2, and admitting it here would put the
    /// declaration format inside the technology-neutral core (Rule 3).
    /// </remarks>
    public IReadOnlyList<ResolvedStep> Steps { get; init; } = [];

    /// <summary>
    /// The declared work, for an operation whose steps cannot be resolved before it runs.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Present only where it has to be, and where it has to be is decided by whether the
    /// operation waits on a download rather than by which operation it is. Two of the six
    /// step kinds resolve against the retrieved artifact, and the artifact is retrieved
    /// <em>after</em> the user approves (§12.5) — so an operation using either of them
    /// arrives with a plan and no steps, and the steps appear between approval and the
    /// first change. Installation is always in that position; <b>a repair is too whenever
    /// its declared steps act on the artifact (CR-28)</b>. A removal never is: its deletion
    /// is derived from the installation record and no step kind deletes anything.
    /// </para>
    /// <para>
    /// The plan is what the approval is built from and what the resolved steps are checked
    /// against before any of them runs. It stays opaque to the Core throughout — an
    /// identity, a revision, and a projection of what will happen — so Rule 3 holds even
    /// though the work is now decided in two moments instead of one.
    /// </para>
    /// </remarks>
    public StepPlan? Plan { get; init; }

    /// <summary>
    /// The attempt's identity, carried into both the log and the history entry.
    /// </summary>
    /// <remarks>
    /// Assigned by the caller rather than generated in the pipeline so that the diagnostic
    /// lines written while the operation ran and the single history row written when it
    /// ended can be brought back together afterwards. That correlation is the only thing
    /// the two records share, and generating the identifier halfway through would lose it.
    /// </remarks>
    public Guid OperationId { get; init; } = Guid.NewGuid();

    /// <summary>
    /// The installation being changed. Required for update, repair and remove; null for
    /// install.
    /// </summary>
    /// <remarks>
    /// It is what a restore point is captured from (CR-23), and its absence is what makes
    /// install unable to reach that contract by accident — an install has no record yet.
    /// A protected operation that arrives without one is refused rather than run
    /// unprotected.
    /// </remarks>
    public InstallationRecord? InstallationRecord { get; init; }

    /// <summary>
    /// The rendered configuration files to capture before a protected operation runs.
    /// </summary>
    /// <remarks>
    /// Named by the caller rather than discovered by walking the root, because walking the
    /// root is how the artifact payload ends up in the restore point (CR-23).
    /// </remarks>
    public IReadOnlyList<string> ConfigurationFiles { get; init; } = [];

    /// <summary>The declared service definition, when the Package declares one.</summary>
    public ServiceDefinitionSnapshot? ServiceDefinition { get; init; }

    /// <summary>The revision of the declaration these steps were resolved from.</summary>
    public string? DeclarationRevision { get; init; }

    /// <summary>
    /// Whether a version that is installed is written over, as with a Package that keeps only one (CR-30).
    /// Stopped in the middle of that, it is not as if nothing had happened.
    /// </summary>
    public bool Overwrites { get; init; }
}

/// <summary>A request to install one version of a Package.</summary>
/// <remarks>
/// <para>
/// Everything here comes from the Package Definition layer, because the Core does not read
/// declarations (Rule 3): the location, the integrity reference, the work and the
/// configuration defaults are all interpreted before they arrive.
/// <see cref="IPackageOperationPlanner"/> is what produces this, and until it existed
/// nothing in the solution could.
/// </para>
/// <para>
/// <b>The work arrives as a plan rather than as resolved steps, and that is forced.</b>
/// The steps of every shipped install act on the retrieved artifact, and §12.5 puts
/// retrieval after the user's approval — so at the moment this request is built there is
/// no artifact path, and there is no resolved step that could be built without one. The
/// alternative, retrieving before asking, was rejected: it would spend the user's
/// bandwidth on a question they had not yet answered. See <see cref="IStepPlanResolver"/>.
/// </para>
/// </remarks>
public sealed record InstallRequest
{
    public required PackageId PackageId { get; init; }

    public required string Version { get; init; }

    /// <summary>Where installed versions live. The versioned root is derived from it.</summary>
    /// <remarks>
    /// The base directory, not the destination. Deriving the destination here rather than
    /// accepting one is what makes version isolation hold by construction (`03`) instead of
    /// depending on every caller composing the same path the same way.
    /// </remarks>
    public required string PackagesRoot { get; init; }

    /// <summary>
    /// What the Package declared about where it goes and how many versions may coexist.
    /// </summary>
    /// <remarks>
    /// CR-30. Carried on the request rather than looked up, because only the Package
    /// Definition layer may read a declaration (Rule 3) and this module may not. The module
    /// branches on the value and on nothing else — no Package identity reaches the decision.
    /// </remarks>
    public PackagePlacement Placement { get; init; } = PackagePlacement.Managed;

    /// <summary>Whether its first version becomes the one a terminal finds (CR-77).</summary>
    public bool OnPath { get; init; }

    /// <summary>
    /// The base directory a <see cref="PackagePlacement.Shared"/> Package installs under.
    /// </summary>
    /// <remarks>
    /// Null for a <see cref="PackagePlacement.Managed"/> Package, which never reads it. The
    /// versioned root and this are two bases rather than one, so that neither placement can
    /// be reached by composing a path out of the other's.
    /// </remarks>
    public string? SharedProgramsRoot { get; init; }

    /// <summary>Where the artifact lives, as the declaration names it (CR-6).</summary>
    public required string Location { get; init; }

    /// <summary>Other addresses serving the same file, in the order they are tried.</summary>
    public IReadOnlyList<string> AlternativeLocations { get; init; } = [];

    /// <summary>The entry in the shipped integrity index holding the expected hash.</summary>
    public required string IntegrityReference { get; init; }

    /// <summary>
    /// The declared install work, resolved once the artifact has been retrieved and
    /// verified.
    /// </summary>
    /// <remarks>
    /// What the user is asked to approve, and what the steps that actually run are checked
    /// against before the first of them runs. The Core holds it without reading it (Rule
    /// 3); <see cref="IStepPlanResolver"/> turns it into steps at the one moment both the
    /// versioned root and the artifact path are known.
    /// </remarks>
    public required StepPlan Plan { get; init; }

    /// <summary>The revision of the declaration these were resolved from.</summary>
    public required string DeclarationRevision { get; init; }

    /// <summary>
    /// The configuration values to seed, keyed by the declaration's placeholder names.
    /// </summary>
    /// <remarks>
    /// Written into the versioned root as JSON (CR-5), never into the installation record:
    /// `10` forbids human-editable configuration in SQLite, and these are the values a
    /// developer opens and edits.
    /// </remarks>
    public IReadOnlyDictionary<string, string> ConfigurationDefaults { get; init; } =
        new Dictionary<string, string>();

    /// <summary>The resolved data directory, when the Package declares one.</summary>
    public string? DataDirectory { get; init; }

    /// <summary>
    /// Paths the installation is known to create outside the versioned root.
    /// </summary>
    /// <remarks>
    /// Recorded so removal can report them rather than delete them — anything outside the
    /// root is retained (CR-14). Files inside the root are not listed: they are removed
    /// with the root, and enumerating an extracted archive would put hundreds of rows in
    /// the operational store to describe something already derivable.
    /// </remarks>
    public IReadOnlyList<string> ExternalPaths { get; init; } = [];

    /// <summary>
    /// The installed root this replaces, set by an update and null for a first installation.
    /// </summary>
    public string? PreviousRoot { get; init; }
}

/// <summary>What an installation did.</summary>
public sealed record InstallReport
{
    public required PackageId PackageId { get; init; }

    public required string Version { get; init; }

    public required OperationResult Result { get; init; }

    /// <summary>The versioned root, derived. Null when the operation never got that far.</summary>
    public string? InstalledRoot { get; init; }

    /// <summary>The record written on success, so a caller need not read it back.</summary>
    public InstallationRecord? Record { get; init; }

    /// <summary>Whether the artifact came from the local cache rather than the network.</summary>
    /// <remarks>
    /// Reported because it explains an installation that finished suspiciously fast, and
    /// because a cache that is never hit is a cache that is not working. It carries no
    /// weaker guarantee: both paths verify (Section 12.6).
    /// </remarks>
    public bool FromCache { get; init; }
}

/// <summary>
/// Whether an installed Package has a newer version to move to, and which one.
/// </summary>
/// <remarks>
/// A record with a reason on it rather than a nullable version, because "no update" has
/// four causes and they are four different things to tell a user: nothing is installed,
/// the newest version is already installed, newer versions exist but none of them can be
/// verified, and the versions could not be established at all. A bare null would collapse
/// them, and the third is the one that must never look like the second.
/// </remarks>
public sealed record UpdateAvailability
{
    public required PackageId PackageId { get; init; }

    /// <summary>The installed version this answer is about, or null when none is installed.</summary>
    /// <remarks>
    /// The version an update would move <em>from</em>: the newest one, or where an update may not leave
    /// its release line, the newest of the first line that has one. Named on the report so a caller can
    /// state both ends of the change without asking a second question and risking a
    /// different answer.
    /// </remarks>
    public string? InstalledVersion { get; init; }

    /// <summary>
    /// The version an update would take, or null when there is none to take.
    /// </summary>
    /// <remarks>
    /// The newest declared version that is both newer than what is installed and actually
    /// obtainable — retrievable location, published digest, and a repository switched on to
    /// supply it. A newer version that fails any of those is in <see cref="Newer"/> with its
    /// reason and is never this value (Section 12.5, Section 12.6).
    /// </remarks>
    public string? SelectedVersion { get; init; }

    /// <summary>
    /// The newest version of a newer release line, when an update may not go there. It is installed
    /// beside what is there (CR-75).
    /// </summary>
    public string? NextLineVersion { get; init; }

    /// <summary>Why there is, or is not, an update to take.</summary>
    public required UpdateAvailabilityReason Reason { get; init; }

    /// <summary>
    /// Every declared version newer than the installed one, newest first, with its
    /// availability.
    /// </summary>
    /// <remarks>
    /// Carried whole rather than reduced to the selection, because the versions that were
    /// <em>not</em> chosen are the explanation for the one that was — a user looking at a
    /// vendor's release notes for 3.0.0 and being offered 2.4.0 deserves to be told that
    /// 3.0.0 has no published digest rather than left to conclude this application is out
    /// of date.
    /// </remarks>
    public required IReadOnlyList<AvailableVersion> Newer { get; init; }

    /// <summary>Conditions met while answering, including any repository that could not be consulted.</summary>
    /// <remarks>
    /// Carried through from the version listing unchanged. A repository being unavailable is
    /// a reported condition (`06`), and it belongs on this answer because it is the reason a
    /// version the user knows exists may be missing from <see cref="Newer"/>.
    /// </remarks>
    public IReadOnlyList<Problem> Problems { get; init; } = [];

    /// <summary>True when there is a version to update to that this application can verify.</summary>
    public bool IsUpdateAvailable => SelectedVersion is not null;
}

/// <summary>Why an update is, or is not, available.</summary>
public enum UpdateAvailabilityReason
{
    /// <summary>A newer version exists and can be obtained and verified.</summary>
    UpdateAvailable = 0,

    /// <summary>Nothing declared is newer than what is installed.</summary>
    AlreadyNewest = 1,

    /// <summary>
    /// The Package is not installed, so there is nothing to update.
    /// </summary>
    /// <remarks>
    /// An answer rather than a problem: asking whether an uninstalled Package has an update
    /// is a reasonable question with a plain answer, and reporting it as a failure would put
    /// an error in front of a user who has simply not installed something yet.
    /// </remarks>
    NotInstalled = 2,

    /// <summary>
    /// Newer versions are declared and none of them can be obtained and verified.
    /// </summary>
    /// <remarks>
    /// The state every shipped Package is in today, because the integrity index carries
    /// placeholders. It must never be reported as <see cref="AlreadyNewest"/>: one says the
    /// user is up to date and the other says a newer version exists that this application
    /// refuses to install unverified, and only the second is true.
    /// </remarks>
    NewerVersionNotObtainable = 3,

    /// <summary>
    /// The declared versions could not be established, so nothing could be compared.
    /// </summary>
    /// <remarks>
    /// Distinct from <see cref="AlreadyNewest"/> for the same reason an empty search result
    /// is distinct from an unreadable catalog (§12.1): one is an answer and the other is the
    /// absence of one. <see cref="UpdateAvailability.Problems"/> carries why.
    /// </remarks>
    VersionsUnavailable = 4,
}

/// <summary>A request to update a Package to a newer version.</summary>
public sealed record UpdateRequest
{
    /// <summary>The installation being updated from. It is not modified or removed.</summary>
    /// <remarks>
    /// Carried so the previous configuration can be read and so the report can name both
    /// ends of the change. The update never writes to this installation — which is exactly
    /// why it needs no restore point (CR-23 as corrected).
    /// </remarks>
    public required InstallationRecord Current { get; init; }

    /// <summary>The version to install, resolved from the new declaration.</summary>
    /// <remarks>
    /// Its <see cref="InstallRequest.ConfigurationDefaults"/> are the <em>declared</em>
    /// defaults. What actually gets written is those defaults with the user's surviving
    /// values laid over them (CR-25).
    /// </remarks>
    public required InstallRequest Target { get; init; }
}

/// <summary>What an update did, and what it did to the user's settings.</summary>
public sealed record UpdateReport
{
    public required PackageId PackageId { get; init; }

    public required string FromVersion { get; init; }

    public required string ToVersion { get; init; }

    public required OperationResult Result { get; init; }

    /// <summary>The new version's root. The previous version's is untouched.</summary>
    public string? InstalledRoot { get; init; }

    public InstallationRecord? Record { get; init; }

    public bool FromCache { get; init; }

    /// <summary>Configuration keys whose user-set values survived, by name.</summary>
    public IReadOnlyList<string> CarriedForward { get; init; } = [];

    /// <summary>
    /// Configuration keys the new version no longer declares, so they could not be carried.
    /// </summary>
    /// <remarks>
    /// Named rather than dropped quietly (CR-25). Writing them would be worse: the new
    /// version's templates substitute only what it declares, so an orphan value would sit
    /// in the file doing nothing while the setting appeared to be preserved.
    /// </remarks>
    public IReadOnlyList<string> Dropped { get; init; } = [];

    /// <summary>
    /// True when the previous configuration could not be read, so nothing was carried.
    /// </summary>
    /// <remarks>
    /// The update still runs — refusing would trap a user for whom updating may be the
    /// fix — but this is reported rather than passed off as "there was nothing to carry".
    /// The two look identical in a result and mean opposite things.
    /// </remarks>
    public bool PreviousConfigurationUnreadable { get; init; }

    /// <summary>The version that is still installed after this update.</summary>
    /// <remarks>
    /// The same value as <see cref="FromVersion"/>, said deliberately rather than left to
    /// be inferred: it is the thing that makes an update safe to attempt, and a report that
    /// did not mention it would leave the user assuming the old version had gone.
    /// </remarks>
    public string PreviousVersionRetained => FromVersion;
}

/// <summary>A request to remove one installed version.</summary>
/// <remarks>
/// Separate from <see cref="PackageOperationRequest"/> because removal needs two things no
/// other operation does: the record that says what to delete, and the list of Packages
/// that would be left depending on something absent. Both are resolved before they arrive
/// — the Core does not read declarations (Rule 3).
/// </remarks>
public sealed record RemovalRequest
{
    /// <summary>The installation to remove.</summary>
    public required InstallationRecord InstallationRecord { get; init; }

    /// <summary>
    /// Steps the declaration defines for removal, already resolved. Often empty.
    /// </summary>
    /// <remarks>
    /// Empty is the normal case and not an error: the deletion itself is derived from the
    /// installation record, and no step kind deletes anything (`17` §3.5). A Package
    /// declares removal steps only when something must happen <em>first</em> — a vendor
    /// uninstaller, for instance. Treating an empty list as "nothing to do" would refuse
    /// the removal of every Package that ships as an archive.
    /// </remarks>
    public IReadOnlyList<ResolvedStep> Steps { get; init; } = [];

    /// <summary>
    /// Installed Packages that require this one, resolved by the caller.
    /// </summary>
    /// <remarks>
    /// Named in the approval, never used to block (CR-14 rule 5). It is the user's
    /// machine; what they may not have is a removal that happens without saying what it
    /// breaks.
    /// </remarks>
    public IReadOnlyList<PackageId> Dependants { get; init; } = [];

    /// <summary>The rendered configuration to capture before deleting it.</summary>
    public IReadOnlyList<string> ConfigurationFiles { get; init; } = [];

    /// <summary>The declared service definition, when the Package declares one.</summary>
    public ServiceDefinitionSnapshot? ServiceDefinition { get; init; }
}

/// <summary>What a removal deleted, kept, and left depending on nothing.</summary>
public sealed record RemovalReport
{
    public required PackageId PackageId { get; init; }

    public required string Version { get; init; }

    /// <summary>The outcome of the operation as a whole.</summary>
    public required OperationResult Result { get; init; }

    /// <summary>
    /// What was kept and why. Empty when the removal was total.
    /// </summary>
    /// <remarks>
    /// Surfaced on the report rather than left in the log because a user who removed a
    /// database server and finds its data directory still on disk needs to be told that
    /// this was a decision — otherwise they delete it by hand without knowing what it was.
    /// </remarks>
    public IReadOnlyList<RetainedPath> Retained { get; init; } = [];

    /// <summary>Packages that required the removed one, as named in the approval.</summary>
    public IReadOnlyList<PackageId> Dependants { get; init; } = [];

    /// <summary>True only when the operation succeeded and nothing was left behind.</summary>
    /// <remarks>
    /// Separate from <see cref="Result"/> on purpose. CR-14 rule 3 requires a removal that
    /// retained something to be reported as incomplete rather than as success — but
    /// retention is a <em>decision</em>, not a failure, and grading it as one would send
    /// the pipeline into a rollback that reinstalls a Package the user asked to remove.
    /// The operation succeeded at what it was permitted to do; this says what that came to.
    /// </remarks>
    public bool IsComplete => Result.IsSuccess && Retained.Count == 0;
}

/// <summary>A request to repair one installed version.</summary>
/// <remarks>
/// <para>
/// <b>CR-28 changed the shape of this request.</b> A repair used to arrive with its steps
/// already resolved and to retrieve nothing — which meant that every shipped declaration,
/// all three of which put <c>extractArchive</c> or <c>runInstaller</c> under <c>repair</c>,
/// was refused at planning time with <c>StepArtifactMissing</c>: before approval, before a
/// restore point, and for a reason no user could act on. A repair now retrieves its
/// artifact by the same path an installation uses, so the work arrives as a
/// <see cref="Plan"/> and is resolved after retrieval, exactly as
/// <see cref="InstallRequest"/> does and for the same reason (`14` §12.5 rule 4).
/// </para>
/// <para>
/// <see cref="Steps"/> survives beside it rather than being replaced, because a caller
/// that already holds resolved steps — the Repair Manager acting on a diagnostic finding —
/// still has nothing to wait for. The two are the alternatives
/// <see cref="PackageOperationRequest"/> already carries, not a second shape.
/// </para>
/// </remarks>
public sealed record RepairRequest
{
    /// <summary>The installation to repair.</summary>
    /// <remarks>
    /// It decides everything about this operation that a declaration does not: the version
    /// whose artifact is retrieved, and the root the steps resolve against. Re-deriving
    /// either from today's catalog would repair something other than what is installed
    /// (`14` §10.4, CR-14).
    /// </remarks>
    public required InstallationRecord InstallationRecord { get; init; }

    /// <summary>
    /// The declared repair steps, already resolved. Empty when <see cref="Plan"/> carries
    /// them instead.
    /// </summary>
    public IReadOnlyList<ResolvedStep> Steps { get; init; } = [];

    /// <summary>
    /// The declared repair work, resolved after the artifact has been retrieved and
    /// verified.
    /// </summary>
    /// <remarks>
    /// What the user is asked to approve, and what the steps that actually run are checked
    /// against before the first of them runs (§12.5 rule 4). The Core holds it without
    /// reading it (Rule 3). Null for a caller that supplied <see cref="Steps"/>.
    /// </remarks>
    public StepPlan? Plan { get; init; }

    /// <summary>
    /// The artifact this repair must retrieve, or null when its declared steps need none.
    /// </summary>
    /// <remarks>
    /// Null is the ordinary answer for a repair that only re-renders a configuration file
    /// or recreates a directory, and it is honoured rather than ignored: making every
    /// repair download the archive would spend a user's bandwidth on work no declared step
    /// consumes, and would put a network failure in the path of a repair that never needed
    /// the network. Only <c>extractArchive</c> and <c>runInstaller</c> act on the artifact
    /// (`17` §3.5), and the Package Definition layer decides which repairs contain one.
    /// </remarks>
    public DeclaredArtifact? Artifact { get; init; }

    /// <summary>The rendered configuration to capture before altering it.</summary>
    public IReadOnlyList<string> ConfigurationFiles { get; init; } = [];

    /// <summary>The declared service definition, when the Package declares one.</summary>
    public ServiceDefinitionSnapshot? ServiceDefinition { get; init; }

    /// <summary>
    /// The installation's configuration values, for re-establishing its service (CR-3).
    /// </summary>
    /// <remarks>
    /// A repair's declared steps re-declare the service (`17` §4.2) because a service entry
    /// can be lost — deleted by hand in the Services applet, or never created because the
    /// elevation prompt was declined at install. Re-registering it needs the same values the
    /// installation substituted, and those are the Package's configuration; without them the
    /// definition resolves to nothing and the repair would silently skip the one thing it was
    /// declared to fix.
    /// </remarks>
    public IReadOnlyDictionary<string, string> ConfigurationValues { get; init; } =
        new Dictionary<string, string>(StringComparer.Ordinal);
}

/// <summary>Where one version's artifact comes from, and what proves it is the right one.</summary>
/// <remarks>
/// <para>
/// The two values a retrieval needs that only a declaration states, kept together because
/// they are only ever meaningful together: a location with no integrity reference is an
/// artifact that would be retrieved and never verified, which is the remote-code-execution
/// path §12.5 exists to close. One nullable member on a request is a question a caller
/// answers once; two nullable members are two questions that can disagree.
/// </para>
/// <para>
/// <see cref="InstallRequest"/> states the same pair inline and required, because an
/// installation always retrieves. A repair does not always retrieve, which is the whole
/// reason this exists as a type (CR-28).
/// </para>
/// </remarks>
public sealed record DeclaredArtifact
{
    /// <summary>Where the artifact lives, as the declaration names it (CR-6).</summary>
    /// <remarks>
    /// Carried through unrewritten. The repository resolves it against the repository
    /// definitions; a caller that turned a bare file name into a URL would be deciding
    /// where artifacts come from in the layer furthest from those definitions.
    /// </remarks>
    public required string Location { get; init; }

    /// <summary>Other addresses serving the same file, in the order they are tried.</summary>
    public IReadOnlyList<string> AlternativeLocations { get; init; } = [];

    /// <summary>The entry in the shipped integrity index holding the expected hash.</summary>
    /// <remarks>
    /// The reference, never the hash itself. §12.6 keeps the two origins apart: the
    /// artifact comes from the vendor, and what it is checked against ships with this
    /// application.
    /// </remarks>
    public required string IntegrityReference { get; init; }
}

/// <summary>What a repair did, and whether it worked.</summary>
/// <remarks>
/// The verification is the point. `13` slice 2.13 requires repair to be verified
/// afterwards, and a repair that reports success without checking is the failure mode
/// `07` exists to prevent: the user is told the problem is fixed, stops investigating,
/// and meets it again later with one fewer reason to suspect this application.
/// </remarks>
public sealed record RepairReport
{
    public required PackageId PackageId { get; init; }

    public required string Version { get; init; }

    /// <summary>The outcome of running the declared repair steps.</summary>
    public required OperationResult Result { get; init; }

    /// <summary>
    /// Paths the installation record claims, that are still absent after the repair.
    /// </summary>
    /// <remarks>
    /// Relative to the versioned root, never absolute — `11` forbids surfacing machine
    /// internals at the presentation boundary.
    /// </remarks>
    public IReadOnlyList<string> StillMissing { get; init; } = [];

    /// <summary>True when the steps ran and nothing the record claims is missing.</summary>
    public bool IsVerified => Result.IsSuccess && StillMissing.Count == 0;
}

/// <summary>A request to look for an existing installation.</summary>
public sealed record DiscoveryRequest
{
    public required PackageId PackageId { get; init; }

    /// <summary>Where to look, resolved from the declaration.</summary>
    public required DiscoveryPlan Plan { get; init; }

    /// <summary>How to confirm the version, when the declaration says how.</summary>
    public VersionProbe? VersionProbe { get; init; }
}

/// <summary>What discovery found.</summary>
public sealed record DiscoveryOutcome
{
    public required PackageId PackageId { get; init; }

    /// <summary>Everything located, in the order the sources were searched.</summary>
    public required IReadOnlyList<DiscoveredInstallation> Found { get; init; }

    /// <summary>Conditions encountered while looking.</summary>
    public IReadOnlyList<Problem> Problems { get; init; } = [];
}

/// <summary>One existing installation.</summary>
public sealed record DiscoveredInstallation
{
    public required string Root { get; init; }

    public required string ExecutablePath { get; init; }

    /// <summary>Which source found it.</summary>
    public required string Source { get; init; }

    /// <summary>
    /// The confirmed version, or null when it could not be established.
    /// </summary>
    /// <remarks>
    /// Null is a real answer here and is reported as "found, version unknown". Guessing
    /// would let a Project resolve against a version that was never confirmed.
    /// </remarks>
    public string? Version { get; init; }
}

/// <summary>A request to verify one Package's requirements.</summary>
public sealed record DependencyCheckRequest
{
    public required PackageId PackageId { get; init; }

    /// <summary>What the Package requires, resolved from its declaration.</summary>
    public required IReadOnlyList<PackageRequirement> Requires { get; init; }

    /// <summary>What the Package is known not to work alongside.</summary>
    public IReadOnlyList<PackageConflict> ConflictsWith { get; init; } = [];
}

/// <summary>A required Package, with an optional inclusive version range.</summary>
public sealed record PackageRequirement
{
    public required PackageId PackageId { get; init; }

    /// <summary>Lowest acceptable version, inclusive. Null means unbounded below.</summary>
    public string? Minimum { get; init; }

    /// <summary>Highest acceptable version, inclusive. Null means unbounded above.</summary>
    public string? Maximum { get; init; }
}

/// <summary>A Package this one is known not to work alongside.</summary>
public sealed record PackageConflict
{
    public required PackageId PackageId { get; init; }

    /// <summary>A stable code, translated at the presentation boundary.</summary>
    public required string ReasonCode { get; init; }
}

/// <summary>The outcome of verification.</summary>
public sealed record DependencyReport
{
    public required PackageId PackageId { get; init; }

    /// <summary>Requirements that are not met.</summary>
    public required IReadOnlyList<UnmetRequirement> Unmet { get; init; }

    /// <summary>Installed Packages that conflict with this one.</summary>
    public required IReadOnlyList<PackageConflict> Conflicts { get; init; }

    /// <summary>True when nothing is missing and nothing conflicts.</summary>
    public bool IsSatisfied => Unmet.Count == 0 && Conflicts.Count == 0;
}

/// <summary>A requirement that is not met, and why.</summary>
public sealed record UnmetRequirement
{
    public required PackageRequirement Requirement { get; init; }

    /// <summary>Why it is unmet: absent, or present at the wrong version.</summary>
    public required UnmetReason Reason { get; init; }

    /// <summary>The versions that are installed, when any are.</summary>
    public IReadOnlyList<string> InstalledVersions { get; init; } = [];
}

/// <summary>Why a requirement is unmet.</summary>
/// <remarks>
/// Distinguished because the user's next action differs: one means install it, the
/// other means the wrong version is present and installing again will not help.
/// </remarks>
public enum UnmetReason
{
    /// <summary>Nothing is installed.</summary>
    NotInstalled = 0,

    /// <summary>Something is installed, but outside the required range.</summary>
    VersionOutOfRange = 1,
}

/// <summary>What is known about a Package right now.</summary>
public sealed record PackageStatus
{
    public required PackageId PackageId { get; init; }

    public required PackageState State { get; init; }

    /// <summary>The version that resolves, when one does.</summary>
    public string? ResolvedVersion { get; init; }

    /// <summary>Every installed version, newest first.</summary>
    public IReadOnlyList<string> InstalledVersions { get; init; } = [];
}
