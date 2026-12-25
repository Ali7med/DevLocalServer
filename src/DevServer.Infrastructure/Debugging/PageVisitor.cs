using System.Diagnostics;
using System.IO;
using System.Net;
using System.Text;
using DevServer.Core.Abstractions;
using DevServer.Core.Modules.ServiceManager;

namespace DevServer.Infrastructure.Debugging;

/// <inheritdoc />
internal sealed class PageVisitor(IDumpListener listener, IDeclaredDumpSource dumps, ILogFiles logs) : IPageVisitor
{
    internal const int MostText = 20_000;

    /// <summary>A page that never ends would otherwise be kept until the memory is full.</summary>
    internal const int MostBytes = 8 * 1024 * 1024;

    // One at a time: what is caught in between belongs to that page.
    private readonly SemaphoreSlim _one = new(1, 1);

    /// <inheritdoc />
    public async Task<PageAnswer> VisitAsync(PageRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        await _one.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            return await OpenAsync(request, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _one.Release();
        }
    }

    private async Task<PageAnswer> OpenAsync(PageRequest request, CancellationToken cancellationToken)
    {
        var (address, servers, own) = (request.Address, request.Servers, request.OwnLogs);
        var caught = new List<CaughtDump>();
        void Keep(object? sender, CaughtDump dump)
        {
            lock (caught)
            {
                caught.Add(dump);
            }
        }

        var hooks = servers.Select(server => dumps.Hook(server.Installation)).OfType<DeclaredDumpHook>().Where(listener.CanSend).ToList();

        // The window may be catching already. Its address is put back afterwards.
        var before = hooks.Where(hook => request.TakesDumps && File.Exists(hook.Watch)).ToDictionary(hook => hook.Watch, hook => File.ReadAllText(hook.Watch));
        var marks = await MarksAsync(servers, own, cancellationToken).ConfigureAwait(false);
        listener.Caught += Keep;

        try
        {
            if (request.TakesDumps && hooks.Count > 0 && listener.Open().IsSuccess)
            {
                foreach (var hook in hooks)
                {
                    await listener.AnnounceAsync(hook, cancellationToken).ConfigureAwait(false);
                }
            }

            var answer = await GetAsync(address, cancellationToken).ConfigureAwait(false);

            // What was sent last may still be on its way, and a log is written after the page.
            await Task.Delay(TimeSpan.FromMilliseconds(300), cancellationToken).ConfigureAwait(false);

            lock (caught)
            {
                answer = answer with
                {
                    Dumps =
                    [
                        .. caught.SelectMany(dump => dump.Values.Select(value =>
                            new PageDump(dump.File, dump.Line, value.Label, PageAnswer.Cut(value.Text, 5_000)))).Take(100),
                    ],
                    EndedAt = caught.Where(dump => dump.Ended).Select(dump => new PageDump(dump.File, dump.Line, string.Empty, string.Empty)).LastOrDefault(),
                    DumpsNeedRepair = hooks.Count == 0 && servers.Any(server => dumps.Hook(server.Installation) is not null),
                };
            }

            var written = await SinceAsync(marks, servers, own, request.MostLines, cancellationToken).ConfigureAwait(false);

            return answer with { NewIn = written, NewErrors = [.. written.SelectMany(log => log.Lines).TakeLast(request.MostLines)] };
        }
        finally
        {
            listener.Caught -= Keep;

            // In the window it is the user who turns it on and off.
            if (request.TakesDumps)
            {
                listener.Close();
            }

            foreach (var (file, text) in before)
            {
                await File.WriteAllTextAsync(file, text, CancellationToken.None).ConfigureAwait(false);
            }
        }
    }

