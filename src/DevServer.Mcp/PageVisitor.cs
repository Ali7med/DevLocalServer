using System.Diagnostics;
using System.Net;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.ServiceManager;

namespace DevServer.Mcp;

/// <summary>Opens a page of a project and collects what happened meanwhile.</summary>
internal sealed class PageVisitor(IDumpListener listener, IDeclaredDumpSource dumps, ILogFiles logs)
{
    internal const int MostText = 20_000;

    private const int MostLines = 60;

    // One at a time: what is caught in between belongs to that page.
    private readonly SemaphoreSlim _one = new(1, 1);

    /// <param name="address">Where the project answers. Only its path is chosen by the caller.</param>
    /// <param name="servers">The project's servers, whose error logs are read.</param>
    public async Task<PageAnswer> VisitAsync(Uri address, IReadOnlyList<ServiceSubject> servers, CancellationToken cancellationToken)
    {
        await _one.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            return await OpenAsync(address, servers, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _one.Release();
        }
    }

    private async Task<PageAnswer> OpenAsync(Uri address, IReadOnlyList<ServiceSubject> servers, CancellationToken cancellationToken)
    {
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
        var before = hooks.Where(hook => File.Exists(hook.Watch)).ToDictionary(hook => hook.Watch, hook => File.ReadAllText(hook.Watch));
        var marks = await MarksAsync(servers, cancellationToken).ConfigureAwait(false);
        listener.Caught += Keep;

        try
        {
            if (hooks.Count > 0 && listener.Open().IsSuccess)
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
                            new PageDump(dump.File, dump.Line, value.Label, Cut(value.Text, 5_000)))).Take(100),
                    ],
                    DumpsNeedRepair = hooks.Count == 0 && servers.Any(server => dumps.Hook(server.Installation) is not null),
                };
            }

            return answer with { NewErrors = await SinceAsync(marks, servers, cancellationToken).ConfigureAwait(false) };
        }
        finally
        {
            listener.Caught -= Keep;
            listener.Close();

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
            using var response = await client.GetAsync(address, cancellationToken).ConfigureAwait(false);
            var text = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);

            return new PageAnswer
            {
                Address = address.AbsoluteUri,
                Status = (int)response.StatusCode,
                ContentType = response.Content.Headers.ContentType?.ToString(),
                RedirectsTo = response.Headers.Location?.ToString(),
                Milliseconds = clock.ElapsedMilliseconds,
                Body = Cut(text, MostText),
                BodyLength = text.Length,
            };
        }
        catch (Exception ex) when (ex is HttpRequestException || (ex is TaskCanceledException && !cancellationToken.IsCancellationRequested))
        {
            return new PageAnswer
            {
                Address = address.AbsoluteUri,
                Failure = ex is TaskCanceledException ? "The page did not answer within 60 seconds." : $"The page could not be reached: {ex.InnerException?.Message ?? ex.Message}",
            };
        }
    }

    private async Task<IReadOnlyDictionary<string, long>> MarksAsync(IReadOnlyList<ServiceSubject> servers, CancellationToken cancellationToken)
    {
        var marks = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);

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

    private async Task<IReadOnlyList<string>> SinceAsync(
        IReadOnlyDictionary<string, long> before, IReadOnlyList<ServiceSubject> servers, CancellationToken cancellationToken)
    {
        var lines = new List<string>();

        // Listed again: the first error a server ever writes makes its file.
        foreach (var (path, now) in await MarksAsync(servers, cancellationToken).ConfigureAwait(false))
        {
            var end = before.GetValueOrDefault(path);

            if (now > end &&
                await logs.ReadAsync(path, end, cancellationToken).ConfigureAwait(false) is { } tail)
            {
                lines.AddRange(tail.Lines.Where(line => line.Length > 0));
            }
        }

        return [.. lines.TakeLast(MostLines)];
    }

    internal static string Cut(string text, int most) =>
        text.Length <= most ? text : string.Concat(text.AsSpan(0, most), $"\n… {text.Length - most} more characters");
}

/// <summary>What a page answered, and what happened while it did.</summary>
internal sealed record PageAnswer
{
    public required string Address { get; init; }

    public int? Status { get; init; }

    public string? Failure { get; init; }

    public string? ContentType { get; init; }

    public string? RedirectsTo { get; init; }

    public long Milliseconds { get; init; }

    public string Body { get; init; } = string.Empty;

    public int BodyLength { get; init; }

    public IReadOnlyList<PageDump> Dumps { get; init; } = [];

    public bool DumpsNeedRepair { get; init; }

    public IReadOnlyList<string> NewErrors { get; init; } = [];
}

internal sealed record PageDump(string File, int Line, string Label, string Value);
