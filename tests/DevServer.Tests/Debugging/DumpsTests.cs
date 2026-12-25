using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using DevServer.Core.Abstractions;
using DevServer.Core.Capabilities;
using DevServer.Core.Domain;
using DevServer.Infrastructure.Debugging;
using DevServer.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DevServer.Tests.Debugging;

/// <summary>What pages show with dump() is caught, and nobody else is listened to (CR-72).</summary>
public sealed class DumpsTests : IDisposable
{
    private const string Key = "0123";

    private readonly TemporaryDirectory _directory = new();
    private readonly DumpListener _listener = new(new TestClock(), NullLogger<DumpListener>.Instance);

    public void Dispose()
    {
        _listener.Dispose();
        _directory.Dispose();
    }

    private DeclaredDumpHook Hook(string name = "php")
    {
        Directory.CreateDirectory(Path.Combine(_directory.Path, name));
        return new(Path.Combine(_directory.Path, name, "dumps.php"), Path.Combine(_directory.Path, name, "dumps.json"));
    }

    private static CaughtDump? Parse(string text) => DumpListener.Parse(Encoding.UTF8.GetBytes(text), Key, DateTimeOffset.UnixEpoch);

    [Fact]
    public void A_message_becomes_what_was_shown()
    {
        var dump = Parse("""{"key":"0123","file":"C:\\a.php","line":4,"address":"GET http://a.localhost/","ends":true,"values":[{"label":"user","text":"\"علي\""},{"label":"","text":"2"}]}""")!;

        Assert.Equal((@"C:\a.php", 4, "GET http://a.localhost/", true), (dump.File, dump.Line, dump.Address, dump.Ended));
        Assert.Equal([new CaughtValue("user", "\"علي\""), new CaughtValue("", "2")], dump.Values);
    }

    [Theory]
    [InlineData("""{"key":"other","values":[]}""")]
    [InlineData("""{"values":[]}""")]
    [InlineData("""{"key":"0123"}""")]
    [InlineData("GET / HTTP/1.1")]
    [InlineData("[1]")]
    [InlineData("null")]
    [InlineData("")]
    public void Anything_else_is_nothing(string text) => Assert.Null(Parse(text));

    [Fact]
    public async Task An_installation_is_told_where_and_forgets_it_when_the_listener_closes()
    {
        var hook = Hook();
        await _listener.AnnounceAsync(hook);
        Assert.False(File.Exists(hook.Watch));

        Assert.True(_listener.Open().IsSuccess);
        await _listener.AnnounceAsync(hook);
        var told = JsonDocument.Parse(await File.ReadAllTextAsync(hook.Watch)).RootElement;
        var arrived = new TaskCompletionSource<CaughtDump>();
        _listener.Caught += (_, dump) => arrived.TrySetResult(dump);

        using (var client = new TcpClient())
        {
            await client.ConnectAsync(IPAddress.Loopback, told.GetProperty("port").GetInt32());
            var message = JsonSerializer.Serialize(new { key = told.GetProperty("key").GetString(), file = "a.php", line = 1, values = new[] { new { label = "", text = "5" } } });
            await client.GetStream().WriteAsync(Encoding.UTF8.GetBytes(message));
        }

        Assert.Equal("5", (await arrived.Task.WaitAsync(TimeSpan.FromSeconds(10))).Values[0].Text);

        _listener.Close();
        Assert.False(File.Exists(hook.Watch));
        Assert.False(_listener.IsOpen);
    }

    [Fact]
    public async Task They_come_in_the_order_they_were_sent_even_when_the_first_is_slower()
    {
        var hook = Hook();
        _listener.Open();
        await _listener.AnnounceAsync(hook);
        var told = JsonDocument.Parse(await File.ReadAllTextAsync(hook.Watch)).RootElement;
        var seen = new List<string>();
        var both = new TaskCompletionSource();
        _listener.Caught += (_, dump) =>
        {
            seen.Add(dump.Values[0].Text);

            if (seen.Count == 2)
            {
                both.TrySetResult();
            }
        };

        byte[] Message(string text) => Encoding.UTF8.GetBytes(JsonSerializer.Serialize(
            new { key = told.GetProperty("key").GetString(), file = "a.php", line = 1, values = new[] { new { label = "", text } } }));

        using var first = new TcpClient();
        await first.ConnectAsync(IPAddress.Loopback, told.GetProperty("port").GetInt32());

        using (var second = new TcpClient())
        {
            await second.ConnectAsync(IPAddress.Loopback, told.GetProperty("port").GetInt32());
            await second.GetStream().WriteAsync(Message("second"));
        }

        await Task.Delay(200);
        Assert.Empty(seen);

        await first.GetStream().WriteAsync(Message("first"));
        first.Close();
        await both.Task.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(["first", "second"], seen);
    }

    [Fact]
    public async Task Turning_it_on_is_remembered_and_tells_only_those_that_can_send()
    {
        Assert.True(PackageId.TryCreate("runtime", out var id));
        InstallationRecord Record(string version) => new()
        {
            PackageId = id.Value, Version = version, InstallRoot = Path.Combine(_directory.Path, version), DeclarationRevision = "1", InstalledAt = DateTimeOffset.UnixEpoch, CreatedPaths = [],
        };
        var ready = Hook("2.0");
        await File.WriteAllTextAsync(ready.Script, "");
        var settings = new FakeApplicationSettingsService();
        using var dumps = new Dumps(
            _listener, new Hooks(record => Hook(record.Version)), new InstalledServices(new FakePackageIndexSource { Packages = [FakePackageIndexSource.Summary("runtime")] },
            new FakeVersionManager { Installed = new Dictionary<PackageId, IReadOnlyList<InstallationRecord>> { [id.Value] = [Record("2.0"), Record("1.0")] } }, new FakePackageConfigurationStore()), settings, NullLogger<Dumps>.Instance);

        await dumps.RestoreAsync();
        Assert.False(dumps.IsOn);

        Assert.True((await dumps.TurnOnAsync()).IsSuccess);
        Assert.True(settings.Current.CatchDumps);
        Assert.True(File.Exists(ready.Watch));
        Assert.False(File.Exists(Hook("1.0").Watch));

        var sources = await dumps.RefreshAsync();
        Assert.Equal(1, sources.Ready);
        Assert.Equal(("runtime 1.0", true), (Assert.Single(sources.NeedRepair).Name, sources.NeedRepair[0].SettingsOnly));

        await dumps.TurnOffAsync();
        Assert.False(settings.Current.CatchDumps);
        Assert.False(File.Exists(ready.Watch));
    }

    private sealed class Hooks(Func<InstallationRecord, DeclaredDumpHook> hook) : IDeclaredDumpSource
    {
        public DeclaredDumpHook? Hook(InstallationRecord record) => hook(record);
    }
}
