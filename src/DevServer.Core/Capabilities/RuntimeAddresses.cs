using System.Globalization;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;

namespace DevServer.Core.Capabilities;

/// <summary>Reads the ports from the installations themselves, so one the user moved is right.</summary>
public sealed class RuntimeAddresses : IRuntimeAddresses
{
    private readonly IDeclaredDependencySource _dependencies;
    private readonly IInstalledServices _installed;
    private readonly IServiceEndpointSource _endpoints;

    public RuntimeAddresses(
        IDeclaredDependencySource dependencies,
        IInstalledServices installed,
        IServiceEndpointSource endpoints)
    {
        _dependencies = dependencies;
        _installed = installed;
        _endpoints = endpoints;
    }

    public async Task<IReadOnlyList<RuntimeAddress>> ForAsync(
        PackageId package,
        CancellationToken cancellationToken = default)
    {
        var found = new List<RuntimeAddress>();

        foreach (var requirement in _dependencies.Own(package).Value?.Requires ?? [])
        {
            foreach (var entry in await _installed.OfAsync(requirement.PackageId, cancellationToken).ConfigureAwait(false))
            {
                if (PackageVersion.Satisfies(entry.Record.Version, requirement.Minimum, requirement.Maximum) &&
                    entry.Settings.Value is { } configuration &&
                    _endpoints.Endpoints(entry.Record.PackageId, configuration.Values) is [{ } endpoint, ..])
                {
                    found.Add(new RuntimeAddress(
                        entry.Title,
                        string.Create(CultureInfo.InvariantCulture, $"127.0.0.1:{endpoint.Port}")));
                }
            }
        }

        return found;
    }
}
