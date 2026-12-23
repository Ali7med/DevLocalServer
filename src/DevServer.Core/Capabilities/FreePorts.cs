using System.Globalization;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.VersionManager;

namespace DevServer.Core.Capabilities;

/// <summary>Finds a port nothing uses.</summary>
public sealed class FreePorts : IFreePorts
{
    private const int Last = 65535;

    /// <summary>Below this every number belongs to some other service, so 81 is not the next best to 80.</summary>
    private const int FirstOfOurs = 1024;

    private const int InsteadOfALowOne = 8080;

    private readonly IPackageIndexSource _catalog;
    private readonly IVersionManager _versions;
    private readonly IPackageConfigurationStore _configuration;
    private readonly IPortProbe _ports;

    public FreePorts(
        IPackageIndexSource catalog,
        IVersionManager versions,
        IPackageConfigurationStore configuration,
        IPortProbe ports)
    {
        _catalog = catalog;
        _versions = versions;
        _configuration = configuration;
        _ports = ports;
    }

    /// <summary>Whether a configuration value is a port. Every declaration names them so.</summary>
    public static bool IsPort(string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        return name.EndsWith("port", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Where to look for another one than this.</summary>
    public static int After(int port) => port < FirstOfOurs ? InsteadOfALowOne : port + 1;

    /// <inheritdoc />
    public async Task<int> NextAsync(
        int wanted,
        InstallationRecord? except = null,
        CancellationToken cancellationToken = default)
    {
        var taken = await TakenAsync(except, cancellationToken).ConfigureAwait(false);
        var port = wanted;

        while (port < Last && (taken.Contains(port) || await _ports.IsInUseAsync(port, cancellationToken).ConfigureAwait(false)))
        {
            port = After(port);
        }

        return port;
    }

    /// <summary>Those another installation is set to use. It may be stopped now and started later.</summary>
    private async Task<HashSet<int>> TakenAsync(InstallationRecord? except, CancellationToken cancellationToken)
    {
        var taken = new HashSet<int>();
        var listed = await _catalog.ReadAsync(cancellationToken).ConfigureAwait(false);

        foreach (var package in listed.Value ?? [])
        {
            foreach (var record in await _versions.InstalledAsync(package.PackageId, cancellationToken).ConfigureAwait(false))
            {
                if (record.PackageId == except?.PackageId && record.Version == except.Version)
                {
                    continue;
                }

                var read = await _configuration
                    .ReadAsync(record.PackageId, record.Version, record.InstallRoot, cancellationToken)
                    .ConfigureAwait(false);

                foreach (var (name, value) in read.Value?.Values ?? new Dictionary<string, string>(StringComparer.Ordinal))
                {
                    if (IsPort(name) && int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var port))
                    {
                        taken.Add(port);
                    }
                }
            }
        }

        return taken;
    }
}
