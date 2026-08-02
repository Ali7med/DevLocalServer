using System.Globalization;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;

namespace DevServer.Packages.Declarations;

/// <summary>
/// Projects the ports a Package's declared services will bind, out of its declaration.
/// </summary>
/// <remarks>
/// <para>
/// The Package Definition layer's half of port-conflict detection. The Core asks "what
/// will this installation listen on"; this reads the declaration and answers in ports.
/// Without the projection the Core would have to reach into
/// <c>PackageConfiguration.Values["port"]</c> and would thereby learn that <c>port</c> is
/// a configuration key — the first step toward a branch for the Package that declares two
/// (Rule 3).
/// </para>
/// <para>
/// A projection over data it is handed: the configuration values arrive as an argument and
/// nothing here performs IO (`14` §5.6).
/// </para>
/// </remarks>
public sealed class DeclaredServiceEndpointSource : IServiceEndpointSource
{
    private readonly PackageCatalogProvider _provider;

    public DeclaredServiceEndpointSource(PackageCatalogProvider provider) => _provider = provider;

    /// <inheritdoc />
    public IReadOnlyList<DeclaredEndpoint> Endpoints(
        PackageId packageId,
        IReadOnlyDictionary<string, string> configurationValues)
    {
        ArgumentNullException.ThrowIfNull(configurationValues);

        // A Package installed from a declaration that is no longer shipped has no declared
        // endpoints to report. Empty rather than an error: the installation is the user's
        // and still works; it is the catalog that moved on.
        if (!_provider.IsLoaded)
        {
            return [];
        }

        var found = _provider.Current.Find(packageId);

        if (!found.IsSuccess || found.Value is not { } declaration)
        {
            return [];
        }

        var endpoints = new List<DeclaredEndpoint>();
        var seen = new HashSet<int>();

        // Every operation, because a service may be defined by whichever operation first
        // establishes it. Deduplicated by port: the same service defined in both install
        // and repair is one thing that binds one port.
        foreach (var step in declaration.Operations.Values.SelectMany(steps => steps))
        {
            if (step is not DefineServiceStep service ||
                service.Readiness.Kind != ReadinessKind.Port ||
                service.Readiness.Port is not { } declaredPort)
            {
                continue;
            }

            if (!TryResolvePort(declaredPort, configurationValues, out var port) || !seen.Add(port))
            {
                continue;
            }

            endpoints.Add(new DeclaredEndpoint
            {
                Port = port,
                ServiceLabel = service.Executable,
            });
        }

        return endpoints;
    }

    /// <summary>
    /// Turns a declared port — a literal or a <c>{placeholder}</c> — into a number.
    /// </summary>
    /// <remarks>
    /// A placeholder that the configuration does not hold yields nothing rather than a
    /// default. Substituting a guess would have the rule probe a port no installation is
    /// ever going to bind, and report a conflict on it — a finding about a port the
    /// developer never chose, which they could not act on and would not recognize.
    /// </remarks>
    private static bool TryResolvePort(
        string declared,
        IReadOnlyDictionary<string, string> configurationValues,
        out int port)
    {
        port = 0;

        var text = declared.Trim();

        if (text.StartsWith('{') && text.EndsWith('}'))
        {
            var key = text[1..^1];

            if (!configurationValues.TryGetValue(key, out var configured))
            {
                return false;
            }

            text = configured.Trim();
        }

        // Invariant culture: a port is a machine value, and parsing it under the user's
        // culture is how a setting written on one machine stops being readable on another.
        if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
        {
            return false;
        }

        // Outside the valid range it cannot be bound, so it cannot be in conflict either.
        if (parsed is < 1 or > 65535)
        {
            return false;
        }

        port = parsed;
        return true;
    }
}
