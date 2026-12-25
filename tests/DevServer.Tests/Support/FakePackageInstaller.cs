using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Results;

namespace DevServer.Tests.Support;

/// <summary>Installs nothing, and remembers what was asked for.</summary>
internal sealed class FakePackageInstaller : IPackageInstaller
{
    public List<PackageId> Installed { get; } = [];

    public Problem? Refusal { get; set; }

    /// <summary>What becomes of an installation, for a test that looks at what is there afterwards.</summary>
    public Action<PackageId>? Installing { get; set; }

    public Task<OperationResult<IReadOnlyList<ApprovalItem>>> PreviewAsync(
        IReadOnlyList<WantedPackage> wanted, CancellationToken cancellationToken = default) =>
        Task.FromResult(OperationResult<IReadOnlyList<ApprovalItem>>.Success([]));

    public Task<OperationResult<IReadOnlyList<InstallationRecord>>> InstallAsync(
        IReadOnlyList<WantedPackage> wanted, IProgress<InstallProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        if (Refusal is { } refusal)
        {
            return Task.FromResult(OperationResult<IReadOnlyList<InstallationRecord>>.Failure(refusal));
        }

        foreach (var package in wanted)
        {
            Installed.Add(package.PackageId);
            Installing?.Invoke(package.PackageId);
        }

        return Task.FromResult(OperationResult<IReadOnlyList<InstallationRecord>>.Success([]));
    }
}
