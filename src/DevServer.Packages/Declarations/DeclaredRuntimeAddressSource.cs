using System.Globalization;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;

namespace DevServer.Packages.Declarations;

/// <summary>
/// Offers a Package's installed dependency's service address, out of the declarations (CR-39).
/// </summary>
/// <remarks>
/// <para>
/// The Package Definition layer's answer to "the application already knows where the runtime
/// listens, so it should not ask" (Rule 12). It walks the chain CR-40 completed — the Package
/// being configured, its declared dependencies, and each dependency's declared service — and
/// reports <c>127.0.0.1:{port}</c> for the first installed dependency that declares a service.
/// </para>
/// <para>
/// <b>The port is read once, not a second time.</b> It is resolved through
/// <see cref="IServiceEndpointSource"/> — the same projection the port-conflict rule reads —
/// against the dependency's own declared suggestions, so "what will this dependency's service
/// bind" has one answer in this layer rather than two that could disagree about the same
/// declaration.
/// </para>
/// <para>
/// A projection over the loaded catalog and the installed set it is handed, performing no IO
/// (<c>14</c> §5.6): the arrangement <see cref="DeclaredServiceEndpointSource"/> and
/// <see cref="DeclaredRequirementSource"/> already establish.
/// </para>
/// </remarks>
public sealed class DeclaredRuntimeAddressSource : IDeclaredRuntimeAddressSource
{
    /// <summary>
    /// The placeholder a server substitutes for the address it forwards dynamic requests to.
    /// </summary>
    /// <remarks>
    /// Known here because this is the layer that interprets the declaration format's
    /// placeholder vocabulary — the same layer that already names <c>root</c>, <c>version</c>
    /// and <c>dataDir</c>. It is not a tool name and it never travels above this seam: the
    /// caller receives a name-to-value map and lays each value over a field of the same name,
    /// so no layer above knows a runtime address from a port.
    /// </remarks>
    public const string RuntimeAddressPlaceholder = "runtimeAddress";

    /// <summary>The gateway is on this machine, so the address is loopback.</summary>
    private const string LoopbackHost = "127.0.0.1";

    private readonly PackageCatalogProvider _provider;
    private readonly IServiceEndpointSource _endpoints;

    public DeclaredRuntimeAddressSource(PackageCatalogProvider provider, IServiceEndpointSource endpoints)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(endpoints);

        _provider = provider;
        _endpoints = endpoints;
    }

    /// <inheritdoc />
    public IReadOnlyDictionary<string, string> Offered(PackageId packageId, IReadOnlyCollection<PackageId> installed)
    {
        ArgumentNullException.ThrowIfNull(installed);

        var none = new Dictionary<string, string>(StringComparer.Ordinal);

        // Read before the catalog is loaded is a defect elsewhere; here it is simply nothing
        // to offer, because a screen building itself has no standing to fail over startup order.
        if (!_provider.IsLoaded)
        {
            return none;
        }

        var catalog = _provider.Current;
        var found = catalog.Find(packageId);

        if (!found.IsSuccess || found.Value is not { } declaration)
        {
            return none;
        }

        foreach (var dependency in declaration.DependsOn)
        {
            // Only a dependency that is actually installed, and never the address of something
            // absent (CR-39). A declared-but-uninstalled runtime is offered nothing, so the
            // field stays empty and the CR-29b refusal applies as it would for any value the
            // developer has not supplied.
            if (!installed.Contains(dependency.PackageId))
            {
                continue;
            }

            var dependencyDeclaration = catalog.Find(dependency.PackageId);

            if (!dependencyDeclaration.IsSuccess || dependencyDeclaration.Value is not { } required)
            {
                continue;
            }

            // The dependency's declared service port, resolved against the dependency's own
            // suggestions — the same reading the port-conflict rule takes. A dependency that
            // declares no service, or whose port does not resolve, offers nothing.
            var endpoints = _endpoints.Endpoints(dependency.PackageId, required.Defaults);

            if (endpoints.Count == 0)
            {
                continue;
            }

            return new Dictionary<string, string>(StringComparer.Ordinal)
            {
                [RuntimeAddressPlaceholder] = string.Create(
                    CultureInfo.InvariantCulture,
                    $"{LoopbackHost}:{endpoints[0].Port}"),
            };
        }

        return none;
    }
}
