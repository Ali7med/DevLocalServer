using DevServer.Core.Domain;
using DevServer.Core.Modules.EnvironmentManager;
using DevServer.Core.Results;

namespace DevServer.Core.Abstractions;

/// <summary>
/// Reads and writes the Development Environments defined on this machine (`05`).
/// </summary>
/// <remarks>
/// <para>
/// Operational data, so SQLite (`10`). `10` lists neither Environments nor their supplied
/// Packages, so the rule that decides is the one CR-5 used to settle the same silence for
/// configuration: <b>operational data never in JSON, human-editable configuration never in
/// SQLite</b>. An Environment is a record this application creates, names and deletes
/// through its own interface — nobody opens it in an editor — which is exactly what
/// "Registered Projects" is, and `10` puts that in SQLite.
/// </para>
/// <para>
/// <b>What is stored is identity, name, creation time and the supplied Packages. There is
/// no status.</b> `05` lists "Current Status" under Environment Identity and it reads like
/// a column; it is not one (§21, CR-24's answer). A stored status is correct until the
/// moment someone removes a Package, and from then on it is a record asserting <c>Ready</c>
/// about an Environment that is not — a report the user cannot act on and cannot see is
/// wrong. Status is computed by <see cref="IEnvironmentOperations.ValidateAsync"/> from
/// what is stored plus what is installed, every time it is asked for.
/// </para>
/// <para>
/// <b>Nothing here carries a Project.</b> CR-24 removed the back-reference: the reference
/// runs Project → Environment and only that way. A stored back-reference would have to be
/// maintained, and would be wrong from the first time a Project was removed — while
/// "which Projects use this Environment" is a query that is always available and never
/// stale.
/// </para>
/// <para>
/// Declared here as a contract so the Environment Manager stays free of storage — and so
/// the behaviour that matters can be tested without one. Failures travel as
/// <see cref="OperationResult"/> and <see cref="Problem"/>, never as exceptions
/// (§17.3): a caller that has to react to a failed write needs a value it can inspect
/// rather than an exception it may not catch.
/// </para>
/// <para>
/// This is the first contract in this namespace to name a type from a module namespace.
/// The alternative was a parallel storage record holding the same four fields, and two
/// definitions of one concept drift — the store would keep accepting an Environment shaped
/// the way it was the day it was written, while the module's own shape moved on. §6.14
/// rule 3a would have placed <see cref="DevelopmentEnvironment"/> in L3 for exactly this
/// reason; it sits under the module namespace instead, and duplicating it here would not
/// fix that, only hide it.
/// </para>
/// </remarks>
public interface IEnvironmentStore
{
    /// <summary>One Environment by identity, or a reported absence.</summary>
    /// <remarks>
    /// An unknown identifier is reported, never answered with an Environment that supplies
    /// nothing. The two are not the same thing to a caller: an Environment supplying
    /// nothing is <c>Incomplete</c> and can be fixed by adding a Package, while an
    /// identifier nothing answers to means a Project points at something that no longer
    /// exists — and only one of those is fixed by editing the Environment.
    /// </remarks>
    Task<OperationResult<DevelopmentEnvironment>> GetAsync(
        EnvironmentId environmentId,
        CancellationToken cancellationToken = default);

    /// <summary>Every defined Environment, by name.</summary>
    Task<IReadOnlyList<DevelopmentEnvironment>> GetAllAsync(CancellationToken cancellationToken = default);

    /// <summary>Writes another name and other versions over an Environment that is stored already.</summary>
    /// <remarks>In one write, for the reason <see cref="AddAsync"/> gives. One that is not there is reported.</remarks>
    Task<OperationResult> ReplaceAsync(
        DevelopmentEnvironment environment,
        CancellationToken cancellationToken = default);

    /// <summary>Stores a newly defined Environment and everything it supplies.</summary>
    /// <remarks>
    /// The Environment and its supplied Packages are one write. An Environment stored
    /// without the Packages it supplies is not a partial success — it is an Environment
    /// that reports <c>Ready</c> while supplying nothing the Project needs.
    /// </remarks>
    Task<OperationResult> AddAsync(
        DevelopmentEnvironment environment,
        CancellationToken cancellationToken = default);

    /// <summary>Removes an Environment and everything it supplies.</summary>
    /// <remarks>
    /// Removing one that is not there succeeds (Rule 12). Only the named Environment goes:
    /// two Environments may supply the same Package, and that Package's row under the other
    /// Environment is a different row.
    /// </remarks>
    Task<OperationResult> RemoveAsync(
        EnvironmentId environmentId,
        CancellationToken cancellationToken = default);
}
