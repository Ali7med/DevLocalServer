using System.IO.Pipes;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace DevServer.Infrastructure.Databases;

/// <summary>
/// A file with one line, <c>password: "…"</c>, that is on no disk, for a program that takes a password from a file or its
/// command line only. Every other program could read the one, and a crash would leave the other behind.
/// </summary>
internal sealed class SecretPipe : IAsyncDisposable
{
    private readonly string _name = $"devserver-{Guid.NewGuid():N}";
    private readonly byte[] _content;
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _serving;
    private NamedPipeServerStream _next;

    public SecretPipe(string password)
    {
        _content = Encoding.UTF8.GetBytes(
            $"password: {JsonSerializer.Serialize(password, new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping })}\n");
        _next = Create();
        _serving = ServeAsync();
    }

    public string Path => $@"\\.\pipe\{_name}";

    // Nobody but this user can open it.
    private NamedPipeServerStream Create() =>
        new(_name, PipeDirection.Out, NamedPipeServerStream.MaxAllowedServerInstances, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);

    /// <summary>As often as it is opened: a program may look whether it is there before it reads it.</summary>
    private async Task ServeAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            var current = _next;

            try
            {
                await current.WaitForConnectionAsync(_stop.Token).ConfigureAwait(false);

                // The next one is there before this one ends, or whoever opens it in between finds none.
                _next = Create();
                await current.WriteAsync(_content, _stop.Token).ConfigureAwait(false);
                await current.FlushAsync(_stop.Token).ConfigureAwait(false);
                await Task.Run(current.WaitForPipeDrain, _stop.Token).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException)
            {
                // It was only looked at, or it is over.
                if (ReferenceEquals(_next, current) && !_stop.IsCancellationRequested)
                {
                    _next = Create();
                }
            }
            finally
            {
                await current.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync().ConfigureAwait(false);
        await _next.DisposeAsync().ConfigureAwait(false);
        await _serving.ConfigureAwait(false);
        _stop.Dispose();
    }
}
