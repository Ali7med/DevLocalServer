using System.Net.Sockets;
using DevServer.Core.Abstractions;

namespace DevServer.Infrastructure.Discovery;

/// <summary>Opens a connection and closes it again. Nothing is sent.</summary>
internal sealed class AddressProbe : IAddressProbe
{
    /// <summary>Enough for a server on the other side of the world, and a wait nobody takes for a page that hangs.</summary>
    private static readonly TimeSpan Longest = TimeSpan.FromSeconds(4);

    /// <inheritdoc />
    public async Task<bool> AnswersAsync(string host, int port, CancellationToken cancellationToken = default)
    {
        using var limited = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limited.CancelAfter(Longest);

        try
        {
            using var client = new TcpClient();
            await client.ConnectAsync(host, port, limited.Token).ConfigureAwait(false);
            return true;
        }
        catch (Exception ex) when (ex is SocketException or ArgumentException || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            return false;
        }
    }
}
