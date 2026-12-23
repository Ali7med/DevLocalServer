using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using DevServer.Core.Abstractions;
using DevServer.Core.Modules.ServiceManager;
using Microsoft.Extensions.DependencyInjection;

namespace DevServer.EndToEnd;

/// <summary>What a page shows with dump() and dd() arrives here instead of in the page (CR-72).</summary>
internal sealed class DumpsScenario(RunPaths paths, ProcessGroup processes, Report report)
    : Scenario(paths, processes, report)
{
    private IDumps Dumps => _services.GetRequiredService<IDumps>();

    private string _address = string.Empty;

    public override async Task ExecuteAsync(CancellationToken cancellationToken)
    {
        await LoadAsync(cancellationToken);

        var ports = FreePorts(2).Select(port => port.ToString()).ToArray();
        var folder = Path.Combine(_paths.DataDirectory, "my site");
        Directory.CreateDirectory(folder);
        _address = $"http://127.0.0.1:{ports[1]}/";

        var php = await InstallAsync("php", cancellationToken, changed: new Dictionary<string, string> { ["port"] = ports[0] });
        var nginx = await InstallAsync("nginx", cancellationToken, changed: new Dictionary<string, string>
        {
            ["port"] = ports[1], ["documentRoot"] = folder, ["runtimeAddress"] = $"127.0.0.1:{ports[0]}",
        });
        await InstallAsync("composer", cancellationToken, hasService: false);

        foreach (var subject in new[] { php, nginx })
        {
            await _control.StartAsync(new ServiceStartRequest { Subject = subject, RequestedBy = ServiceRequester.Person }, cancellationToken);
        }

        // A value can be given a name since PHP 8.
        var named = !php.Installation.Version.StartsWith('7');
        await File.WriteAllTextAsync(Path.Combine(folder, "plain.php"),
            """
            <?php
            class Customer { public $name = 'علي'; protected $age = 30; private $card = null; public $self; function __construct() { $this->self = $this; } }
            dump(['city' => 'بغداد', 'price' => 12.5, 'open' => true, 'bytes' => "\xff"], customer: new Customer());
            echo 'the page';
            """.Replace("customer: ", named ? "customer: " : "", StringComparison.Ordinal), cancellationToken);
        await File.WriteAllTextAsync(Path.Combine(folder, "ends.php"), "<?php echo 'before '; dd('last'); echo 'never';", cancellationToken);
        await File.WriteAllTextAsync(Path.Combine(folder, "own.php"), "<?php if (!function_exists('dump')) { echo 'free'; } else { echo 'taken'; }", cancellationToken);
        await File.WriteAllTextAsync(Path.Combine(folder, "large.php"), "<?php dump(str_repeat('x', 2000000)); dump(range(1, 5000)); echo 'the page';", cancellationToken);
        await File.WriteAllTextAsync(Path.Combine(folder, "library.php"),
            "<?php require 'vendor/autoload.php';\ndump(new DateTime('2026-01-02'), ['a' => 1]);\necho 'the page';", cancellationToken);

        _report.Check("nothing is there until it is asked for", (await GetAsync("own.php", cancellationToken)).Body == "free");

        var on = await Dumps.TurnOnAsync(cancellationToken);
        var sources = await Dumps.RefreshAsync(cancellationToken);
        Require(_report.Check("it catches", on.IsSuccess && Dumps.IsOn && sources is { Ready: 1, NeedRepair.Count: 0 }, Describe(on.Problems)));

        var page = await GetAsync("plain.php?id=5", cancellationToken);
        var dump = await NextAsync(cancellationToken);
        _report.Check("the page stays as it is", page is { Status: HttpStatusCode.OK, Body: "the page" }, page.Body);
        Require(_report.Check("what it showed arrives",
            dump is { Line: 3, Ended: false, Values: [{ Label: "" } first, { } second] } && second.Label == (named ? "customer" : "") &&
                dump.File == Path.Combine(folder, "plain.php") && dump.Address == $"GET {_address}plain.php?id=5" &&
                first.Text.Contains("\"city\" => \"بغداد\"", StringComparison.Ordinal) && first.Text.Contains("12.5", StringComparison.Ordinal) &&
                second.Text.Contains("+name: \"علي\"", StringComparison.Ordinal) && second.Text.Contains("#age: 30", StringComparison.Ordinal) &&
                second.Text.Contains("-card: null", StringComparison.Ordinal) && second.Text.Contains("(above)", StringComparison.Ordinal),
            $"{dump?.File}:{dump?.Line} {dump?.Address} {string.Join(" | ", dump?.Values.Select(value => $"{value.Label}={value.Text}") ?? []).ReplaceLineEndings(" ")}"));

        page = await GetAsync("ends.php", cancellationToken);
        dump = await NextAsync(cancellationToken);
        _report.Check("dd() stops the page and says where to look",
            page.Body.StartsWith("before Stopped by dd()", StringComparison.Ordinal) && dump is { Ended: true, Values: [{ Text: "\"last\"" }] }, $"{(int)page.Status} {page.Body}");

        page = await GetAsync("large.php", cancellationToken);
        await NextAsync(cancellationToken);
        dump = await NextAsync(cancellationToken);
        _report.Check("something large is cut and arrives", page.Body == "the page" && dump is { Values: [{ Text.Length: > 1000 and <= 500_000 }] }, $"{dump?.Values[0].Text.Length}");

        var composer = Path.Combine(_installed.Single(entry => entry.Installation.PackageId.Value == "composer").Installation.InstallRoot, "composer.phar");
        using (var fetch = Process.Start(new ProcessStartInfo(Path.Combine(php.Installation.InstallRoot, "php.exe"), [composer, "require", "symfony/var-dumper", "--no-interaction", "--quiet"])
        {
            WorkingDirectory = folder, CreateNoWindow = true,
        })!)
        {
            await fetch.WaitForExitAsync(cancellationToken);
            Require(_report.Check("the library most projects have is there", fetch.ExitCode == 0));
        }

        page = await GetAsync("library.php", cancellationToken);
        dump = await NextAsync(cancellationToken);
        _report.Check("with it, its own way of showing things is used",
            page.Body == "the page" && dump is { Line: 2, Values: [{ } date, { } list] } && date.Text.StartsWith("DateTime @", StringComparison.Ordinal) && list.Text.StartsWith("array:1 [", StringComparison.Ordinal),
            $"{page.Body} {string.Join(" | ", dump?.Values.Select(value => value.Text) ?? []).ReplaceLineEndings(" ")}");

        Dumps.Clear();
        await Task.WhenAll(Enumerable.Range(0, 20).Select(number => GetAsync($"plain.php?n={number}", cancellationToken)));
        await Task.Delay(500, cancellationToken);
        _report.Check("many at once all arrive", Dumps.Caught.Select(one => one.Address).Distinct().Count() == 20, $"{Dumps.Caught.Count}");

        // Any page in a browser can reach a port on this computer.
        Dumps.Clear();
        var watch = Path.Combine(php.Installation.InstallRoot, "devserver-dumps.json");
        var told = await File.ReadAllTextAsync(watch, cancellationToken);
        var port = System.Text.Json.JsonDocument.Parse(told).RootElement.GetProperty("port").GetInt32();
        await SayAsync(port, "POST / HTTP/1.1\r\nHost: 127.0.0.1\r\n\r\n{\"values\":[]}", cancellationToken);
        await SayAsync(port, """{"key":"wrong","file":"x","line":1,"address":"","ends":false,"values":[{"label":"","text":"forged"}]}""", cancellationToken);
        await Task.Delay(500, cancellationToken);
        _report.Check("a stranger is not listened to", Dumps.Caught.Count == 0);

        await Dumps.TurnOffAsync(cancellationToken);
        _report.Check("off again, nothing is left", !Dumps.IsOn && !File.Exists(watch) && (await GetAsync("own.php", cancellationToken)).Body == "free");

        // As after this application was ended by force.
        await File.WriteAllTextAsync(watch, told, cancellationToken);
        var clock = Stopwatch.StartNew();
        page = await GetAsync("plain.php", cancellationToken);
        _report.Check("with nobody listening the page shows it itself, and soon",
            page.Body.EndsWith("the page", StringComparison.Ordinal) && page.Body.Contains("بغداد", StringComparison.Ordinal) && clock.Elapsed < TimeSpan.FromSeconds(3), Seconds(clock));
    }

    private int _seen;

    /// <summary>The next one, in the order they were sent.</summary>
    private async Task<CaughtDump?> NextAsync(CancellationToken cancellationToken)
    {
        for (var attempt = 0; attempt < 50; attempt++)
        {
            if (Dumps.Caught is { } all && all.Count > _seen)
            {
                return all[all.Count - ++_seen];
            }

            await Task.Delay(100, cancellationToken);
        }

        return null;
    }

    private async Task<(HttpStatusCode Status, string Body)> GetAsync(string page, CancellationToken cancellationToken)
    {
        using var answer = await _http.GetAsync(_address + page, cancellationToken);
        return (answer.StatusCode, await answer.Content.ReadAsStringAsync(cancellationToken));
    }

    private static async Task SayAsync(int port, string text, CancellationToken cancellationToken)
    {
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, port, cancellationToken);
        await client.GetStream().WriteAsync(System.Text.Encoding.UTF8.GetBytes(text), cancellationToken);
    }
}
