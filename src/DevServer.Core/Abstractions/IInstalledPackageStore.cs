using DevServer.Core.Domain;
using DevServer.Core.Results;

namespace DevServer.Core.Abstractions;

/// <summary>
/// Reads and writes the record of what is installed on this machine.
/// </summary>
/// <remarks>
/// <para>
/// Operational data, so SQLite (`10`). Declared here as a contract so the modules that
/// consume it stay free of storage — and so the behaviour that matters can be tested
/// without one.
/// </para>
/// <para>
/// What is stored is the <see cref="InstallationRecord"/>: what an installation
/// actually did, not a reference to what a declaration currently says it would do
/// (§10.4).
/// </para>
/// </remarks>
public interface IInstalledPackageStore
{
    /// <summary>Every installation record for a Package, in no guaranteed order.</summary>
    Task<IReadOnlyList<InstallationRecord>> GetAsync(
        PackageId packageId,
        CancellationToken cancellationToken = default);

    /// <summary>Every installation record, across all Packages.</summary>
    Task<IReadOnlyList<InstallationRecord>> GetAllAsync(CancellationToken cancellationToken = default);

    /// <summary>Records a completed installation.</summary>
    Task<OperationResult> AddAsync(
        InstallationRecord record,
        CancellationToken cancellationToken = default);

    /// <summary>Removes the record of one installed version.</summary>
    Task<OperationResult> RemoveAsync(
        PackageId packageId,
        string version,
        CancellationToken cancellationToken = default);
}
