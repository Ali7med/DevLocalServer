using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using DevServer.Core.Abstractions;
using DevServer.Core.Results;
using Microsoft.Extensions.Logging;

namespace DevServer.Infrastructure.Sharing;

/// <inheritdoc cref="ITunnels"/>
internal sealed class Tunnels(ILogger<Tunnels> log) : ITunnels
{
    private const string Component = "share";

    /// <summary>What the program needs for a name, and then for its first connection.</summary>
    internal static readonly TimeSpan Patience = TimeSpan.FromSeconds(45);

    private static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(300);

    public async Task<OperationResult<ITunnel>> OpenAsync(DeclaredTunnel declared, Uri site, CancellationToken cancellationToken = default)
    {
        var control = $"127.0.0.1:{FreePort().ToString(CultureInfo.InvariantCulture)}";
        var start = new ProcessStartInfo(declared.Executable)
        {
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            WorkingDirectory = Path.GetDirectoryName(declared.Executable)!,
        };

        foreach (var argument in declared.Arguments)
        {
            start.ArgumentList.Add(argument
                .Replace(DeclaredTunnel.AddressPlaceholder, site.GetLeftPart(UriPartial.Authority), StringComparison.Ordinal)
                .Replace(DeclaredTunnel.ControlPlaceholder, control, StringComparison.Ordinal));
        }

        Tunnel tunnel;

        try
        {
            tunnel = new Tunnel(start, new Uri($"http://{control}{declared.ReadyPath}"), log);
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            log.LogError(ex, "{Executable} could not be started", declared.Executable);
            return OperationResult<ITunnel>.Failure(Problem.Error(ProblemCodes.ShareNotOpened, Component, declared.Executable));
        }

        var kept = false;

        try
        {
            var clock = Stopwatch.StartNew();

            while (clock.Elapsed < Patience && !tunnel.HasEnded)
            {
                var answer = await tunnel.AskAsync(new Uri($"http://{control}{declared.NamePath}"), cancellationToken).ConfigureAwait(false);

                if (answer is not null &&
                    Regex.Match(answer, declared.NamePattern, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1)) is { Success: true } name)
                {
                    tunnel.Name = name.Groups[1].Value;
                    kept = true;

                    return OperationResult<ITunnel>.Success(tunnel);
                }

                await Task.Delay(Pause, cancellationToken).ConfigureAwait(false);
            }

            return OperationResult<ITunnel>.Failure(Problem.Error(ProblemCodes.ShareNotOpened, Component, tunnel.LastLine));
        }
        catch (OperationCanceledException)
        {
            return OperationResult<ITunnel>.Cancelled();
        }
        finally
        {
            if (!kept)
            {
                tunnel.Dispose();
            }
        }
    }

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();

        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private sealed class Tunnel : ITunnel
    {
        private readonly Process _process;
        private readonly ChildLifetime _lifetime;
        private readonly HttpClient _http = new(new SocketsHttpHandler { UseProxy = false }) { Timeout = TimeSpan.FromSeconds(5) };
        private readonly Uri _ready;
        private bool _disposed;

        public Tunnel(ProcessStartInfo start, Uri ready, ILogger log)
        {
            _ready = ready;
            _process = new Process { StartInfo = start, EnableRaisingEvents = true };

            // Read as they come: a program whose output nobody takes stops when the pipe is full.
            DataReceivedEventHandler said = (_, line) =>
            {
                if (line.Data is { Length: > 0 } text)
                {
                    LastLine = text;
                    log.LogDebug("Share: {Line}", text);
                }
            };
            _process.OutputDataReceived += said;
            _process.ErrorDataReceived += said;
            _process.Exited += (_, _) =>
            {
                if (!_disposed)
                {
                    Ended?.Invoke(this, EventArgs.Empty);
                }
            };

            _lifetime = ChildLifetime.Start(_process);
            _process.BeginOutputReadLine();
            _process.BeginErrorReadLine();
        }

        public event EventHandler? Ended;

        public string Name { get; set; } = string.Empty;

        public string LastLine { get; private set; } = string.Empty;

        public bool HasEnded => _disposed || _process.HasExited;

        public async Task<OperationResult> ReadyAsync(CancellationToken cancellationToken = default)
        {
            var clock = Stopwatch.StartNew();

            try
            {
                while (clock.Elapsed < Patience && !HasEnded)
                {
                    if (await AskAsync(_ready, cancellationToken).ConfigureAwait(false) is not null)
                    {
                        return OperationResult.Success();
                    }

                    await Task.Delay(Pause, cancellationToken).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException)
            {
                return OperationResult.Cancelled();
            }

            return OperationResult.Failure(Problem.Error(ProblemCodes.ShareNotOpened, Component, LastLine));
        }

        /// <summary>What it answers, or null while it does not answer with success.</summary>
        public async Task<string?> AskAsync(Uri address, CancellationToken cancellationToken)
        {
            try
            {
                using var answer = await _http.GetAsync(address, cancellationToken).ConfigureAwait(false);

                return answer.IsSuccessStatusCode ? await answer.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false) : null;
            }
            catch (Exception ex) when (ex is HttpRequestException || (ex is TaskCanceledException && !cancellationToken.IsCancellationRequested))
            {
                return null;
            }
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _lifetime.Dispose();
            _process.Dispose();
            _http.Dispose();
        }
    }
}
