using System.Globalization;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.VersionManager;

namespace DevServer.Core.Capabilities;

/// <summary>Reads the ports from the installations themselves, so one the user moved is right.</summary>
public sealed class RuntimeAddresses : IRuntimeAddresses
{
    private readonly IDeclaredDependencySource _dependencies;
    private readonly IVersionManager _versions;
    private readonly IPackageConfigurationStore _configuration;
    private readonly IServiceEndpointSource _endpoints;
    private readonly IPackageIndexSource _catalog;

    public RuntimeAddresses(
        IDeclaredDependencySource dependencies,
        IVersionManager versions,
        IPackageConfigurationStore configuration,
        IServiceEndpointSource endpoints,
        IPackageIndexSource catalog)
    {
        _dependencies = dependencies;
        _versions = versions;
        _configuration = configuration;
        _endpoints = endpoints;
        _catalog = catalog;
    }

    public async Task<IReadOnlyList<RuntimeAddress>> ForAsync(
        PackageId package,
        CancellationToken cancellationToken = default)
    {
        var found = new List<RuntimeAddress>();
        var catalog = await _catalog.ReadAsync(cancellationToken).ConfigureAwait(false);

        foreach (var requirement in _dependencies.Own(package).Value?.Requires ?? [])
        {
            var name = catalog.Value?.FirstOrDefault(entry => entry.PackageId == requirement.PackageId)?.Name
                ?? requirement.PackageId.Value;

            foreach (var record in await _versions.InstalledAsync(requirement.PackageId, cancellationToken).ConfigureAwait(false))
            {
                if (!PackageVersion.Satisfies(record.Version, requirement.Minimum, requirement.Maximum))
                {
                    continue;
                }

                var values = await _configuration
                    .ReadAsync(record.PackageId, record.Version, record.InstallRoot, cancellationToken)
                    .ConfigureAwait(false);

                if (values.Value is { } configuration &&
                    _endpoints.Endpoints(record.PackageId, configuration.Values) is [{ } endpoint, ..])
                {
                    found.Add(new RuntimeAddress(
                        $"{name} {record.Version}",
                        string.Create(CultureInfo.InvariantCulture, $"127.0.0.1:{endpoint.Port}")));
                }
            }
        }

        return found;
    }
}
