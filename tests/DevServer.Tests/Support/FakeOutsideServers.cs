using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.PackageManager;
using DevServer.Core.Modules.ServiceManager;
using DevServer.Core.Results;

namespace DevServer.Tests.Support;

/// <summary>Servers that somebody else installed, without Windows.</summary>
internal sealed class FakeOutsideServers(params InstalledService[] servers) : IOutsideServers
{
    public static InstalledService Server(string package, string instance)
    {
        var id = PackageId.TryCreate(package, out var known) ? known.Value : default;
        var record = FakeVersionManager.Record(id, instance) with { CreatedPaths = [], Outside = new OutsideServer($"DB${instance}", $@".\{instance}") };

        return new InstalledService
        {
            Subject = new ServiceSubject { Installation = record, ConfigurationValues = new Dictionary<string, string> { ["server"] = record.Outside!.Address } },
            Settings = OperationResult<PackageConfiguration>.Success(null!),
            Package = new PackageSummary { PackageId = id, Name = "Store Server", Type = PackageType.DatabaseServer, Revision = string.Empty, Versions = [] },
        };
    }

    public Task<IReadOnlyList<InstalledService>> ListAsync(CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<InstalledService>>(servers);

    public string? ServiceOf(ServiceName name) => servers
        .FirstOrDefault(entry => ServiceName.Derive(entry.Record.PackageId, entry.Record.Version) == name)?.Record.Outside!.Service;
}
