using DevServer.Core.Results;

namespace DevServer.Core.Abstractions;

/// <summary>
/// The operational data store (10-TECHNOLOGY_STACK.md: SQLite).
/// </summary>
/// <remarks>
/// <para>
/// Phase 1 delivers only the store's <em>bootstrap and schema-versioning mechanism</em>
/// — 09-IMPLEMENTATION_ROADMAP.md Phase 1 is "Core Infrastructure", and the tables for
/// Projects, Packages, Versions, Operation History and Diagnostics History belong to the
/// phases that introduce those concepts.
/// </para>
/// <para>
/// The contract deliberately exposes no query surface. Each module will declare its own
/// data contract, so no layer gains general access to the database
/// (14-SOLUTION_ARCHITECTURE.md §10.1).
/// </para>
/// </remarks>
public interface IOperationalStore
{
    /// <summary>The schema version currently applied to the store.</summary>
    int SchemaVersion { get; }

    /// <summary>True once <see cref="InitializeAsync"/> has completed successfully.</summary>
    bool IsInitialized { get; }

    /// <summary>
    /// Opens or creates the store and brings its schema up to date.
    /// </summary>
    /// <remarks>
    /// Each schema step is applied in its own transaction, so a failure cannot leave a
    /// half-migrated store (14-SOLUTION_ARCHITECTURE.md §10.6). Failure here is fatal
    /// to startup: the application cannot function without operational storage.
    /// </remarks>
    Task<OperationResult> InitializeAsync(CancellationToken cancellationToken = default);
}
