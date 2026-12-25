using DevServer.Core.Domain;
using DevServer.Core.Results;

namespace DevServer.Core.Abstractions;

/// <summary>Installs Packages with the settings this application would suggest (CR-68).</summary>
/// <remarks>
/// For when the user asked for something that needs them. Whoever wants another version, port or
/// folder installs from the Packages page. The user is asked once for all of them, and every operation still
/// asks for itself and is answered from that (<see cref="IApprovalService.RequestTogetherAsync"/>).
/// </remarks>
public interface IPackageInstaller
{
    /// <summary>
    /// What <see cref="InstallAsync"/> would install now, in its order, with what each needs before it. Changes nothing
    /// and asks nobody. Empty when everything is there.
    /// </summary>
    Task<OperationResult<IReadOnlyList<ApprovalItem>>> PreviewAsync(
        IReadOnlyList<WantedPackage> wanted, CancellationToken cancellationToken = default);

    /// <summary>
    /// Installs each of them that is not there yet, and before it whatever it needs. Stops at the
    /// first that fails or is declined; what was installed until then stays.
    /// </summary>
    Task<OperationResult<IReadOnlyList<InstallationRecord>>> InstallAsync(
        IReadOnlyList<WantedPackage> wanted,
        IProgress<InstallProgress>? progress = null,
        CancellationToken cancellationToken = default);
}

/// <param name="Version">Null for the newest that can be had.</param>
public sealed record WantedPackage(PackageId PackageId, string? Version = null)
{
    /// <summary>
    /// Take another version of the same release line when this one is not offered any more, or is not
    /// installed and that one is.
    /// </summary>
    public bool OrSameLine { get; init; }
}

/// <param name="Name">The product and the version being installed.</param>
/// <param name="Download">Null while nothing is downloaded.</param>
public sealed record InstallProgress(string Name, RetrievalProgress? Download = null);
