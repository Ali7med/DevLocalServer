using System.Text.Json;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.ProjectManager;
using DevServer.Core.Modules.ServiceManager;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace DevServer.EndToEnd;

/// <summary>An AI tool looks after a project through the program that is made for it (CR-74).</summary>
internal sealed class McpScenario(RunPaths paths, ProcessGroup processes, Report report, string root)
    : Scenario(paths, processes, report)
{
    private McpClient _client = null!;

    public override async Task ExecuteAsync(CancellationToken cancellationToken)
    {
        await LoadAsync(cancellationToken);
        var ports = FreePorts(3).Select(port => port.ToString()).ToArray();
        var folder = Path.Combine(_paths.DataDirectory, "sites", "متجر");
        Directory.CreateDirectory(folder);
        await File.WriteAllTextAsync(Path.Combine(folder, "index.php"),
            """
            <?php
            if ($_SERVER['REQUEST_URI'] === '/away') { header('Location: /products'); exit; }
            dump(total: ['سعر' => 5]);
            echo 'مرحبا ', $_GET['name'] ?? '', $missing;
            """, cancellationToken);

        var php = await InstallAsync("php", cancellationToken, changed: new Dictionary<string, string> { ["port"] = ports[0] });
        await InstallAsync("nginx", cancellationToken, changed: new Dictionary<string, string> { ["port"] = ports[1], ["documentRoot"] = folder, ["runtimeAddress"] = $"127.0.0.1:{ports[0]}" });
        var mariadb = await InstallAsync("mariadb", cancellationToken, changed: new Dictionary<string, string> { ["port"] = ports[2] });

        var projects = _services.GetRequiredService<IProjectOperations>();
        var kind = await projects.IdentifyTypeAsync(folder, cancellationToken);
        var project = (await projects.RegisterAsync(new ProjectRegistrationRequest { Name = "متجر", Location = folder, Type = kind.Type!.Value }, cancellationToken)).Value!;
        await _services.GetRequiredService<IProjectEnvironmentSetup>().SetUpAsync(project.Id, cancellationToken);

        // The program itself, started and spoken to the way an AI tool does.
        await using var client = await McpClient.CreateAsync(
            new StdioClientTransport(new StdioClientTransportOptions
            {
                Name = "DevServer",
                Command = Path.Combine(AppContext.BaseDirectory, "Mcp", "DevServer.Mcp.exe"),
                Arguments = ["--folder", root],
                WorkingDirectory = folder,
            }), cancellationToken: cancellationToken);
        _client = client;
        var tools = await client.ListToolsAsync(cancellationToken: cancellationToken);
        Require(_report.Check("it starts and says what it can do",
            client.ServerInfo?.Name == "devserver" && client.ServerInstructions is { Length: > 100 } && tools.Count == 9 &&
                tools.All(tool => tool.Name.StartsWith("devserver_", StringComparison.Ordinal) && tool.ProtocolTool.Annotations is { DestructiveHint: false or null, OpenWorldHint: false }),
            string.Join(", ", tools.Select(tool => $"{tool.Name}{(tool.ProtocolTool.Annotations?.ReadOnlyHint == true ? "" : "*")}"))));

        var listed = await AskAsync("devserver_list_projects", new());
        var one = listed.GetProperty("projects")[0];
        _report.Check("it lists the project, in its own letters", one.GetProperty("name").GetString() == "متجر" && !one.GetProperty("isRunning").GetBoolean() && !_text.Contains("\\u", StringComparison.Ordinal), _text);

        var refused = await FailAsync("devserver_open_page", new() { ["project"] = "متجر" });
        _report.Check("a page of a stopped project says what to do", refused.Contains("devserver_start_project", StringComparison.Ordinal), refused);

        var started = await AskAsync("devserver_start_project", new() { ["project"] = folder });
        Require(_report.Check("it starts the project, found by its folder", started.GetProperty("isRunning").GetBoolean() && (await _control.StatusAsync(php, cancellationToken)).IsRunning, _text));

        var details = await AskAsync("devserver_get_project", new() { ["project"] = "متجر" });
        var place = details.GetProperty("programs").EnumerateArray().First(program => program.GetProperty("name").GetString() == "PHP").GetProperty("folder").GetString()!;
        _report.Check("it names the servers, the extensions and the PHP to use",
            File.Exists(Path.Combine(place, "php.exe")) && details.GetProperty("servers").EnumerateArray().Any(server => server.GetProperty("extensions") is { ValueKind: JsonValueKind.Array } on && on.EnumerateArray().Any(name => name.GetString() == "curl")), _text);

        var page = await AskAsync("devserver_open_page", new() { ["project"] = "متجر", ["path"] = "/?name=Ali" });
        _report.Check("a page comes with its dumps and its errors",
            page.GetProperty("status").GetInt32() == 200 && page.GetProperty("body").GetString()!.Contains("مرحبا Ali", StringComparison.Ordinal) &&
                page.GetProperty("dumps") is var dumps && dumps.GetArrayLength() == 1 && dumps[0].GetProperty("line").GetInt32() == 3 && dumps[0].GetProperty("label").GetString() == "total" && dumps[0].GetProperty("value").GetString()!.Contains("\"سعر\" => 5", StringComparison.Ordinal) &&
                page.GetProperty("newErrors").EnumerateArray().Any(line => line.GetString()!.Contains("Undefined variable $missing", StringComparison.Ordinal)), _text);

        page = await AskAsync("devserver_open_page", new() { ["project"] = "متجر", ["path"] = "/away" });
        _report.Check("a redirect is told and not followed", page.GetProperty("status").GetInt32() == 302 && page.GetProperty("redirectsTo").GetString() == "/products", _text);

        var elsewhere = new List<string>();

        foreach (var path in new[] { "//example.com/", "http://example.com/", "\\\\example.com", "products", "@example.com/" })
        {
            elsewhere.Add(await FailAsync("devserver_open_page", new() { ["project"] = "متجر", ["path"] = path }));
        }

        _report.Check("no path leads anywhere else", elsewhere.All(answer => answer.Contains("own site", StringComparison.Ordinal)), string.Join(" | ", elsewhere.Distinct()));

        // The window is catching too, and goes on after.
        var own = _services.GetRequiredService<IDumps>();
        await own.TurnOnAsync(cancellationToken);
        await AskAsync("devserver_open_page", new() { ["project"] = "متجر" });
        var before = own.Caught.Count;
        var address = (await _services.GetRequiredService<IProjectSites>().AddressesAsync(cancellationToken))[project.Id];
        await _http.GetStringAsync(address, cancellationToken);
        await Task.Delay(500, cancellationToken);
        _report.Check("the Dumps page keeps what is its own", before == 0 && own.Caught.Count == 1, $"{before}, {own.Caught.Count}");
        await own.TurnOffAsync(cancellationToken);

        await AskAsync("devserver_control_server", new() { ["server"] = "mariadb", ["action"] = "Start" });
        var databases = await AskAsync("devserver_list_databases", new());
        _report.Check("it starts a server and asks it for its databases",
            (await _control.StatusAsync(mariadb, cancellationToken)).IsRunning && databases.GetProperty("servers")[0] is var server && server.GetProperty("isRunning").GetBoolean() && server.GetProperty("failure").ValueKind == JsonValueKind.Null, _text);

        var log = await AskAsync("devserver_read_log", new() { ["server"] = "php", ["contains"] = "missing", ["lines"] = 5 });
        _report.Check("it reads a log", log.GetProperty("logs").EnumerateArray().Any(entry => entry.GetProperty("lines").GetArrayLength() > 0), _text);

        var unknown = await FailAsync("devserver_get_project", new() { ["project"] = "shop" });
        var absent = await FailAsync("devserver_read_log", new() { ["server"] = "redis" });
        _report.Check("what is not there is said, with what is", unknown.Contains("متجر", StringComparison.Ordinal) && absent.Contains("mariadb", StringComparison.Ordinal), $"{unknown} | {absent}");

        var stopped = await AskAsync("devserver_stop_project", new() { ["project"] = "متجر" });
        _report.Check("it stops the project", !stopped.GetProperty("isRunning").GetBoolean() && !(await _control.StatusAsync(php, cancellationToken)).IsRunning, _text);
        await AskAsync("devserver_control_server", new() { ["server"] = "mariadb", ["action"] = "Stop" });

        // As before an update, which replaces its files.
        var program = Path.Combine(AppContext.BaseDirectory, "Mcp", "DevServer.Mcp.exe");
        var closed = await DevServer.Infrastructure.Discovery.AiProgram.EndAsync(cancellationToken);
        var free = CanBeReplaced(program);

        // Windows lets go of a program's file a moment after the program.
        for (var attempt = 0; attempt < 20 && !free; attempt++)
        {
            await Task.Delay(100, cancellationToken);
            free = CanBeReplaced(program);
        }

        _report.Check("an update can end it", closed && free, $"ended {closed}, its file is free {free}, left {System.Diagnostics.Process.GetProcessesByName("DevServer.Mcp").Length}");
    }

    private static bool CanBeReplaced(string file)
    {
        try
        {
            using var open = new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private string _text = string.Empty;

    private async Task<JsonElement> AskAsync(string tool, Dictionary<string, object?> arguments)
    {
        var answer = await _client.CallToolAsync(tool, arguments);
        _text = string.Concat(answer.Content.OfType<TextContentBlock>().Select(block => block.Text));
        Require(answer.IsError != true || _report.Check(tool, false, _text));

        return JsonDocument.Parse(_text).RootElement;
    }

    private async Task<string> FailAsync(string tool, Dictionary<string, object?> arguments)
    {
        var answer = await _client.CallToolAsync(tool, arguments);

        return answer.IsError == true ? string.Concat(answer.Content.OfType<TextContentBlock>().Select(block => block.Text)) : "it was allowed";
    }
}
