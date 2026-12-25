using System.Reflection;
using System.Text.Encodings.Web;
using System.Text.Json;
using DevServer.Core.Abstractions;
using DevServer.Core.DependencyInjection;
using DevServer.Infrastructure.DependencyInjection;
using DevServer.Infrastructure.Paths;
using DevServer.Mcp;
using DevServer.Packages.DependencyInjection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ModelContextProtocol;

// Empty, because the usual one reads settings from the folder it is started in, and that is the user's project.
var builder = Host.CreateEmptyApplicationBuilder(settings: null);

// Standard output belongs to the protocol.
builder.Logging.AddConsole(options => options.LogToStandardErrorThreshold = LogLevel.Trace).SetMinimumLevel(LogLevel.Warning);

// Only for a check, which must not touch what the user has.
if (args is ["--folder", { Length: > 0 } folder])
{
    builder.Services.AddSingleton<IAppPaths>(AppPaths.Under(folder));
}

builder.Services.AddSingleton<IApprovalService, RefuseEverything>();
builder.Services.AddInfrastructure();
builder.Services.AddPackageDefinitions();
builder.Services.AddModules();
builder.Services.AddSingleton<Ready>();
builder.Services.AddSingleton<ProjectLogReader>();

builder.Services
    .AddMcpServer(options =>
    {
        options.ServerInfo = new()
        {
            Name = "devserver",
            Title = "DevServer",
            Version = Assembly.GetExecutingAssembly().GetName().Version!.ToString(3),
        };
        options.ServerInstructions =
            """
            DevServer runs local web projects on this Windows computer: PHP in several versions, nginx, Apache, MySQL, MariaDB, PostgreSQL and more.
            Find a project with devserver_list_projects. Run its commands (php, composer, npm, artisan) with the programs devserver_get_project names, because the ones on PATH may be another version.
            After changing code, devserver_open_page shows what the page answers, what it passed to dump() or dd(), and what PHP and the project itself wrote to their logs meanwhile.
            An error of a queue job or of an earlier request is in the project's own log: devserver_read_log with the project's name.
            Nothing here installs, removes or deletes anything. The user does that in the DevServer window.
            """;
    })
    .WithStdioServerTransport()
    .WithTools<Tools>(new JsonSerializerOptions(McpJsonUtilities.DefaultOptions) { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });

await builder.Build().RunAsync().ConfigureAwait(false);
