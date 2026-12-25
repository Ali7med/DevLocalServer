using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.ServiceManager;
using DevServer.Core.Results;
using DevServer.Infrastructure.Debugging;
using DevServer.Infrastructure.Logging;
using DevServer.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DevServer.Tests.Debugging;

/// <summary>Asking for a page of a project, for the window and for the AI tools.</summary>
public sealed class PageVisitorTests : IDisposable
{
    private readonly TemporaryDirectory _directory = new();
    private readonly TcpListener _site = new(IPAddress.Loopback, 0);
    private readonly DumpListener _dumps = new(new TestClock(), NullLogger<DumpListener>.Instance);
    private readonly List<string> _asked = [];
    private readonly DeclaredDumpHook _hook;

    public PageVisitorTests()
    {
        _hook = new DeclaredDumpHook(_directory.File("dumps.php"), _directory.File("dumps.json"));
        File.WriteAllText(_hook.Script, "x");
        _site.Start();
    }

    public void Dispose()
    {
        _site.Dispose();
        _dumps.Dispose();
        _directory.Dispose();
    }

    private static ServiceSubject Php => new() { Installation = FakeVersionManager.Record(PackageId.TryCreate("php", out var id) ? id.Value : default, "1") };

    /// <summary>Answers every request the same way, and does something before.</summary>
    private void Serve(Func<NetworkStream, Task> answer) => _ = Task.Run(async () =>
    {
        while (true)
        {
            using var client = await _site.AcceptTcpClientAsync();
            var stream = client.GetStream();
            var buffer = new byte[8192];
            var count = await stream.ReadAsync(buffer);

            lock (_asked)
            {
                _asked.Add(Encoding.ASCII.GetString(buffer, 0, count));
            }

            try
            {
                await answer(stream);
            }
            catch (IOException)
            {
                // Whoever asked has heard enough.
            }
        }
    });

    private static Func<NetworkStream, Task> Says(string head, string body = "") => async stream =>
        await stream.WriteAsync(Encoding.UTF8.GetBytes($"HTTP/1.1 {head}\r\nContent-Length: {Encoding.UTF8.GetByteCount(body)}\r\nConnection: close\r\n\r\n{body}"));

    private Task<PageAnswer> VisitAsync(bool takesDumps = false, params string[] logs) =>
        new PageVisitor(_dumps, new Hooks(_hook), new LogFiles(new NoLogs(), new TestAppPaths(_directory), NullLogger<LogFiles>.Instance)).VisitAsync(new PageRequest
        {
            // A name that leads nowhere outside this computer.
            Address = new Uri($"http://shop.example.test:{((IPEndPoint)_site.LocalEndpoint).Port}/"),
            Servers = [Php],
            OwnLogs = _ => Task.FromResult<IReadOnlyList<string>>(logs),
            TakesDumps = takesDumps,
        });

    [Fact]
    public async Task It_asks_this_computer_once_with_GET_and_follows_nothing()
    {
        Serve(Says("302 Found\r\nLocation: http://elsewhere.example.test/", "moved"));

        var answer = await VisitAsync();

        Assert.Equal((302, "http://elsewhere.example.test/", "moved", null), (answer.Status!.Value, answer.RedirectsTo, answer.Body, answer.Failure));
        var asked = Assert.Single(_asked);
        Assert.StartsWith("GET / HTTP/1.1\r\n", asked);
        Assert.Contains("Host: shop.example.test", asked);
    }

    [Fact]
    public async Task A_page_without_an_end_is_not_kept_whole()
    {
        Serve(async stream =>
        {
            await stream.WriteAsync("HTTP/1.1 200 OK\r\nConnection: close\r\n\r\n"u8.ToArray());

            while (true)
            {
                await stream.WriteAsync(Encoding.ASCII.GetBytes(new string('x', 65536)));
            }
        });

        var answer = await VisitAsync();

        Assert.Equal(200, answer.Status);
        Assert.InRange(answer.BodyLength, PageVisitor.MostBytes, PageVisitor.MostBytes + 81920);
        Assert.InRange(answer.Body.Length, PageVisitor.MostText, PageVisitor.MostText + 100);
    }

