using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using DevServer.Core.Abstractions;
using DevServer.Core.Capabilities;
using DevServer.Core.Domain;
using DevServer.Core.Results;
using DevServer.Infrastructure.Repository;
using DevServer.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DevServer.Tests.Repository;

/// <summary>A download that is paused goes on where it stopped, and ends as the published file (CR-87).</summary>
public sealed class PausedDownloadTests : IDisposable
{
    private const int Size = 300_000;
    private const int First = 100_000;

    private static readonly byte[] File = [.. Enumerable.Range(0, Size).Select(index => (byte)(index % 251))];

    private readonly TemporaryDirectory _directory = new();
    private readonly Downloads _downloads = new();
    private readonly Server _server = new();

    private DownloadState State => Assert.Single(_downloads.Current);

    private Task<OperationResult<RetrievedArtifact>> Retrieve(HttpMessageHandler? transport = null, string location = "https://dist.example.test/tool.zip")
    {
        Assert.True(PackageId.TryCreate("tool", out var tool));
        var source = new HttpArtifactSource(
            new HttpClient(transport ?? _server), new Index(), new TestAppPaths(_directory), NullLogger<HttpArtifactSource>.Instance, TimeSpan.FromSeconds(30), _downloads);

        return source.RetrieveAsync(new ArtifactRequest
        {
            PackageId = tool.Value,
            Version = "1.0",
            Location = location,
            IntegrityReference = "tool/1.0",
        });
    }

    /// <summary>Begins, waits for the first part, and pauses. The server sends nothing more on that connection.</summary>
    private async Task<Task<OperationResult<RetrievedArtifact>>> PausedAsync()
    {
        var running = Retrieve();
        await Until(() => _downloads.Current is [{ BytesReceived: First }]);
        _downloads.Pause(State.Id);
        await Until(() => _server.Closed == 1);
        Assert.True(State.IsPaused);

        return running;
    }

    private static async Task Until(Func<bool> condition)
    {
        for (var wait = 0; !condition(); wait++)
        {
            Assert.True(wait < 1000, "It did not happen within ten seconds.");
            await Task.Delay(10);
        }
    }

    private static void AssertIsTheFile(OperationResult<RetrievedArtifact> result)
    {
        Assert.True(result.IsSuccess, string.Join(", ", result.Problems.Select(problem => $"{problem.Code} {problem.Detail}")));
        Assert.Equal(File, System.IO.File.ReadAllBytes(result.Value!.LocalPath));
    }

