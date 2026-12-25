using DevServer.Core.Domain;

// The requirement type of the Package Manager's published contract, not a second
// description of one. `04` says a Project may depend on Packages and gives no shape for the
// dependency; the shape that exists is `PackageRequirement`, the Environment Manager already
// speaks it (CR-15), and a `ProjectPackageRequirement` declared here would be the third
// spelling of one idea — the point at which "a usable version" starts meaning two things.
using DevServer.Core.Modules.PackageManager;
using DevServer.Core.Results;

namespace DevServer.Core.Abstractions;

/// <summary>
/// Reads and writes the Projects registered on this machine (`04`).
/// </summary>
/// <remarks>
/// <para>
/// Operational data, so SQLite. This one is not an inference: `10-TECHNOLOGY_STACK.md`
/// lists <b>Registered Projects</b> among the SQLite responsibilities by name, and CR-5
/// confirms the split it belongs to — operational data never in JSON, human-editable
/// configuration never in SQLite. A registration is a record this application creates,
/// names and deletes through its own interface; nobody opens it in an editor. The values a
/// developer <em>does</em> edit are <see cref="IProjectConfigurationStore"/>'s, and they
/// live in JSON.
/// </para>
/// <para>
/// <b>What is stored is identity, name, location, type, origin and the moment of
/// registration. There is no status.</b> `04` lists "Current Status" under Project Identity
/// and it reads like a column; it is not one, for the reason `14` §21 gives about the
/// identical sentence in `05` — a stored status is right until something stops, and is
/// thereafter a row asserting <c>Running</c> about a Project that is not. Status is
/// reported by the module, computed from what is stored, every time it is asked for.
/// </para>
/// <para>
/// <b>Nothing here touches the user's source tree.</b> This contract moves rows; the
/// directory a Project points at is read through <see cref="IProjectInspector"/> and is
/// never written by anything the Project Manager holds, except the one deletion the user
/// explicitly asks for and approves. That is what makes `04`'s "importing shall not modify
/// the project files" a property of the shape of the code rather than of everybody's care.
/// </para>
/// <para>
/// Declared here as a contract so the Project Manager stays free of storage, and so the
/// behaviour that matters can be tested without a database. Failures travel as
/// <see cref="OperationResult"/> and <see cref="Problem"/>, never as exceptions (`14`
/// §17.3): a caller that has to react to a failed write needs a value it can inspect rather
/// than an exception it may not catch.
/// </para>
/// </remarks>
public interface IProjectStore
{
    /// <summary>One Project by identity, or a reported absence.</summary>
    /// <remarks>
    /// An unknown identifier is reported, never answered with an empty Project. The two are
    /// not the same to a caller: a Project that has no configuration yet is ordinary and is
    /// fixed by setting one, while an identifier nothing answers to means something is
    /// pointing at a registration that no longer exists — and only one of those is fixed by
    /// editing a Project.
    /// </remarks>
    Task<OperationResult<Project>> GetAsync(
        ProjectId projectId,
        CancellationToken cancellationToken = default);

    /// <summary>Every registered Project, by name.</summary>
    Task<IReadOnlyList<Project>> GetAllAsync(CancellationToken cancellationToken = default);

    /// <summary>Records a newly registered or imported Project.</summary>
    /// <remarks>
    /// An identity already taken is reported rather than overwritten. Overwriting would
    /// repoint an existing Project at a different directory from a call that believed it was
    /// creating a new one — and the configuration file named after that identity would then
    /// belong to a Project nobody registered.
    /// </remarks>
    Task<OperationResult> AddAsync(
        Project project,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Writes another name and another kind over a Project that is stored. Everything else about it stays, and one that
    /// is not there is reported.
    /// </summary>
    Task<OperationResult> ChangeAsync(
        ProjectId projectId, string name, ProjectType type, CancellationToken cancellationToken = default);

    /// <summary>Removes a Project's registration.</summary>
    /// <remarks>
    /// <b>The registration only.</b> This deletes a row; it does not touch the directory the
    /// row named, and it has no way to — `04` requires that removing a Project not delete
    /// the project files, and a store that could delete them is a store that eventually
    /// does. Removing one that is not there succeeds (Rule 12): a removal resumed after an
    /// interrupted run reaches this call with the row already gone, and reporting that as a
    /// failure would turn finished work into work the user is told to investigate.
    /// </remarks>
    Task<OperationResult> RemoveAsync(
        ProjectId projectId,
        CancellationToken cancellationToken = default);

    /// <summary>The Packages a Project requires, in the order they were set.</summary>
    /// <remarks>
    /// <para>
    /// Stored apart from the Project rather than on it, for the reason the Environment's
    /// supplied Packages are: it is a set of rows about one Project, not a field of one, and
    /// a Project that requires nothing is the ordinary case rather than a gap.
    /// </para>
    /// <para>
    /// A Project that is not registered is reported, never answered with an empty list. The
    /// two are indistinguishable on the way back — both are "requires nothing" — and only
    /// one of them means the caller is holding an identifier that no longer exists. That
    /// distinction is the whole reason this returns a result rather than a list.
    /// </para>
    /// </remarks>
    Task<OperationResult<IReadOnlyList<PackageRequirement>>> GetRequirementsAsync(
        ProjectId projectId,
        CancellationToken cancellationToken = default);

    /// <summary>Replaces the set of Packages a Project requires.</summary>
    /// <remarks>
    /// <para>
    /// A replacement, applied whole or not at all. `04` gives no operation that edits one
    /// requirement, and a partially written set is the half-configured state Rule 13 exists
    /// to prevent — worse here than a refusal, because a Project would then be verified
    /// against requirements that are neither the old ones nor the ones the caller asked for.
    /// </para>
    /// <para>
    /// An empty set is a legitimate value and clears the requirements, because `04` says a
    /// Project <em>may</em> depend on Packages: a Project that depends on none is a Project
    /// this application must be able to describe.
    /// </para>
    /// </remarks>
    Task<OperationResult> SetRequirementsAsync(
        ProjectId projectId,
        IReadOnlyList<PackageRequirement> requirements,
        CancellationToken cancellationToken = default);

    /// <summary>The Environment this Project is assigned to, if any (CR-24; `14` §6.10).</summary>
    /// <remarks>
    /// A Project that is not registered is reported, for the same reason
    /// <see cref="GetRequirementsAsync"/> is: "assigned to nothing" and "does not exist" are
    /// not the same fact, and only a result can tell a caller which one it is looking at.
    /// </remarks>
    Task<OperationResult<EnvironmentId?>> GetAssignedEnvironmentAsync(
        ProjectId projectId,
        CancellationToken cancellationToken = default);

    /// <summary>Records, or clears, the Environment this Project is assigned to.</summary>
    /// <remarks>
    /// A null identifier clears the assignment, the way an empty set clears requirements —
    /// `04` never says an assignment is permanent, and a Project between Environments is not
    /// an error state. Whether the identifier names an Environment that still exists is not
    /// this store's question: <c>ProjectEnvironmentAssigner</c> confirms that through
    /// the Environment Manager before this is ever called, the same trust boundary
    /// <see cref="AddAsync"/> already draws around <see cref="Project"/> itself.
    /// </remarks>
    Task<OperationResult> SetAssignedEnvironmentAsync(
        ProjectId projectId,
        EnvironmentId? environmentId,
        CancellationToken cancellationToken = default);
}