    [Fact]
    public async Task What_was_written_meanwhile_comes_with_the_log_it_is_in()
    {
        var log = _directory.File("laravel.log");
        await File.WriteAllTextAsync(log, "before\n");
        Serve(async stream =>
        {
            await File.AppendAllTextAsync(log, "one\ntwo\n");
            await Says("500 Error")(stream);
        });

        var answer = await VisitAsync(logs: log);

        Assert.Equal(["one", "two"], answer.NewErrors);
        Assert.Equal((log, 2), (Assert.Single(answer.NewIn).Path, answer.NewIn[0].Lines.Count));

        // What AI tools get is what it was.
        var json = JsonSerializer.Serialize(answer, JsonSerializerOptions.Web);
        Assert.DoesNotContain("newIn", json);
        Assert.DoesNotContain("endedAt", json);
        Assert.DoesNotContain("tookTooLong", json);
    }

    [Fact]
    public async Task Nobody_there_is_said_and_no_error()
    {
        _site.Stop();
        var closed = new TcpListener(IPAddress.Loopback, 0);
        closed.Start();
        var port = ((IPEndPoint)closed.LocalEndpoint).Port;
        closed.Stop();
        var visitor = new PageVisitor(_dumps, new Hooks(_hook), new LogFiles(new NoLogs(), new TestAppPaths(_directory), NullLogger<LogFiles>.Instance));

        var answer = await visitor.VisitAsync(new PageRequest
        {
            Address = new Uri($"http://shop.example.test:{port}/"), Servers = [], OwnLogs = _ => Task.FromResult<IReadOnlyList<string>>([]),
        });

        Assert.Null(answer.Status);
        Assert.False(answer.TookTooLong);
        Assert.NotNull(answer.Failure);
    }

    [Fact]
    public async Task In_the_window_catching_stays_as_the_user_has_it()
    {
        Serve(Says("200 OK"));

        // Off: the pages are told nothing.
        await VisitAsync();
        Assert.False(_dumps.IsOpen);
        Assert.False(File.Exists(_hook.Watch));

        // On: it goes on, and where to send stays where it is.
        _dumps.Open();
        await _dumps.AnnounceAsync(_hook);
        var told = await File.ReadAllTextAsync(_hook.Watch);
        await VisitAsync();
        Assert.True(_dumps.IsOpen);
        Assert.Equal(told, await File.ReadAllTextAsync(_hook.Watch));
    }

    [Fact]
    public async Task For_AI_tools_the_page_is_told_where_to_send_and_what_the_window_said_is_put_back()
    {
        await File.WriteAllTextAsync(_hook.Watch, "the window's");
        Serve(async stream =>
        {
            var told = JsonDocument.Parse(await File.ReadAllTextAsync(_hook.Watch)).RootElement;

            using (var client = new TcpClient())
            {
                await client.ConnectAsync(IPAddress.Loopback, told.GetProperty("port").GetInt32());
                await client.GetStream().WriteAsync(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
                {
                    key = told.GetProperty("key").GetString(), file = @"D:\shop\web.php", line = 3, ends = true, values = new[] { new { label = "a", text = "5" } },
                })));
            }

            await Says("500 Error")(stream);
        });

        var answer = await VisitAsync(takesDumps: true);

        Assert.Equal(new PageDump(@"D:\shop\web.php", 3, "a", "5"), Assert.Single(answer.Dumps));
        Assert.Equal((@"D:\shop\web.php", 3), (answer.EndedAt!.File, answer.EndedAt.Line));
        Assert.False(_dumps.IsOpen);
        Assert.Equal("the window's", await File.ReadAllTextAsync(_hook.Watch));
    }

    private sealed class Hooks(DeclaredDumpHook hook) : IDeclaredDumpSource
    {
        public DeclaredDumpHook? Hook(InstallationRecord record) => hook;
    }

    private sealed class NoLogs : IDeclaredLogSource
    {
        public IReadOnlyList<DeclaredLog> Logs(InstallationRecord record) => [];
    }
}
