using DevServer.Core.Domain;
using DevServer.Core.Modules.PackageManager;
using DevServer.Core.Results;

namespace DevServer.Core.Modules.EnvironmentManager;

/// <summary>
/// The Environment Manager's published contract (Section 6.10).
/// </summary>
/// <remarks>
/// <para>
/// The tenth module, added by CR-2. An Environment is a named set of Packages and versions
/// that <b>several Projects may share</b> (CR-24), so it cannot be part of any one of them
/// — every Project Manager operation would otherwise have to be careful not to mutate, on
/// behalf of one Project, something four others depend on.
/// </para>
/// <para>
/// It <b>defines, validates, reports and activates</b>. It never installs or configures
/// anything, and the enforcement is that there is no method here that could — the same way
/// Section 12.1 draws the Repository System's boundary by capability rather than by
/// discipline.
/// </para>
/// <para>
/// One edge out: Package Manager, for the one question this module cannot answer itself —
/// whether a Package is installed at a usable version. <b>Still no edge to the Service
/// Manager</b>, now that CR-46 has made activation real: the module starts services through
/// <c>ISuppliedServiceControl</c>, a capability contract belonging to no module, and the
/// states that depend on services still arrive as an argument the way resolved steps and
/// resolved requirements do.
/// </para>
/// </remarks>
public interface IEnvironmentOperations
{
    /// <summary>Creates an Environment.</summary>
    /// <remarks>
    /// It may be created incomplete — with a Package that is not installed, or with none at
    /// all. Refusing would make the order of work the user's problem: they would have to
    /// install everything before they could describe what they wanted. `05` has an
    /// <c>Incomplete</c> state precisely so that describing and satisfying can happen in
    /// either order.
    /// </remarks>
    Task<OperationResult<DevelopmentEnvironment>> CreateAsync(
        CreateEnvironmentRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>Gives an existing Environment another name or other versions (CR-75).</summary>
    /// <remarks>
    /// For every Project that shares it at once. That is what an update of one of its Packages means,
    /// and a second Environment beside it would leave one behind at every update.
    /// </remarks>
    Task<OperationResult> ChangeAsync(
        DevelopmentEnvironment environment,
        CancellationToken cancellationToken = default);

    /// <summary>One Environment by identity, or a reported absence.</summary>
    Task<OperationResult<DevelopmentEnvironment>> GetAsync(
        EnvironmentId environmentId,
        CancellationToken cancellationToken = default);

    /// <summary>Every defined Environment, by name.</summary>
    Task<IReadOnlyList<DevelopmentEnvironment>> ListAsync(
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Checks that everything the Environment supplies is installed and usable.
    /// </summary>
    /// <remarks>
    /// `05` requires this before a Project starts, and requires the detected problems to be
    /// reported. The status it returns is one of <see cref="EnvironmentStatus.Invalid"/>,
    /// <see cref="EnvironmentStatus.Incomplete"/> or <see cref="EnvironmentStatus.Ready"/>
    /// — never Running or Stopped, because nothing here observes a service.
    /// </remarks>
    Task<EnvironmentReport> ValidateAsync(
        EnvironmentId environmentId,
        CancellationToken cancellationToken = default);

    /// <summary>Reports the Environment's status, including what its services are doing.</summary>
    /// <remarks>
    /// Validation first: an Environment missing a Package is <c>Incomplete</c> whatever its
    /// services are doing, because reporting <c>Running</c> for an Environment that cannot
    /// be satisfied would describe a state the user cannot act on.
    /// </remarks>
    Task<EnvironmentReport> StatusAsync(
        EnvironmentStatusRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>Takes the definition away. The Packages in it and what runs stay as they are.</summary>
    /// <remarks>
    /// Whether a Project uses it is not known here (CR-24). A person deletes one through
    /// <c>IProjectOperations.RemoveEnvironmentAsync</c>, which knows.
    /// </remarks>
    Task<OperationResult> RemoveAsync(EnvironmentId environmentId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Reports whether a Project's requirements can be met by this Environment (CR-15).
    /// </summary>
    /// <remarks>
    /// This is `05`'s "when compatible", and it is the dependency check of `03` aimed at the
    /// Environment's package set instead of at the machine — the same rule and the same
    /// bounds, so there is one definition of "a usable version" in this application rather
    /// than two that drift.
    /// </remarks>
    Task<CompatibilityReport> CanAssignAsync(
        EnvironmentId environmentId,
        IReadOnlyList<PackageRequirement> requirements,
        CancellationToken cancellationToken = default);

    /// <summary>Starts every service the Environment supplies, in the order they depend on.</summary>
    /// <remarks>
    /// <para>
    /// <b>CR-46's answer, and each of its three parts is visible in what this returns.</b> The
    /// order is derived from the declared dependencies, ties settled by the
    /// <see cref="DevelopmentEnvironment.Supplies"/> order — nothing is stored, so an
    /// Environment cannot carry an order that contradicts what its Packages declare.
    /// </para>
    /// <para>
    /// <b>A failure is contained, not rolled back.</b> The service that fails stops along with
    /// the services that depend on it; everything independent of it starts and keeps running.
    /// That outcome is reported as <c>Partial</c>, listing what started and what did not —
    /// rolling the whole activation back would stop services that are running correctly and
    /// that other Projects sharing this Environment may be using.
    /// </para>
    /// <para>
    /// <b>Refused unless the Environment validates as <see cref="EnvironmentStatus.Ready"/>.</b>
    /// `05` requires validation before anything starts, and starting only the installed half of
    /// an incomplete Environment would leave it half-running on exactly the Packages a Project
    /// would then fail on.
    /// </para>
    /// <para>
    /// Everything it starts is recorded as started by a person (CR-16). An Environment holds no
    /// Project identifier (CR-24), so there is nothing else it could truthfully attribute a
    /// start to — a Project starting its own services does so through the Project Manager,
    /// which records itself.
    /// </para>
    /// </remarks>
    Task<OperationResult> ActivateAsync(
        EnvironmentId environmentId,
        CancellationToken cancellationToken = default);

    /// <summary>Stops every service the Environment supplies, in the reverse of that order.</summary>
    /// <remarks>
    /// Not validated first, unlike activation: an Environment that has become incomplete is
    /// precisely one whose services someone still wants stopped, and refusing because it is no
    /// longer Ready would leave them running with no way to stop them from here. A stop that
    /// fails does not stop the sweep — it is reported and the next one is attempted.
    /// </remarks>
    Task<OperationResult> DeactivateAsync(
        EnvironmentId environmentId,
        CancellationToken cancellationToken = default);
}

/// <summary>A named set of Packages and versions that Projects may share.</summary>
/// <remarks>
/// <b>It holds no reference to a Project</b>, and that absence is CR-24's answer rather than
/// an oversight. `05` said an Environment may reference "One Project" and also that several
/// Projects may share one; those cannot both hold. Dropping the back-reference costs
/// nothing — a Project knows its Environment, and "which Projects use this one" is a query
/// that is always available, while a stored back-reference has to be maintained and goes
/// wrong the first time a Project is removed.
/// </remarks>
public sealed record DevelopmentEnvironment
{
    public required EnvironmentId Id { get; init; }

    /// <summary>The name the user gave it. Never an identifier.</summary>
    public required string Name { get; init; }

    /// <summary>The Packages and versions this Environment supplies.</summary>
    public required IReadOnlyList<SuppliedPackage> Supplies { get; init; }

    /// <summary>When it was created, from the injected clock (Rule 12).</summary>
    public required DateTimeOffset CreatedAt { get; init; }

    /// <summary>
    /// Whether this application made it for a Project and nobody has given it a name since. One like that goes
    /// when the last Project leaves it, because it can be made again at any time and says nothing to anybody.
    /// </summary>
    public bool IsAutomatic { get; init; }
}

/// <summary>One Package an Environment supplies, at one version.</summary>
/// <remarks>
/// A single version rather than a range, because an Environment is an <em>answer</em>, not a
/// requirement: it is what the Projects sharing it will actually run against. A range here
/// would move the choice to whoever started a Project next, and two Projects sharing an
/// Environment would silently get different versions.
/// </remarks>
public sealed record SuppliedPackage
{
    public required PackageId PackageId { get; init; }

    public required string Version { get; init; }
}

/// <summary>A request to define an Environment.</summary>
public sealed record CreateEnvironmentRequest
{
    /// <summary>The name to show. Must not be blank; need not be unique.</summary>
    /// <remarks>
    /// Not unique, because identity is the identifier and two Environments called "PHP" are
    /// the user's business. Refusing a duplicate name would be this application deciding
    /// what the user may call their own things.
    /// </remarks>
    public required string Name { get; init; }

    public IReadOnlyList<SuppliedPackage> Supplies { get; init; } = [];

    /// <inheritdoc cref="DevelopmentEnvironment.IsAutomatic"/>
    public bool IsAutomatic { get; init; }
}

/// <summary>What is being asked about, and what its services are doing.</summary>
public sealed record EnvironmentStatusRequest
{
    public required EnvironmentId EnvironmentId { get; init; }

    /// <summary>
    /// The state of each service the Environment's Packages expose, resolved by the caller.
    /// </summary>
    /// <remarks>
    /// An argument rather than something this module observes, so reporting a status needs no
    /// edge to the Service Manager and does not depend on the capability activation uses. Empty
    /// means "nothing was observed", which yields a validation-only answer rather than
    /// <see cref="EnvironmentStatus.Stopped"/>: not knowing and knowing it is stopped are
    /// different, and only one of them should read as an Environment ready to be started.
    /// </remarks>
    public IReadOnlyList<ServiceState> ServiceStates { get; init; } = [];
}

/// <summary>What one of an Environment's services is doing.</summary>
public sealed record ServiceState
{
    public required PackageId PackageId { get; init; }

    public required bool IsRunning { get; init; }
}

/// <summary>An Environment's status, and everything behind it.</summary>
public sealed record EnvironmentReport
{
    public required EnvironmentId EnvironmentId { get; init; }

    public required EnvironmentStatus Status { get; init; }

    /// <summary>Packages the Environment supplies that are not installed or not usable.</summary>
    public IReadOnlyList<UnmetRequirement> Unmet { get; init; } = [];

    public IReadOnlyList<Problem> Problems { get; init; } = [];
}

/// <summary>The states of `05`. Closed — neither extended nor reduced.</summary>
public enum EnvironmentStatus
{
    /// <summary>Its own definition cannot be interpreted — the same Package supplied twice.</summary>
    /// <remarks>
    /// <para>
    /// Distinct from <see cref="Incomplete"/> because the two are fixed differently: an
    /// invalid Environment is <b>edited</b>, an incomplete one is satisfied by <b>installing
    /// something</b>. Conflating them would send the user to install a Package that is
    /// already there.
    /// </para>
    /// <para>
    /// <b>It is a defensive state, and it should stay one.</b> The store refuses to write a
    /// definition that supplies a Package twice, so nothing this build creates can be
    /// invalid. What reaches this state is stored data that <em>became</em> invalid: written
    /// by an older build, or edited by hand. That is the same reasoning
    /// <see cref="Domain.InstallationRecord"/> already carries — durable data outlives the
    /// build that wrote it, and code that assumes otherwise is code that trusts a row.
    /// </para>
    /// <para>
    /// So a validation that never returns this on a healthy machine is working, not dead:
    /// the two halves are a store that will not create the condition and a reader that will
    /// not be surprised by it. Removing either one is what makes the other unsafe.
    /// </para>
    /// </remarks>
    Invalid = 0,

    /// <summary>Something it supplies is not installed, or not at that version.</summary>
    Incomplete = 1,

    /// <summary>Everything it supplies is installed and usable.</summary>
    Ready = 2,

    /// <summary>Ready, and every service it exposes is running.</summary>
    Running = 3,

    /// <summary>Ready, services were observed, and none is running.</summary>
    /// <remarks>
    /// Reached only when service states were actually supplied. An Environment nobody asked
    /// about is <see cref="Ready"/>, not Stopped — reporting Stopped from an absence of
    /// information would assert something nothing had observed.
    /// </remarks>
    Stopped = 4,
}

/// <summary>Whether a Project's requirements can be met by an Environment (CR-15).</summary>
public sealed record CompatibilityReport
{
    public required EnvironmentId EnvironmentId { get; init; }

    /// <summary>Requirements the Environment does not meet, and why.</summary>
    /// <remarks>
    /// The reason matters: a Package the Environment does not supply at all is added to the
    /// Environment, while one supplied at the wrong version is a version somebody has to
    /// move. <see cref="UnmetReason"/> already draws that line for installed Packages, and
    /// reusing it keeps one meaning of "unmet" in this application.
    /// </remarks>
    public required IReadOnlyList<UnmetRequirement> Unmet { get; init; }

    public IReadOnlyList<Problem> Problems { get; init; } = [];

    /// <summary>True when every requirement is met.</summary>
    public bool IsCompatible => Unmet.Count == 0 && Problems.Count == 0;
}
