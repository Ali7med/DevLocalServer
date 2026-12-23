using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using DevServer.Core.Abstractions;
using Microsoft.Extensions.Logging;

namespace DevServer.Infrastructure.Discovery;

/// <summary>
/// Asks Windows which local TCP ports are already listening.
/// </summary>
/// <remarks>
/// <para>
/// Reads the machine's listener table. It does not bind, connect or send: a probe that
/// bound the port to find out whether it was free would become the conflict it was looking
/// for, and would do it during a diagnostic run the user did not ask to have side effects.
/// </para>
/// <para>
/// The table is read once per call rather than cached. A diagnostic run asks about a
/// handful of ports and the answer is about this moment — caching it would report a port
/// as held after the developer closed the thing holding it, which is precisely the state
/// they re-run diagnostics to confirm they have left.
/// </para>
/// </remarks>
internal sealed class TcpPortProbe : IPortProbe
{
    private readonly ILogger<TcpPortProbe> _log;

    public TcpPortProbe(ILogger<TcpPortProbe> log) => _log = log;

    /// <inheritdoc />
    public Task<bool> IsInUseAsync(int port, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        return Task.FromResult(Listeners(port).Length > 0);
    }

    /// <inheritdoc />
    /// <remarks>
    /// Describes the <em>binding</em>, not the process. Windows does not report the owning
    /// process through this API, and naming a process on the strength of a guess is worse
    /// than naming none — the developer acts on it. What the binding does tell them is
    /// actionable in its own right: a listener on <c>0.0.0.0</c> is reachable from the
    /// network and one on <c>127.0.0.1</c> is not, which is often the whole explanation.
    /// </remarks>
    public Task<string?> DescribeListenerAsync(int port, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var listeners = Listeners(port);

        if (listeners.Length == 0)
        {
            return Task.FromResult<string?>(null);
        }

        // The program is what the user can act on. The address is what is left when Windows does
        // not say who it is.
        var owners = TcpListenerTable.OwnersOf(port);

        if (owners.Count > 0)
        {
            return Task.FromResult<string?>(string.Join(", ", owners));
        }

        var described = string.Join(
            ", ",
            listeners.Select(endpoint => endpoint.Address.ToString()).Distinct(StringComparer.Ordinal));

        return Task.FromResult<string?>(
            string.Create(CultureInfo.InvariantCulture, $"a listener bound to {described}"));
    }

    /// <summary>Every active listener on one port, or none when the table cannot be read.</summary>
    /// <remarks>
    /// An unreadable table is reported and treated as "nothing listening". The alternative
    /// — treating it as in use — would raise a conflict finding for every declared port on
    /// a machine whose network stack simply would not answer, and every one of them would
    /// be false.
    /// </remarks>
    /// <inheritdoc />
    public Task<bool> IsOnlyOnIpv6Async(int port, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        // One that listens on every address takes calls to 127.0.0.1 as well.
        return Task.FromResult(Listeners(port) is { Length: > 0 } listeners && listeners.All(endpoint => endpoint.Address.Equals(IPAddress.IPv6Loopback)));
    }

    private IPEndPoint[] Listeners(int port)
    {
        try
        {
            return IPGlobalProperties.GetIPGlobalProperties()
                .GetActiveTcpListeners()
                .Where(endpoint => endpoint.Port == port)
                .ToArray();
        }
        catch (NetworkInformationException ex)
        {
            _log.LogWarning(ex, "The active TCP listener table could not be read");
            return [];
        }
    }
}
