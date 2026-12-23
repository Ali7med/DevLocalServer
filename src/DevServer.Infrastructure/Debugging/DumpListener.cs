using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DevServer.Core.Abstractions;
using DevServer.Core.Results;
using Microsoft.Extensions.Logging;

namespace DevServer.Infrastructure.Debugging;

/// <summary>
/// Listens on this computer only, on a port Windows chooses.
/// </summary>
/// <remarks>
/// Any page in a browser can make it open a connection here, so a message counts only with the key
/// that is in the installation's own folder. What arrives is text and is only ever shown.
/// </remarks>
internal sealed class DumpListener : IDumpListener
{
    private const int Largest = 8 * 1024 * 1024;

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(2);

    private readonly IClock _clock;
    private readonly ILogger<DumpListener> _log;
    private readonly Lock _gate = new();
    private readonly HashSet<string> _announced = new(StringComparer.OrdinalIgnoreCase);
    private TcpListener? _listener;
    private CancellationTokenSource? _closing;
    private string _key = string.Empty;

    public DumpListener(IClock clock, ILogger<DumpListener> log)
    {
        _clock = clock;
        _log = log;
    }

    public event EventHandler<CaughtDump>? Caught;

    public bool IsOpen => _listener is not null;

    public OperationResult Open()
    {
        lock (_gate)
        {
            if (_listener is not null)
            {
                return OperationResult.Success();
            }

            var listener = new TcpListener(IPAddress.Loopback, 0);

            try
            {
                listener.Start();
            }
            catch (SocketException ex)
            {
                _log.LogError(ex, "Nothing can be caught: no port could be opened");
                return OperationResult.Failure(Problem.Error(ProblemCodes.DumpsNotListening, "dumps", ex.SocketErrorCode.ToString()));
            }

            _key = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
            _closing = new CancellationTokenSource();
            _listener = listener;
            _ = AcceptAsync(listener, _key, _closing.Token);

            return OperationResult.Success();
        }
    }

    public void Close()
    {
        lock (_gate)
        {
            foreach (var file in _announced)
            {
                Delete(file);
            }

            _announced.Clear();
            _closing?.Cancel();
            _closing?.Dispose();
            _closing = null;
            _listener?.Stop();
            _listener = null;
        }
    }

    public void Dispose() => Close();

    public bool CanSend(DeclaredDumpHook hook) => File.Exists(hook.Script);

    public async Task<OperationResult> AnnounceAsync(DeclaredDumpHook hook, CancellationToken cancellationToken = default)
    {
        string text;

        lock (_gate)
        {
            if (_listener?.LocalEndpoint is not IPEndPoint { Port: var port })
            {
                return OperationResult.Success();
            }

            text = JsonSerializer.Serialize(new { port, key = _key });
            _announced.Add(hook.Watch);
        }

        // Whole or not at all: a page may be reading it.
        var temporary = hook.Watch + ".tmp";

        try
        {
            await File.WriteAllTextAsync(temporary, text, cancellationToken).ConfigureAwait(false);
            File.Move(temporary, hook.Watch, overwrite: true);

            return OperationResult.Success();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.LogWarning(ex, "{File} could not be written", hook.Watch);

            return OperationResult.Failure(Problem.Error(ProblemCodes.DumpsNotListening, "dumps", hook.Watch));
        }
    }

    public void Withdraw(DeclaredDumpHook hook)
    {
        lock (_gate)
        {
            _announced.Remove(hook.Watch);
        }

        Delete(hook.Watch);
    }

    private void Delete(string file)
    {
        try
        {
            File.Delete(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A page then finds nobody listening and shows its values itself.
            _log.LogWarning(ex, "{File} could not be deleted", file);
        }
    }

    private async Task AcceptAsync(TcpListener listener, string key, CancellationToken cancellationToken)
    {
        var before = Task.CompletedTask;

        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                var client = await listener.AcceptTcpClientAsync(cancellationToken).ConfigureAwait(false);
                before = DeliverAsync(before, ReadAsync(client, key, cancellationToken));
            }
            catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException)
            {
                return;
            }
            catch (SocketException ex)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    return;
                }

                _log.LogWarning(ex, "A connection was lost");
            }
        }
    }

    /// <summary>
    /// Hands them on in the order they were sent. Each comes over a connection of its own, and the second
    /// of a page can be read before the first is.
    /// </summary>
    private async Task DeliverAsync(Task before, Task<CaughtDump?> reading)
    {
        try
        {
            var dump = await reading.ConfigureAwait(false);
            await before.ConfigureAwait(false);

            if (dump is not null)
            {
                Caught?.Invoke(this, dump);
            }
        }
        catch (Exception ex)
        {
            // The next one waits for this task, so it never fails.
            _log.LogError(ex, "Something that was caught could not be shown");
        }
    }

    private async Task<CaughtDump?> ReadAsync(TcpClient client, string key, CancellationToken cancellationToken)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(Patience);

        try
        {
            using (client)
            {
                using var text = new MemoryStream();
                var buffer = new byte[64 * 1024];
                var stream = client.GetStream();

                while (await stream.ReadAsync(buffer, limit.Token).ConfigureAwait(false) is > 0 and var read)
                {
                    if (text.Length + read > Largest)
                    {
                        _log.LogWarning("Something larger than {Size} bytes was sent and is left out", Largest);
                        return null;
                    }

                    text.Write(buffer, 0, read);
                }

                return Parse(text.ToArray(), key, _clock.UtcNow);
            }
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or SocketException)
        {
            _log.LogInformation("A message did not arrive whole: {Reason}", ex.GetType().Name);
            return null;
        }
    }

    /// <summary>What was sent, or null when it is not from one of our installations.</summary>
    internal static CaughtDump? Parse(ReadOnlySpan<byte> message, string key, DateTimeOffset at)
    {
        try
        {
            var sent = JsonSerializer.Deserialize<Message>(message, Reading);

            return sent is { Key: { } own, Values: { } values } &&
                CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(own), Encoding.UTF8.GetBytes(key))
                    ? new CaughtDump(
                        at, sent.File ?? string.Empty, sent.Line, sent.Address ?? string.Empty, sent.Ends,
                        [.. values.Select(value => new CaughtValue(value.Label ?? string.Empty, value.Text ?? string.Empty))])
                    : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static readonly JsonSerializerOptions Reading = new(JsonSerializerDefaults.Web);

    private sealed record Message(string? Key, string? File, int Line, string? Address, bool Ends, IReadOnlyList<Value>? Values);

    private sealed record Value(string? Label, string? Text);
}
