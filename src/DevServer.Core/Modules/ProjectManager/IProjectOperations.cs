using DevServer.Core.Abstractions;
using DevServer.Core.Domain;

// The one module edge §6.11 permits out of this module and this build uses. It is here for
// the Package Manager's published vocabulary as well as its behaviour: a requirement and an
// unmet requirement are described once, in the module that owns Packages, and restating them
// here would be a second description of "a usable version" that could disagree with the
// first (CR-15 already settled the same question for the Environment Manager).
using DevServer.Core.Modules.PackageManager;
using DevServer.Core.Results;

// The second edge §6.11 permits and this build now uses (CR-2; `14` §6.1, §6.10). Reused
// for the same reason the Package Manager's vocabulary is: `CanAssignAsync` and
// `CompatibilityReport` already describe "would this Environment work for this Project," and
// a second description of that question here could disagree with the first.
using DevServer.Core.Modules.EnvironmentManager;

namespace DevServer.Core.Modules.ProjectManager;

/// <summary>
/// The Project Manager's published contract (`14` §6.1, §6.13).
/// </summary>
/// <remarks>
/// <para>
/// One contract for the module, at the root of its namespace, with every workflow beneath
/// it — the arrangement `14` §6.14 rules 2 and 5a define, so that "reached only through its
/// published contract" is decidable by a test rather than asserted in a document.
/// </para>
/// <para>
/// <b>What this build covers.</b> §6.13 gives this module "register, import, identify,
/// configure, validate, start, stop, restart, report and remove", and all ten are built here.
/// Start, stop and restart were the last three: they were absent from this interface — rather
/// than present and refused — for as long as CR-3 left it undecided whether a local service is
/// a child process this application owns or a registered Windows service, because a method
/// that has never existed cannot be called by mistake. CR-3 chose the registered service, and
/// CR-43 and CR-46 settled how this module reaches one and in what order, so the three verbs
/// are here now and their shape is a bare verb over an identifier.
/// </para>
/// <para>
/// <b>The user's source tree is never written to.</b> That is the guarantee `04` states
/// twice — importing shall not modify the project files, removing shall not delete them —
/// and it holds here by capability rather than by care. The only contract this module holds
/// over that directory on the registration, identification, configuration and reporting
/// paths is <see cref="IProjectInspector"/>, which cannot write; the only contract that can
/// delete anything, <see cref="IProjectFileRemover"/>, is reachable from
/// <see cref="RemoveAsync"/> alone, only when the caller explicitly asks, and only after the
/// user approves.
/// </para>
/// <para>
/// <b>Three edges out, and all three of the ones §6.11 permits.</b> The Package Manager, for
/// the only question this module cannot answer itself — is that Package installed at a
/// version this Project can use; since CR-24 closed the gap `14` §6.10 recorded, the
/// Environment Manager, for whether an Environment meets a Project's requirements
/// (<see cref="AssignEnvironmentAsync"/> reuses <c>CanAssignAsync</c> rather than
/// re-deriving compatibility — one definition of "a usable version," not a second one kept
/// here); and, since CR-46 was answered, the Service Manager, which
/// <see cref="StartAsync"/>, <see cref="StopAsync"/> and <see cref="RestartAsync"/> act
/// through. That last one is not a convenience: it is the edge that records
/// <c>ServiceRequester.ForProject</c> against every start this module makes, which is the
/// fact CR-4 needs in order to stop only what this application started.
/// </para>
/// <para>
/// <b>CR-43 was answered on 2026-08-13, and its answer is that the edge list never grows past
/// those three.</b> A startable <c>ServiceSubject</c> needs an installation record the Version
/// Manager holds and configuration values the Configuration Manager resolves, and neither of
/// those modules is reachable from here. The owner chose a Category A capability contract —
/// <c>IProjectServiceResolver</c>, belonging to no module — over widening the edge set, so the
/// resolution arrives the way every other outward capability does and
/// <c>ModuleEdgeTests.PermittedEdges</c> is unchanged by the three verbs built on top of it.
/// </para>
/// <para>
/// <b>Verification is published as its own operation, and not folded into starting.</b>
/// `04` says the application shall verify required Packages <em>before</em> starting the
/// Project, and slice 3.7 is that verification while slice 3.8 is the start.
/// <see cref="StartAsync"/> does run it first — a start that skipped it would be starting a
/// Project this application had been told cannot run — but it stays callable on its own,
/// which is what a screen listing Projects wants and what a start that <em>contained</em> its
/// verification could never offer.
/// </para>
/// </remarks>
public interface IProjectOperations
{
    /// <summary>Registers a Project over a directory that already exists.</summary>
    /// <remarks>
    /// <para>
    /// Nothing is created on disk. `04` lists Register and Import as two operations and
    /// gives them no different behaviour, and nothing anywhere says registration scaffolds a
    /// project — source code management and build systems are explicitly out of `04`'s
    /// scope. So both record a Project over a directory the user already has, and the
    /// difference kept is which verb they used (<see cref="ProjectOrigin"/>).
    /// </para>
    /// <para>
    /// The type is supplied by the caller and not guessed. That is `04`'s manual selection
    /// — see <see cref="IdentifyTypeAsync"/> for why it is the only path this build has.
    /// </para>
    /// </remarks>
    Task<OperationResult<Project>> RegisterAsync(
        ProjectRegistrationRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>Imports an existing local project (`04`, Project Discovery).</summary>
    /// <remarks>
    /// <b>Byte for byte, the source tree is left as it was.</b> Import reads the location to
    /// confirm it is a directory and writes one row plus, later and only if the user
    /// configures something, one JSON file — both inside the application's own storage. It
    /// copies nothing, moves nothing and creates nothing inside the project: `04` says
    /// importing shall not modify the project files, and `04` never says an import copies
    /// anything, so this one does not (Rule 10).
    /// </remarks>
    Task<OperationResult<Project>> ImportAsync(
        ProjectRegistrationRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Identifies a Project's type from its structure. <b>Refused: no specification defines
    /// the structure, or the set of types.</b>
    /// </summary>
    /// <remarks>
    /// <para>
    /// `04` requires the application to "identify supported project types using their
    /// standard project structure whenever possible", and to let the user select the type
    /// manually when identification cannot be completed. <b>No document in this repository
    /// names a single file, directory or manifest that identifies any type</b>, and none
    /// defines the catalog of supported types either — `04` gives four examples in prose and
    /// stops.
    /// </para>
    /// <para>
    /// So automatic identification is refused rather than invented, and the manual path is
    /// built and complete. The alternative was to choose markers here — this file means that
    /// framework, that manifest means this runtime — and each of those is a product decision
    /// with a wrong answer that is silent: a repository carrying both markers, an
    /// application whose front end brings a second one, a type decided by whichever rule this
    /// application happened to check first. The user would not be told a choice had been
    /// made, because nothing would know one had. It would also put the names of specific
    /// development tools inside <c>DevServer.Core</c>, which Rule 3 forbids and the
    /// conformance suite fails the build over.
    /// </para>
    /// <para>
    /// Where identification belongs once it is defined is not in doubt: beside the
    /// declarations, in the Package Definition layer, which is already the one place that
    /// may hold a technology's shape (`14` §2.2, §5.6). What is missing is the data, not the
    /// home for it.
    /// </para>
    /// <para>
    /// This is the shape <see cref="EnvironmentManager.IEnvironmentOperations.ActivateAsync"/>
    /// uses for CR-3, and it is raised as a clarification request for the same reason: a
    /// refusal is visible and an assumption is not. What this operation still does is
    /// examine the location and report a directory that is not there — because that answer
    /// is knowable and manual selection cannot fix it.
    /// </para>
    /// </remarks>
    Task<ProjectTypeIdentification> IdentifyTypeAsync(
        string location,
        CancellationToken cancellationToken = default);

    /// <summary>Every registered Project, by name.</summary>
    Task<IReadOnlyList<Project>> ListAsync(CancellationToken cancellationToken = default);

    /// <summary>One Project by identity, or a reported absence.</summary>
    Task<OperationResult<Project>> GetAsync(
        ProjectId projectId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Reports a Project's status (`04`, Project Status Reporting).
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Observed, not remembered.</b> A Project that has been assigned an Environment is
    /// reported by asking the Service Manager what its services are doing right now:
    /// <see cref="ProjectStatus.Running"/> when every one of them that declares a service is
    /// running, <see cref="ProjectStatus.Stopped"/> when any of them is not. Nothing is stored
    /// when a start succeeds, for the reason `14` §21 gives about the Environment's status —
    /// a status this application wrote down is a status that is wrong as soon as anything else
    /// touches the machine, and the Windows Services applet is something else.
    /// </para>
    /// <para>
    /// <b><see cref="ProjectStatus.Registered"/> is still the answer for a Project with no
    /// Environment</b>, and <see cref="ProjectStatus.Failed"/> is still unreachable. A Project
    /// nobody has assigned an Environment to has no services to look at, and reporting it
    /// <c>Stopped</c> would assert something nothing had looked at; <c>Failed</c> means a start
    /// went wrong, which is a fact about an operation rather than about the machine, and this
    /// build keeps no record of past operations to read it from. Inventing one — treating "not
    /// running" as "failed" — would tell a user something broke when they simply had not
    /// started it.
    /// </para>
    /// <para>
    /// A Project whose services cannot be resolved at all — an Environment that has been
    /// deleted, a supplied Package that is not installed — is also <c>Registered</c>, carrying
    /// the reason as a reported condition. It is a Project that cannot run, which is what
    /// <see cref="VerifyRequirementsAsync"/> answers in detail; none of `04`'s four states
    /// says it, and <c>Failed</c> is the wrong one to borrow.
    /// </para>
    /// <para>
    /// A Project that is not registered is a reported absence rather than a state: `04`'s four
    /// states say nothing about a Project that does not exist, and pressing one of them into
    /// that role would invent a meaning for it.
    /// </para>
    /// </remarks>
    Task<OperationResult<ProjectReport>> StatusAsync(
        ProjectId projectId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// One Project's configuration — empty when it has never been configured.
    /// </summary>
    /// <remarks>
    /// Loaded on demand, which is stage 5 of `14` §11.5: only what startup genuinely needs
    /// is loaded at startup, and a Project's configuration is needed when that Project is
    /// operated on.
    /// </remarks>
    Task<OperationResult<ProjectConfiguration>> GetConfigurationAsync(
        ProjectId projectId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Replaces one Project's configuration, after validating it whole.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Validated before it is applied and applied whole or not at all — `05`'s two rules,
    /// and `14` §11.5 rules 2 and 3. A rejected set leaves the previous one exactly as it
    /// was: a half-applied set is the partially configured state Rule 13 exists to prevent,
    /// and it is worse here than a rejection, because the user would be looking at a
    /// configuration that is neither the old one nor the one they asked for.
    /// </para>
    /// <para>
    /// A replacement rather than a merge. `05` gives Project Configuration no keys and no
    /// defaults, so there is no basis on which to decide that an absent key means "leave the
    /// old value" rather than "remove it" — and a merge would make removing a setting
    /// impossible through this contract.
    /// </para>
    /// </remarks>
    Task<OperationResult<ProjectConfiguration>> ConfigureAsync(
        ConfigureProjectRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Removes a Project from the application — and its files only if explicitly requested
    /// and approved.
    /// </summary>
    /// <remarks>
    /// <para>
    /// `04`: "Removing a Project from the application shall not delete the project files
    /// unless explicitly requested by the user." The default of
    /// <see cref="RemoveProjectRequest.DeleteProjectFiles"/> is <see langword="false"/>, so
    /// the safe answer is what a caller gets by not thinking about it — and the destructive
    /// one requires a caller to have said so in a named field.
    /// </para>
    /// <para>
    /// Explicit is not the same as approved. Slice 3.10 requires approval before any
    /// deletion, so a request that asks for the files to go still passes through
    /// <see cref="IApprovalService"/> with the directory named in the effect, and a declined
    /// approval removes the registration and leaves every file alone. The two together are
    /// what `04`'s sentence means once it is code: the user asks, and then the user
    /// confirms what they are about to lose.
    /// </para>
    /// </remarks>
    Task<ProjectRemovalReport> RemoveAsync(
        RemoveProjectRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>The Packages a Project depends on (`04`, Project Dependencies).</summary>
    /// <remarks>
    /// Empty is ordinary: `04` says a Project <em>may</em> depend on one or more Packages,
    /// so depending on none is a state this application describes rather than a Project
    /// somebody failed to finish. An unknown identifier is reported instead, because "this
    /// Project requires nothing" and "there is no such Project" are the same empty list to a
    /// caller and lead somewhere completely different.
    /// </remarks>
    Task<OperationResult<IReadOnlyList<PackageRequirement>>> RequirementsAsync(
        ProjectId projectId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Replaces the Packages a Project depends on, after validating the set whole.
    /// </summary>
    /// <remarks>
    /// <para>
    /// `04` names Register, Import, Start, Stop, Restart and Remove as Project Operations
    /// and does not name this one — and it is here anyway, deliberately. A Project's
    /// dependencies are stated somewhere by somebody; if the only moment they can be stated
    /// is registration, then adding a dependency means removing the Project and registering
    /// it again, which loses its configuration and its identity for a change `04` treats as
    /// ordinary. `04` also names no operation that edits a Project's <em>configuration</em>,
    /// and <see cref="ConfigureAsync"/> exists for the same reason: the document lists
    /// responsibilities in one place and lifecycle verbs in another, and Project Dependencies
    /// is one of the responsibilities.
    /// </para>
    /// <para>
    /// The whole set, replaced whole. The same rule as
    /// <see cref="ConfigureAsync"/> and for the same reason: a Project verified against half
    /// a set is verified against requirements nobody stated.
    /// </para>
    /// </remarks>
    Task<OperationResult<IReadOnlyList<PackageRequirement>>> SetRequirementsAsync(
        SetProjectRequirementsRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Verifies that every Package the Project requires is installed at a usable version
    /// (`04`, Project Dependencies), naming the ones that are not.
    /// </summary>
    /// <remarks>
    /// <para>
    /// `04`: "The application shall verify required Packages before starting the Project."
    /// This is that verification, and it is a <b>question</b> — it installs nothing, changes
    /// nothing and asks for no approval. `03` draws the same line for a Package's own
    /// dependencies: verification, never resolution. Installing what is missing would be
    /// this application acting on a Project the user only asked about (Rule 10).
    /// </para>
    /// <para>
    /// It asks the Package Manager, which is the edge §6.11 permits, and applies
    /// <see cref="PackageVersion.Satisfies"/> — the same bound rule the installed-package
    /// check and the Environment's compatibility check use. There is one definition of "a
    /// usable version" in this application, and a private copy here is precisely how there
    /// would come to be three that disagree.
    /// </para>
    /// <para>
    /// <b>The answer is not a Project status.</b> `04`'s four states are Registered, Running,
    /// Stopped and Failed, and none of them means "cannot run yet" — an Environment has
    /// <c>Incomplete</c> for this and a Project does not. Reporting <c>Failed</c> for a
    /// Project whose requirements are unmet would say something went wrong when nothing has
    /// happened at all, so this is its own report and <see cref="StatusAsync"/> is unchanged.
    /// </para>
    /// </remarks>
    Task<OperationResult<ProjectRequirementReport>> VerifyRequirementsAsync(
        ProjectId projectId,
        CancellationToken cancellationToken = default);

    /// <summary>The Environment this Project is assigned to, if any (CR-24; `14` §6.10).</summary>
    /// <remarks>
    /// A pass-through of <see cref="IProjectStore.GetAssignedEnvironmentAsync"/>, reported
    /// rather than answered with <see langword="null"/> for an unregistered Project — the
    /// same reason <see cref="RequirementsAsync"/> is a result and not a bare list.
    /// </remarks>
    Task<OperationResult<EnvironmentId?>> AssignedEnvironmentAsync(
        ProjectId projectId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Assigns the Environment this Project runs in (`04`; CR-24), after confirming it meets
    /// the Project's requirements.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The gap `14` §6.10 recorded rather than filled: <c>CanAssignAsync</c> could always
    /// answer whether an Environment <em>would</em> work, and nothing followed it that kept
    /// the answer. This does — it asks the same question, through the same edge, and on a
    /// compatible Environment persists the reference `04` says a Project holds.
    /// </para>
    /// <para>
    /// Refused, and nothing written, when the Environment does not meet the Project's
    /// requirements — <see cref="ProblemCodes.ProjectEnvironmentIncompatible"/>, with the
    /// unmet requirements attached. `03` and CR-15 draw the same line for a Package's
    /// dependencies and an Environment's supplied set: a reference this application would
    /// immediately have to call unusable is not one it records.
    /// </para>
    /// <para>
    /// Assigning again overwrites the previous Environment rather than being refused —
    /// `04` states no rule against it, and a Project moving to a newer Environment is the
    /// ordinary case CR-24's "many Projects to one Environment" answer exists to serve.
    /// </para>
    /// </remarks>
    Task<OperationResult> AssignEnvironmentAsync(
        ProjectId projectId,
        EnvironmentId environmentId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Starts the Project (`04`, Project Operations) — every service its Environment supplies,
    /// in the order they depend on.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Requirements are verified first, and an unmet one refuses the start.</b> `04`: "The
    /// application shall verify required Packages before starting the Project." So this runs
    /// <see cref="VerifyRequirementsAsync"/> and stops at
    /// <see cref="ProblemCodes.ProjectRequirementsUnmet"/> with the unmet ones attached, rather
    /// than starting what it can and leaving the user to discover the rest.
    /// </para>
    /// <para>
    /// <b>A Project with no assigned Environment cannot start.</b> `04` requires a Project to
    /// reference the Environment it runs in; without one there is nothing to start, and
    /// reporting a start of nothing as a success would tell the user their Project is running.
    /// </para>
    /// <para>
    /// <b>One failure ends one branch and nothing else</b> — CR-46(b), in the owner's words:
    /// the failing service stops along with the services that depend on it, and the rest
    /// carries on and starts. So the result is <c>OperationResult.Partial</c>
    /// whenever some of it worked, naming both halves — Rule 13's requirement that a partly
    /// completed operation says which part. Neither of the alternatives was chosen: rolling
    /// back would stop services that are running correctly and that another Project sharing the
    /// Environment may be using, and stopping at the first failure would leave the rest
    /// unstarted for a reason unrelated to them.
    /// </para>
    /// <para>
    /// <b>Every start is recorded as this Project's</b> (<c>ServiceRequester.ForProject</c>),
    /// which is what lets CR-4's "stop only what this application started" be answered later by
    /// something that knows who asked.
    /// </para>
    /// </remarks>
    Task<OperationResult> StartAsync(
        ProjectId projectId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Stops the Project (`04`, Project Operations) — the same services, in the reverse order.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Reverse, and derived from the start order rather than from a second rule: a database
    /// stopped before the runtime talking to it is the half-written state Rule 13 exists to
    /// prevent.
    /// </para>
    /// <para>
    /// <b>Nothing is contained and nothing is skipped.</b> A service that will not stop does
    /// not prevent the next one — leaving the rest running because one would not stop is the
    /// opposite of what the user asked for, and unlike a start there is no state a later stop
    /// could corrupt.
    /// </para>
    /// <para>
    /// <b>It stops the Environment's services, including ones another Project is using.</b>
    /// CR-24 allows many Projects to share one Environment, so this is a real consequence and
    /// it is done plainly rather than by quietly skipping things — a Stop that left services
    /// running with no explanation is worse than one whose effect is visible. Whether it
    /// <em>should</em> skip them is <b>CR-48</b>, raised rather than answered here.
    /// </para>
    /// </remarks>
    Task<OperationResult> StopAsync(
        ProjectId projectId,
        CancellationToken cancellationToken = default);

    /// <summary>Restarts the Project (`04`, Project Operations): a whole stop, then a whole start.</summary>
    /// <remarks>
    /// <para>
    /// Not a restart of each service where it stands. That would bring a database down while
    /// the runtime talking to it is still up; the only ordering that avoids it is a stop in
    /// reverse followed by a start in order, which is what the two halves already are.
    /// </para>
    /// <para>
    /// <b>A service that would not stop did not restart</b>, whatever the start then reported —
    /// it was still running when the start reached it, so the Service Manager said "running"
    /// about something that never went down. It is reported as failed, because confirming a
    /// restart this application did not perform is the one answer worse than no answer.
    /// </para>
    /// <para>
    /// Requirements are verified first, on the same grounds as <see cref="StartAsync"/>: the
    /// second half of a restart is a start.
    /// </para>
    /// </remarks>
    Task<OperationResult> RestartAsync(
        ProjectId projectId,
        CancellationToken cancellationToken = default);
}

/// <summary>A request to replace the Packages a Project depends on.</summary>
public sealed record SetProjectRequirementsRequest
{
    public required ProjectId ProjectId { get; init; }

    /// <summary>
    /// The complete set of required Packages. Empty clears them.
    /// </summary>
    /// <remarks>
    /// At most one entry per Package. Two entries are two ranges over one Package and `04`
    /// says nothing about which applies — intersecting them, taking the first and taking the
    /// widest are three different answers, and choosing one here would settle a
    /// specification's silence by implementation. Refused for the same reason an Environment
    /// refuses to supply one Package twice.
    /// </remarks>
    public required IReadOnlyList<PackageRequirement> Requires { get; init; }
}

/// <summary>Whether a Project's required Packages are present, and what is missing.</summary>
/// <remarks>
/// Reuses <see cref="UnmetRequirement"/> rather than describing the same finding again.
/// `03` established that "unmet" has two meanings the user acts on differently — nothing
/// installed, or the wrong version installed — and CR-15 already reused it for the
/// Environment. A third vocabulary for one idea is how a screen ends up mapping three
/// enumerations onto one sentence.
/// </remarks>
public sealed record ProjectRequirementReport
{
    public required ProjectId ProjectId { get; init; }

    /// <summary>
    /// The required Packages that are not installed, or not at a usable version.
    /// </summary>
    /// <remarks>
    /// Named, which is what slice 3.7 asks for. A verification that reported only "this
    /// Project cannot start" would leave the user to work out which of five Packages it
    /// meant, and this application already knows.
    /// </remarks>
    public required IReadOnlyList<UnmetRequirement> Unmet { get; init; }

    /// <summary>How many Packages were checked, met or not.</summary>
    /// <remarks>
    /// Carried so that "nothing is missing" and "nothing was required" stay distinguishable.
    /// Both leave <see cref="Unmet"/> empty and they are different answers: one is a Project
    /// ready to run, the other is a Project nobody has told this application anything about.
    /// </remarks>
    public required int Checked { get; init; }

    /// <summary>Conditions met while verifying, including anything that could not be asked.</summary>
    public IReadOnlyList<Problem> Problems { get; init; } = [];

    /// <summary>True when every required Package is installed at a usable version.</summary>
    /// <remarks>
    /// False whenever a requirement could not be <em>checked</em>, not only when one is
    /// unmet. A Package whose state could not be established is not a Package known to be
    /// present, and answering true would be this application vouching for something it
    /// failed to look at.
    /// </remarks>
    public bool IsSatisfied => Unmet.Count == 0 && Problems.Count == 0;
}

/// <summary>A request to register or import a Project.</summary>
/// <remarks>
/// One request type for both operations, because `04` gives the two the same inputs and
/// defines no behavioural difference between them. Which operation was called is recorded on
/// the Project as its <see cref="ProjectOrigin"/>; nothing else about the two differs, and a
/// second request type would suggest something did.
/// </remarks>
public sealed record ProjectRegistrationRequest
{
    /// <summary>The name to show. Must not be blank; need not be unique.</summary>
    /// <remarks>
    /// Not unique, because `04` lists Unique Identifier and Name as separate things and two
    /// Projects called "shop" are the user's business. Blank is refused: the identifier is
    /// never shown, so two blank rows are two things the user cannot tell apart in the only
    /// place they will ever see them.
    /// </remarks>
    public required string Name { get; init; }

    /// <summary>The directory the Project's files live in. Must already exist.</summary>
    /// <remarks>
    /// <para>
    /// Required to exist and to be a directory. `04` does not say so in terms, and this is
    /// the reading taken: a Project is "a local development application", a path that is not
    /// there is not one, and recording it would produce a Project whose every later
    /// operation fails at the point of use rather than at the point of the check
    /// (`14` §17.4 rule 2).
    /// </para>
    /// <para>
    /// It need not be unique. Nothing in `04` forbids registering one directory twice, and
    /// refusing it would be this application inventing a constraint the specification does
    /// not have — the same reasoning that lets two Environments share a name.
    /// </para>
    /// </remarks>
    public required string Location { get; init; }

    /// <summary>
    /// What kind of Project this is (`04`, Supported Project Types).
    /// </summary>
    /// <remarks>
    /// Supplied, never guessed — this <em>is</em> `04`'s manual selection, and in this build
    /// it is the only path there is (see <see cref="IProjectOperations.IdentifyTypeAsync"/>).
    /// It is an opaque <see cref="ProjectType"/> rather than a choice from an enumeration of
    /// tool names, so the Core holds no development tool's name (Rule 3); which values are
    /// offered to the user is decided by whatever holds the catalog of supported types,
    /// which no document yet defines.
    /// </remarks>
    public required ProjectType Type { get; init; }
}

/// <summary>What identification could establish about a location.</summary>
public sealed record ProjectTypeIdentification
{
    /// <summary>The location examined, resolved to an absolute path.</summary>
    public required string Location { get; init; }

    /// <summary>
    /// The type identified, or <see langword="null"/> when none was.
    /// </summary>
    /// <remarks>
    /// Always <see langword="null"/> in this build. Nullable rather than a "nothing"
    /// <see cref="ProjectType"/> value, so a caller cannot pass the answer straight into a
    /// registration request and record a Project whose type nobody chose — the absence has
    /// to be handled to get past the compiler.
    /// </remarks>
    public ProjectType? Type { get; init; }

    /// <summary>
    /// Whether the user must now choose the type themselves (`04`, Project Identification).
    /// </summary>
    /// <remarks>
    /// True when the location was examined and no type could be established — which, while
    /// identification is refused, is every existing directory. False when the location
    /// itself is the problem: manual selection does not fix a folder that is not there, and
    /// offering it would send the user to answer the wrong question.
    /// </remarks>
    public required bool RequiresManualSelection { get; init; }

    /// <summary>Why identification ended where it did.</summary>
    public IReadOnlyList<Problem> Problems { get; init; } = [];
}

/// <summary>A Project's reported status.</summary>
public sealed record ProjectReport
{
    public required ProjectId ProjectId { get; init; }

    /// <summary>
    /// One of `04`'s four states, observed. Never <see cref="ProjectStatus.Failed"/>.
    /// </summary>
    public required ProjectStatus Status { get; init; }

    /// <summary>Conditions encountered while reporting.</summary>
    public IReadOnlyList<Problem> Problems { get; init; } = [];
}

/// <summary>A request to replace one Project's configuration.</summary>
public sealed record ConfigureProjectRequest
{
    public required ProjectId ProjectId { get; init; }

    /// <summary>
    /// The complete set of values, keyed by names this application does not interpret.
    /// </summary>
    /// <remarks>
    /// The complete set, not a delta — see
    /// <see cref="IProjectOperations.ConfigureAsync"/> for why a merge cannot be defined
    /// while `05` names no keys.
    /// </remarks>
    public required IReadOnlyDictionary<string, string> Values { get; init; }
}

/// <summary>A request to remove a Project.</summary>
public sealed record RemoveProjectRequest
{
    public required ProjectId ProjectId { get; init; }

    /// <summary>
    /// Whether the user has explicitly asked for the project's own files to be deleted.
    /// </summary>
    /// <remarks>
    /// Defaults to <see langword="false"/>, which is `04`'s default in code: a caller who
    /// does not think about this gets the non-destructive behaviour, and the destructive one
    /// cannot be reached without naming it. It is still subject to approval — asking is not
    /// the same as confirming.
    /// </remarks>
    public bool DeleteProjectFiles { get; init; }
}

/// <summary>What a removal removed, and what it left alone.</summary>
public sealed record ProjectRemovalReport
{
    public required ProjectId ProjectId { get; init; }

    /// <summary>The outcome of the operation as a whole.</summary>
    /// <remarks>
    /// Partial when the registration went and the files did not, per Rule 13: what completed
    /// and what did not are both named, because a user whose Project has disappeared from
    /// the list but whose folder is still on disk needs to know which half happened.
    /// </remarks>
    public required OperationResult Result { get; init; }

    /// <summary>The directory the Project pointed at, whatever became of it.</summary>
    public required string Location { get; init; }

    /// <summary>
    /// True only when the files were requested, approved and actually deleted.
    /// </summary>
    /// <remarks>
    /// The property that has to be right. False is the answer in every ordinary removal, and
    /// it is what `04`'s guarantee looks like from the caller's side: the Project is gone
    /// from the application and every file the user wrote is exactly where they left it.
    /// </remarks>
    public required bool ProjectFilesDeleted { get; init; }
}
