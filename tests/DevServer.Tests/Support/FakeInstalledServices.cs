using DevServer.Core.Abstractions;
using DevServer.Core.Domain;

namespace DevServer.Tests.Support;

/// <summary>What is installed, as a test arranges it.</summary>
internal sealed class FakeInstalledServices : IInstalledServices
{
    public List<InstalledService> Services { get; } = [];

    public Task<IReadOnlyList<InstalledService>> ListAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<InstalledService>>([.. Services]);

    public Task<IReadOnlyList<InstalledService>> OfAsync(PackageId package, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<InstalledService>>([.. Services.Where(service => service.Record.PackageId == package)]);
}
