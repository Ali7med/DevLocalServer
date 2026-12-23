using System.Globalization;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.PackageManager;
using DevServer.Core.Modules.ServiceManager;
using DevServer.Core.Modules.VersionManager;

namespace DevServer.Core.Capabilities;

/// <summary>
/// Turns installed pages into sites, and tells each one which databases there are.
/// </summary>
/// <remarks>
/// The list is written again before any service starts, never once at installation: a database
/// added, removed or moved to another port afterwards would otherwise be missing from the page
/// or answered by a dead address.
/// </remarks>
public sealed class WebToolSites : IWebToolSites
{
    internal const string Suffix = ".localhost";

    private const string Loopback = "127.0.0.1";

    private readonly IDeclaredToolSource _tools;
    private readonly IDeclaredDependencySource _dependencies;
    private readonly IVersionManager _versions;
    private readonly IPackageConfigurationStore _configuration;
    private readonly IServiceEndpointSource _endpoints;
    private readonly IPackageIndexSource _catalog;
    private readonly IJsonFileStore _files;

    public WebToolSites(
        IDeclaredToolSource tools,
        IDeclaredDependencySource dependencies,
        IVersionManager versions,
        IPackageConfigurationStore configuration,
        IServiceEndpointSource endpoints,
        IPackageIndexSource catalog,
        IJsonFileStore files)
    {
        _tools = tools;
        _dependencies = dependencies;
        _versions = versions;
        _configuration = configuration;
        _endpoints = endpoints;
        _catalog = catalog;
        _files = files;
    }

    public async Task<IReadOnlyList<WebToolSite>> PrepareAsync(CancellationToken cancellationToken = default)
    {
        var sites = new List<WebToolSite>();

        foreach (var packageId in _tools.Tools())
        {
            // The newest one only: every version of a page has the same address.
            var installed = await _versions.InstalledAsync(packageId, cancellationToken).ConfigureAwait(false);

            if (installed is not [{ } record, ..] || _tools.Tool(record) is not { } tool)
            {
                continue;
            }

            await WriteConnectionsAsync(tool, cancellationToken).ConfigureAwait(false);

            if (await RuntimeAsync(packageId, cancellationToken).ConfigureAwait(false) is not { } runtime)
            {
                continue;
            }

            sites.Add(new WebToolSite
            {
                Tool = tool,
                Runtime = runtime.Subject,
                Site = new ProjectSite
                {
                    ProjectName = tool.Name,
                    Host = tool.Host + Suffix,
                    Path = tool.Host,
                    Location = tool.Folder,
                    RuntimeAddress = string.Create(CultureInfo.InvariantCulture, $"{Loopback}:{runtime.Port}"),
                },
            });
        }

        return sites;
    }

    private async Task WriteConnectionsAsync(DeclaredTool tool, CancellationToken cancellationToken)
    {
        var connections = new List<Connection>();
        var catalog = await _catalog.ReadAsync(cancellationToken).ConfigureAwait(false);

        foreach (var declared in tool.Connections)
        {
            var name = catalog.Value?.FirstOrDefault(entry => entry.PackageId == declared.Database)?.Name
                ?? declared.Database.Value;

            foreach (var record in await _versions.InstalledAsync(declared.Database, cancellationToken).ConfigureAwait(false))
            {
                var subject = await SubjectAsync(record, cancellationToken).ConfigureAwait(false);

                if (_endpoints.Endpoints(declared.Database, subject.ConfigurationValues) is [{ } endpoint, ..])
                {
                    connections.Add(new Connection
                    {
                        Name = $"{name} {record.Version}",
                        Host = Loopback,
                        Port = endpoint.Port,
                        User = declared.User,
                        Open = declared.Open.Replace(
                            "{port}", endpoint.Port.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal),
                    });
                }
            }
        }

        // A list that could not be written leaves the last one, which the page still reads.
        await _files
            .WriteAsync(tool.ConnectionsFile, new ConnectionList { Connections = connections }, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>The newest installed runtime the page declares it supports.</summary>
    private async Task<(ServiceSubject Subject, int Port)?> RuntimeAsync(
        PackageId tool,
        CancellationToken cancellationToken)
    {
        foreach (var requirement in _dependencies.Own(tool).Value?.Requires ?? [])
        {
            foreach (var record in await _versions.InstalledAsync(requirement.PackageId, cancellationToken).ConfigureAwait(false))
            {
                if (!PackageVersion.Satisfies(record.Version, requirement.Minimum, requirement.Maximum))
                {
                    continue;
                }

                var subject = await SubjectAsync(record, cancellationToken).ConfigureAwait(false);

                if (_endpoints.Endpoints(record.PackageId, subject.ConfigurationValues) is [{ } endpoint, ..])
                {
                    return (subject, endpoint.Port);
                }
            }
        }

        return null;
    }

    private async Task<ServiceSubject> SubjectAsync(InstallationRecord record, CancellationToken cancellationToken)
    {
        var values = await _configuration
            .ReadAsync(record.PackageId, record.Version, record.InstallRoot, cancellationToken)
            .ConfigureAwait(false);

        return new ServiceSubject
        {
            Installation = record,
            ConfigurationValues = values.Value?.Values ?? new Dictionary<string, string>(StringComparer.Ordinal),
        };
    }

    internal sealed record ConnectionList
    {
        public required IReadOnlyList<Connection> Connections { get; init; }
    }

    internal sealed record Connection
    {
        public required string Name { get; init; }

        public required string Host { get; init; }

        public required int Port { get; init; }

        public required string User { get; init; }

        public required string Open { get; init; }
    }
}