    [Fact]
    public async Task Only_the_rest_is_asked_for()
    {
        var running = await PausedAsync();
        Assert.False(running.IsCompleted);

        _downloads.Resume(State.Id);

        AssertIsTheFile(await running.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Equal([null, "bytes=100000-"], _server.Ranges);
        Assert.Equal("\"one\"", _server.Conditions[1]);
    }

    [Fact]
    public async Task A_server_that_only_sends_whole_files_is_no_obstacle()
    {
        _server.SendsParts = false;
        _server.StopsAgainAt = 50_000;
        var running = await PausedAsync();

        _downloads.Resume(State.Id);
        await Until(() => State.BytesReceived == 50_000);
        Assert.True(State.BeganAgain);

        // Paused once more, before it has come as far as the first time.
        _downloads.Pause(State.Id);
        await Until(() => _server.Closed == 2);
        _server.StopsAgainAt = null;
        _downloads.Resume(State.Id);

        AssertIsTheFile(await running.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Equal(3, _server.Ranges.Count);
    }

    [Fact]
    public async Task Without_a_connection_it_stays_paused_and_nothing_is_lost()
    {
        var running = await PausedAsync();

        _server.Fails = () => throw new HttpRequestException(HttpRequestError.NameResolutionError);
        _downloads.Resume(State.Id);
        await Until(() => State.IsUnreachable);
        Assert.Equal((true, First), (State.IsPaused, State.BytesReceived));

        _server.Fails = () => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
        _downloads.Resume(State.Id);
        await Until(() => _server.Ranges.Count == 3 && State.IsUnreachable);
        Assert.False(running.IsCompleted);

        _server.Fails = null;
        _downloads.Resume(State.Id);
        AssertIsTheFile(await running.WaitAsync(TimeSpan.FromSeconds(10)));
    }

    [Fact]
    public async Task Another_file_is_never_joined_to_the_first_part()
    {
        var running = await PausedAsync();

        // What a server answers to If-Range when the file is another one now.
        _server.SendsParts = false;
        _server.Tag = "\"two\"";
        _downloads.Resume(State.Id);

        var result = await running.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Contains(result.Problems, problem => problem.Code == ProblemCodes.RepositoryRetrievalFailed);
        Assert.Empty(Directory.GetFiles(_directory.Path, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task A_part_that_was_not_asked_for_is_refused()
    {
        var running = await PausedAsync();

        _server.PartBegins = 90_000;
        _downloads.Resume(State.Id);

        Assert.Contains((await running.WaitAsync(TimeSpan.FromSeconds(10))).Problems, problem => problem.Code == ProblemCodes.RepositoryRetrievalFailed);
    }

    [Fact]
    public async Task Going_on_is_as_secure_as_beginning()
    {
        var running = await PausedAsync();

        _server.AnswersFrom = "http://dist.example.test/tool.zip";
        _downloads.Resume(State.Id);

        Assert.False((await running.WaitAsync(TimeSpan.FromSeconds(10))).IsSuccess);
    }

    [Fact]
    public async Task One_that_is_stopped_while_it_is_paused_leaves_nothing()
    {
        var running = await PausedAsync();

        _downloads.Stop(State.Id);

        Assert.True((await running.WaitAsync(TimeSpan.FromSeconds(10))).IsCancelled);
        Assert.Empty(_downloads.Current);
        Assert.Empty(Directory.GetFiles(_directory.Path, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task It_works_over_a_real_connection_that_leads_elsewhere()
    {
        // As a release on GitHub does: the address answers with another one, and that one has the file.
        using var key = RSA.Create(2048);
        using var made = new CertificateRequest("CN=localhost", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)
            .CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
        using var certificate = X509CertificateLoader.LoadPkcs12(made.Export(X509ContentType.Pkcs12), null);
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        using var closing = new CancellationTokenSource();
        var requests = new List<string>();
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;

        async Task AnswerAsync(TcpClient client)
        {
            using var _ = client;
            await using var stream = new SslStream(client.GetStream());
            await stream.AuthenticateAsServerAsync(certificate);
            using var reader = new StreamReader(stream, Encoding.ASCII, false, 1024, leaveOpen: true);
            var request = new List<string>();

            while (await reader.ReadLineAsync(closing.Token) is { Length: > 0 } line)
            {
                request.Add(line);
            }

            if (request[0].Contains("/tool.zip", StringComparison.Ordinal))
            {
                await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 302 Found\r\nLocation: https://127.0.0.1:{port}/file?token=x\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"), closing.Token);
                return;
            }

            var range = request.Find(line => line.StartsWith("Range:", StringComparison.OrdinalIgnoreCase));
            var from = range is null ? 0 : int.Parse(range.Split('=', '-')[1], CultureInfo.InvariantCulture);

            lock (requests)
            {
                requests.Add(range ?? "whole");
            }

            await stream.WriteAsync(Encoding.ASCII.GetBytes(
                (range is null ? "HTTP/1.1 200 OK\r\n" : $"HTTP/1.1 206 Partial Content\r\nContent-Range: bytes {from}-{Size - 1}/{Size}\r\n") +
                $"Content-Length: {Size - from}\r\nETag: \"one\"\r\nConnection: close\r\n\r\n"), closing.Token);

            if (range is null)
            {
                await stream.WriteAsync(File.AsMemory(0, First), closing.Token);

                // Until the other side hangs up.
                await Assert.ThrowsAnyAsync<Exception>(async () => await stream.ReadExactlyAsync(new byte[1], closing.Token));
                return;
            }

            await stream.WriteAsync(File.AsMemory(from), closing.Token);
        }

        var serving = Task.Run(async () =>
        {
            while (!closing.IsCancellationRequested)
            {
                var client = await listener.AcceptTcpClientAsync(closing.Token);
                _ = AnswerAsync(client);
            }
        });

        using var transport = new SocketsHttpHandler();
        transport.SslOptions.RemoteCertificateValidationCallback = (_, _, _, _) => true;
        var running = Retrieve(transport, $"https://127.0.0.1:{port}/tool.zip");
        await Until(() => _downloads.Current is [{ BytesReceived: First }]);

        for (var round = 0; round < 2; round++)
        {
            _downloads.Pause(State.Id);
            await Task.Delay(50);
            Assert.False(running.IsCompleted);
        }

        _downloads.Resume(State.Id);

        AssertIsTheFile(await running.WaitAsync(TimeSpan.FromSeconds(20)));
        Assert.Equal(["whole", $"Range: bytes={First}-"], requests);

        await closing.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => serving);
    }

    public void Dispose()
    {
        _server.Dispose();
        _directory.Dispose();
    }

    /// <summary>Sends the first part of the file and then nothing, until it is asked again.</summary>
    private sealed class Server : HttpMessageHandler
    {
        private int _closed;

        public List<string?> Ranges { get; } = [];

        public List<string?> Conditions { get; } = [];

        public int Closed => _closed;

        public bool SendsParts { get; set; } = true;

        public string Tag { get; set; } = "\"one\"";

        public int? StopsAgainAt { get; set; }

        public int? PartBegins { get; set; }

        public string? AnswersFrom { get; set; }

        public Func<HttpResponseMessage>? Fails { get; set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Ranges.Add(request.Headers.Range?.ToString());
            Conditions.Add(request.Headers.IfRange?.ToString());

            if (Fails is { } fails)
            {
                var failed = fails();
                failed.RequestMessage = request;
                return Task.FromResult(failed);
            }

            var asked = SendsParts ? (int?)request.Headers.Range?.Ranges.Single().From : null;
            var from = asked is null ? 0 : PartBegins ?? asked.Value;
            var body = new Body(File.AsMemory(from), Ranges.Count == 1 ? First : StopsAgainAt, () => Interlocked.Increment(ref _closed));
            var response = new HttpResponseMessage(asked is null ? HttpStatusCode.OK : HttpStatusCode.PartialContent)
            {
                Content = new StreamContent(body),
                RequestMessage = AnswersFrom is { } other ? new HttpRequestMessage(HttpMethod.Get, other) : request,
            };

            response.Headers.ETag = new EntityTagHeaderValue(Tag);
            response.Content.Headers.ContentLength = Size - from;

            if (asked is not null)
            {
                response.Content.Headers.ContentRange = new ContentRangeHeaderValue(from, Size - 1, Size);
            }

            return Task.FromResult(response);
        }
    }

    private sealed class Body(ReadOnlyMemory<byte> bytes, int? stopsAt, Action closed) : Stream
    {
        private int _sent;
        private bool _closed;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (_sent == stopsAt)
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }

            var count = Math.Min(Math.Min(buffer.Length, 7_000), (stopsAt ?? bytes.Length) - _sent);
            bytes.Slice(_sent, count).CopyTo(buffer);
            _sent += count;

            return count;
        }

        protected override void Dispose(bool disposing)
        {
            if (!_closed)
            {
                _closed = true;
                closed();
            }

            base.Dispose(disposing);
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private sealed class Index : IIntegrityIndex
    {
        public Task<OperationResult<ArtifactIntegrity>> LookupAsync(string reference, CancellationToken cancellationToken = default) =>
            Task.FromResult(OperationResult<ArtifactIntegrity>.Success(new ArtifactIntegrity
            {
                Reference = reference,
                Algorithm = "sha256",
                Hash = Convert.ToHexStringLower(SHA256.HashData(File)),
            }));
    }
}