    private static async Task<PageAnswer> GetAsync(Uri address, CancellationToken cancellationToken)
    {
        // By its own name but on this computer, whatever a proxy or another program makes of the name. A
        // project's certificate is its own, and this never leaves the computer.
        using var client = new HttpClient(new SocketsHttpHandler
        {
            UseProxy = false,
            AllowAutoRedirect = false,
            AutomaticDecompression = DecompressionMethods.All,
            ConnectCallback = async (context, token) =>
            {
                var socket = new System.Net.Sockets.Socket(System.Net.Sockets.SocketType.Stream, System.Net.Sockets.ProtocolType.Tcp) { NoDelay = true };

                try
                {
                    await socket.ConnectAsync(IPAddress.Loopback, context.DnsEndPoint.Port, token).ConfigureAwait(false);
                    return new System.Net.Sockets.NetworkStream(socket, ownsSocket: true);
                }
                catch
                {
                    socket.Dispose();
                    throw;
                }
            },
            SslOptions = { RemoteCertificateValidationCallback = (_, _, _, _) => true },
        })
        {
            Timeout = TimeSpan.FromSeconds(60),
        };

        var clock = Stopwatch.StartNew();

        try
        {
            // What the client waits for ends with the head of the answer, and a page can take for ever after that.
            using var patience = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            patience.CancelAfter(client.Timeout);
            using var response = await client.GetAsync(address, HttpCompletionOption.ResponseHeadersRead, patience.Token).ConfigureAwait(false);
            var text = await ReadAsync(response.Content, patience.Token).ConfigureAwait(false);

            return new PageAnswer
            {
                Address = address.AbsoluteUri,
                Status = (int)response.StatusCode,
                ContentType = response.Content.Headers.ContentType?.ToString(),
                RedirectsTo = response.Headers.Location?.ToString(),
                Milliseconds = clock.ElapsedMilliseconds,
                Body = PageAnswer.Cut(text, MostText),
                BodyLength = text.Length,
            };
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            return new PageAnswer
            {
                Address = address.AbsoluteUri,
                TookTooLong = ex is OperationCanceledException,
                Failure = ex is OperationCanceledException ? "The page did not answer within 60 seconds." : $"The page could not be reached: {ex.InnerException?.Message ?? ex.Message}",
            };
        }
    }

    private static async Task<string> ReadAsync(HttpContent content, CancellationToken cancellationToken)
    {
        await using var stream = await content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var bytes = new MemoryStream();
        var buffer = new byte[81920];

        while (bytes.Length < MostBytes)
        {
            var count = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);

            if (count == 0)
            {
                break;
            }

            bytes.Write(buffer, 0, count);
        }

        Encoding encoding;

        try
        {
            encoding = content.Headers.ContentType?.CharSet is { Length: > 0 } name ? Encoding.GetEncoding(name.Trim('"')) : Encoding.UTF8;
        }
        catch (ArgumentException)
        {
            // A name nobody knows. The page is shown as well as it can be.
            encoding = Encoding.UTF8;
        }

        return encoding.GetString(bytes.GetBuffer(), 0, (int)bytes.Length).TrimStart('\uFEFF');
    }

    private async Task<IReadOnlyDictionary<string, long>> MarksAsync(
        IReadOnlyList<ServiceSubject> servers, Func<CancellationToken, Task<IReadOnlyList<string>>> own, CancellationToken cancellationToken)
    {
        var marks = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);

        foreach (var path in await own(cancellationToken).ConfigureAwait(false))
        {
            marks[path] = logs.StampOf(path)?.Length ?? 0;
        }

        foreach (var server in servers)
        {
            foreach (var file in await logs.OfAsync(server.Installation, cancellationToken).ConfigureAwait(false))
            {
                if (file.Kind == LogKind.Errors)
                {
                    marks[file.Path] = logs.StampOf(file.Path)?.Length ?? 0;
                }
            }
        }

        return marks;
    }

    private async Task<IReadOnlyList<PageLog>> SinceAsync(
        IReadOnlyDictionary<string, long> before,
        IReadOnlyList<ServiceSubject> servers,
        Func<CancellationToken, Task<IReadOnlyList<string>>> own,
        int most,
        CancellationToken cancellationToken)
    {
        var written = new List<PageLog>();

        // Listed again: the first error a server ever writes makes its file.
        foreach (var (path, now) in await MarksAsync(servers, own, cancellationToken).ConfigureAwait(false))
        {
            var end = before.GetValueOrDefault(path);

            if (now > end &&
                await logs.ReadAsync(path, end, cancellationToken).ConfigureAwait(false) is { } tail &&
                tail.Lines.Where(line => line.Length > 0).TakeLast(most).ToArray() is { Length: > 0 } lines)
            {
                written.Add(new PageLog(path, lines));
            }
        }

        return written;
    }
}
