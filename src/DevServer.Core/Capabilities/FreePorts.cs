using System.Globalization;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.ServiceManager;

namespace DevServer.Core.Capabilities;

/// <summary>Finds a port nothing uses.</summary>
public sealed class FreePorts : IFreePorts
{
    private const int Last = 65535;

    /// <summary>Below this every number belongs to some other service, so 81 is not the next best to 80.</summary>
    private const int FirstOfOurs = 1024;

    private const int InsteadOfALowOne = 8080;

    private readonly IInstalledServices _installed;
    private readonly IDeclaredValueSource _values;
    private readonly IPortProbe _ports;

    public FreePorts(IInstalledServices installed, IDeclaredValueSource values, IPortProbe ports)
    {
        _installed = installed;
        _values = values;
        _ports = ports;
    }

    /// <summary>Where to look for another one than this.</summary>
    public static int After(int port) => port < FirstOfOurs ? InsteadOfALowOne : port + 1;

    /// <inheritdoc />
    public async Task<int> NextAsync(
        int wanted,
        InstallationRecord? except = null,
        CancellationToken cancellationToken = default)
    {
        var owners = await OwnersAsync(except, cancellationToken).ConfigureAwait(false);

        return await NextAsync(new WantedPort(wanted), owners.ContainsKey, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<int>> ChooseAsync(
        IReadOnlyList<WantedPort> wanted,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(wanted);

        if (wanted.Count == 0)
        {
            return [];
        }

        var owners = await OwnersAsync(except: null, cancellationToken).ConfigureAwait(false);
        var chosen = new List<int>(wanted.Count);

        foreach (var one in wanted)
        {
            chosen.Add(await NextAsync(one, port => owners.ContainsKey(port) || chosen.Contains(port), cancellationToken).ConfigureAwait(false));
        }

        return chosen;
    }

    /// <inheritdoc />
    public async Task<PortHolder?> HolderAsync(
        int port,
        InstallationRecord? except = null,
        CancellationToken cancellationToken = default)
    {
        if ((await OwnersAsync(except, cancellationToken).ConfigureAwait(false)).TryGetValue(port, out var owner))
        {
            return new PortHolder(owner);
        }

        return await _ports.IsInUseAsync(port, cancellationToken).ConfigureAwait(false)
            ? new PortHolder(await _ports.DescribeListenerAsync(port, cancellationToken).ConfigureAwait(false))
            : null;
    }

    /// <inheritdoc />
    public IReadOnlyDictionary<string, int> PortsOf(ServiceSubject subject)
    {
        ArgumentNullException.ThrowIfNull(subject);

        var ports = new Dictionary<string, int>(StringComparer.Ordinal);

        foreach (var (name, value) in subject.ConfigurationValues)
        {
            if (_values.Setting(subject.Installation.PackageId, name).Kind == DeclaredValueKind.Port &&
                int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var port))
            {
                ports[name] = port;
            }
        }

        return ports;
    }

    private async Task<int> NextAsync(WantedPort wanted, Func<int, bool> isTaken, CancellationToken cancellationToken)
    {
        var port = wanted.Port;

        while (port < Last && (isTaken(port) ||
            (wanted.IsSuggested && await _ports.IsInUseAsync(port, cancellationToken).ConfigureAwait(false))))
        {
            port = After(port);
        }

        return port;
    }

    /// <summary>Those another installation is set to use, and whose they are. It may be stopped now and started later.</summary>
    private async Task<Dictionary<int, string>> OwnersAsync(InstallationRecord? except, CancellationToken cancellationToken)
    {
        var owners = new Dictionary<int, string>();

        foreach (var other in await _installed.ListAsync(cancellationToken).ConfigureAwait(false))
        {
            if (other.Record.PackageId == except?.PackageId && other.Record.Version == except.Version)
            {
                continue;
            }

            foreach (var port in PortsOf(other.Subject).Values)
            {
                owners.TryAdd(port, other.Title);
            }
        }

        return owners;
    }
}
