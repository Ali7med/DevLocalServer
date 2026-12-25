using System.ComponentModel;
using System.Text.Json.Serialization;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.EnvironmentManager;
using DevServer.Core.Modules.ProjectManager;
using DevServer.Core.Modules.ServiceManager;
using DevServer.Core.Results;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace DevServer.Mcp;

/// <summary>
/// What an AI tool can do here: look, start, stop and open a page. None of it installs or deletes.
/// </summary>
[McpServerToolType]
internal sealed class Tools(
    Ready ready,
    IProjectOperations projects,
    IEnvironmentOperations environments,
    IProjectSites sites,
    IProjectTools programs,
    IProjectServiceResolver resolver,
    IServiceOperations services,
    IServiceEndpointSource endpoints,
    IPackageIndexSource catalog,
    IInstalledServices installations,
    IPackageModules modules,
    IDatabases databases,
    ILogFiles logs,
    ProjectLogReader projectLogs,
    IPageVisitor visitor)
{
    private const int MostLogLines = 500;

    [McpServerTool(Name = "devserver_list_projects", Title = "List projects", ReadOnly = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Lists the web projects DevServer knows on this computer: name, folder, kind (laravel, wordpress, php, node, static), whether each runs, and the address to open it at.")]
    public async Task<ProjectList> ListProjectsAsync(CancellationToken cancellationToken)
    {
        await ready.WhenAsync(cancellationToken).ConfigureAwait(false);
        var addresses = await sites.AddressesAsync(cancellationToken).ConfigureAwait(false);
        var found = new List<ProjectSummary>();

        foreach (var project in await projects.ListAsync(cancellationToken).ConfigureAwait(false))
        {
            found.Add(await SummaryAsync(project, addresses, cancellationToken).ConfigureAwait(false));
        }

        return new ProjectList(found);
    }

    [McpServerTool(Name = "devserver_get_project", Title = "Look at a project", ReadOnly = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Says what one project runs on: its servers with version, port and whether they run, the PHP extensions that are on, and the full path of each program (php, composer, node, git) to use for its commands.")]
    public async Task<ProjectDetails> GetProjectAsync(
        [Description("The project's name, or its folder. For example: Shop, or D:\\work\\shop.")] string project,
        CancellationToken cancellationToken)
    {
        var found = await FindAsync(project, cancellationToken).ConfigureAwait(false);
        var addresses = await sites.AddressesAsync(cancellationToken).ConfigureAwait(false);
        var subjects = (await resolver.ResolveAsync(found.Id, cancellationToken).ConfigureAwait(false)).Value ?? [];
        var tools = await programs.ForAsync(found.Id, cancellationToken).ConfigureAwait(false);

        return new ProjectDetails(
            await SummaryAsync(found, addresses, cancellationToken).ConfigureAwait(false),
            await ServersAsync(subjects, cancellationToken).ConfigureAwait(false),
            [.. (tools.Value?.Tools ?? []).Select(tool => new ProgramPlace(tool.Name, tool.Version, tool.Directory))]);
    }

    [McpServerTool(Name = "devserver_start_project", Title = "Start a project", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Starts the servers a project needs, and answers with its address. Starting one that runs changes nothing.")]
    public async Task<ProjectSummary> StartProjectAsync(
        [Description("The project's name, or its folder.")] string project,
        CancellationToken cancellationToken)
    {
        var found = await FindAsync(project, cancellationToken).ConfigureAwait(false);
        Demand(await projects.StartAsync(found.Id, cancellationToken).ConfigureAwait(false), $"{found.Name} did not start.");

        return await SummaryAsync(found, await sites.AddressesAsync(cancellationToken).ConfigureAwait(false), cancellationToken).ConfigureAwait(false);
    }

    [McpServerTool(Name = "devserver_stop_project", Title = "Stop a project", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Stops a project's servers. Servers that another running project uses go on. No data is lost.")]
    public async Task<ProjectSummary> StopProjectAsync(
        [Description("The project's name, or its folder.")] string project,
        CancellationToken cancellationToken)
    {
        var found = await FindAsync(project, cancellationToken).ConfigureAwait(false);
        Demand(await projects.StopAsync(found.Id, cancellationToken).ConfigureAwait(false), $"{found.Name} did not stop.");

        return await SummaryAsync(found, await sites.AddressesAsync(cancellationToken).ConfigureAwait(false), cancellationToken).ConfigureAwait(false);
    }

    // Not read-only: a page can do anything, and only its own project's.
    [McpServerTool(Name = "devserver_open_page", Title = "Open a page of a project", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false, UseStructuredContent = true)]
    [Description("Requests a page of a running project with GET, as a browser would but without running its JavaScript. Answers with the status, the body (up to 20,000 characters), where it redirects to, every value the page passed to dump() or dd() with file and line, and what was written meanwhile to the error logs of its servers and to the project's own log. Redirects are not followed.")]
    public async Task<PageAnswer> OpenPageAsync(
        [Description("The project's name, or its folder.")] string project,
        [Description("The path on the site, with its query. For example: /products?page=2")] string path = "/",
        CancellationToken cancellationToken = default)
    {
        var found = await FindAsync(project, cancellationToken).ConfigureAwait(false);

        if (!(await sites.AddressesAsync(cancellationToken).ConfigureAwait(false)).TryGetValue(found.Id, out var home))
        {
            throw new McpException($"{found.Name} has no address, because no web server is chosen for it. The user chooses one in DevServer, on the Projects page.");
        }

        // The path is the caller's and the server never is.
        if (!path.StartsWith('/') || path.StartsWith("//", StringComparison.Ordinal) || path.Contains('\\') ||
            !Uri.TryCreate(home, path, out var address) || address.Authority != home.Authority)
        {
            throw new McpException("The path has to start with one slash and stay on the project's own site, for example /products?page=2.");
        }

        // A database has its own things to say meanwhile, which are not about this page.
        var databaseServers = ((await catalog.ReadAsync(cancellationToken).ConfigureAwait(false)).Value ?? [])
            .Where(package => package.Type == PackageType.DatabaseServer).Select(package => package.PackageId).ToHashSet();
        var subjects = ((await resolver.ResolveAsync(found.Id, cancellationToken).ConfigureAwait(false)).Value ?? [])
            .Where(subject => !databaseServers.Contains(subject.Installation.PackageId)).ToList();
        var answer = await visitor.VisitAsync(
            new PageRequest { Address = address, Servers = subjects, OwnLogs = token => projectLogs.PathsAsync(found, token), TakesDumps = true },
            cancellationToken).ConfigureAwait(false);

        return answer.Failure is null
            ? answer
            : throw new McpException($"{answer.Failure} {(await StatusAsync(found, cancellationToken).ConfigureAwait(false) == ProjectStatus.Running ? "Its servers run, so look at devserver_read_log." : "The project does not run. Start it with devserver_start_project.")}");
    }

    [McpServerTool(Name = "devserver_list_servers", Title = "List servers", ReadOnly = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Lists every installed server (PHP, nginx, Apache, MySQL, MariaDB, PostgreSQL, MongoDB, Garnet, Mailpit) with its version, its port on 127.0.0.1 and whether it runs. Databases are reached as root (postgres in PostgreSQL) without a password unless the user set one.")]
    public async Task<ServerList> ListServersAsync(CancellationToken cancellationToken)
    {
        await ready.WhenAsync(cancellationToken).ConfigureAwait(false);

        return new ServerList(await ServersAsync(await InstalledAsync(cancellationToken).ConfigureAwait(false), cancellationToken).ConfigureAwait(false));
    }

    [McpServerTool(Name = "devserver_control_server", Title = "Start or stop a server", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Starts, stops or restarts one installed server. Restart PHP after changing php.ini. Other projects may use the same server.")]
    public async Task<ServerState> ControlServerAsync(
        [Description("The server's id from devserver_list_servers, for example php or mysql.")] string server,
        [Description("What to do with it.")] ServerAction action,
        [Description("The version, when several are installed. For example: 8.5.9")] string? version = null,
        CancellationToken cancellationToken = default)
    {
        var subject = await ServerAsync(server, version, cancellationToken).ConfigureAwait(false);
        var request = new ServiceStartRequest { Subject = subject, RequestedBy = ServiceRequester.Person };
        var report = action switch
        {
            ServerAction.Start => await services.StartAsync(request, cancellationToken).ConfigureAwait(false),
            ServerAction.Stop => await services.StopAsync(subject, cancellationToken).ConfigureAwait(false),
            _ => await services.RestartAsync(request, cancellationToken).ConfigureAwait(false),
        };

        return report.IsRunning == (action != ServerAction.Stop)
            ? (await ServersAsync([subject], cancellationToken).ConfigureAwait(false))[0]
            : throw new McpException(Explain.Say($"{server} {subject.Installation.Version} is {report.State} now.", report.Problems));
    }

    [McpServerTool(Name = "devserver_read_log", Title = "Read logs", ReadOnly = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Reads the newest lines of the logs of one project or of one server, newest last. Give a project for errors in its code: Laravel and WordPress catch them and write them to a log of their own, and the commands that run with a project (a queue worker, a program of its own) have theirs here too. Give the server php for PHP projects without a log of their own, and for errors that end PHP itself.")]
    public async Task<LogList> ReadLogAsync(
        [Description("The server's id from devserver_list_servers, for example php or nginx. Leave it out when you give a project.")] string? server = null,
        [Description("The project's name, or its folder, to read what the project writes itself.")] string? project = null,
        [Description("The version of the server, when several are installed.")] string? version = null,
        [Description("How many lines of each log, 1 to 500.")] int lines = 50,
        [Description("Only lines that contain this text, whatever its case.")] string? contains = null,
        CancellationToken cancellationToken = default)
    {
        var wanted = Math.Clamp(lines, 1, MostLogLines);
        var read = new List<LogText>();

        if (string.IsNullOrWhiteSpace(server) && string.IsNullOrWhiteSpace(project))
        {
            throw new McpException("Say which project or which server. devserver_list_projects and devserver_list_servers name them.");
        }

        if (!string.IsNullOrWhiteSpace(project))
        {
            var found = await FindAsync(project, cancellationToken).ConfigureAwait(false);
            read.AddRange(await projectLogs.ReadAsync(found, wanted, contains, cancellationToken).ConfigureAwait(false));

            if (read.Count == 0 && string.IsNullOrWhiteSpace(server))
            {
                throw new McpException($"{found.Name} writes no log of its own that DevServer knows of. Errors in PHP code are in the log of the server php.");
            }
        }

        if (!string.IsNullOrWhiteSpace(server))
        {
            var subject = await ServerAsync(server, version, cancellationToken).ConfigureAwait(false);

            foreach (var file in await logs.OfAsync(subject.Installation, cancellationToken).ConfigureAwait(false))
            {
                read.Add(new LogText(
                    file.Kind.ToString().ToLowerInvariant(),
                    file.Path,
                    await ProjectLogReader.TailAsync(logs, file.Path, wanted, contains, cancellationToken).ConfigureAwait(false)));
            }
        }

        return new LogList(read);
    }

    [McpServerTool(Name = "devserver_list_databases", Title = "List databases", ReadOnly = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Lists the databases on every MySQL, MariaDB and PostgreSQL server that runs now. Their contents are not read.")]
    public async Task<DatabaseList> ListDatabasesAsync(CancellationToken cancellationToken)
    {
        await ready.WhenAsync(cancellationToken).ConfigureAwait(false);
        var found = new List<DatabaseNames>();

        foreach (var server in await databases.ServersAsync(cancellationToken).ConfigureAwait(false))
        {
            var names = server.IsRunning ? await databases.ListAsync(server, cancellationToken).ConfigureAwait(false) : null;
            found.Add(new DatabaseNames(
                server.PackageId.Value, server.Version, server.IsRunning, names?.Value ?? [],
                names is { IsSuccess: false } ? Explain.Say("It could not be asked.", names.Problems) : null));
        }

        return new DatabaseList(found);
    }

    // ---- finding ----

    private async Task<Project> FindAsync(string wanted, CancellationToken cancellationToken)
    {
        await ready.WhenAsync(cancellationToken).ConfigureAwait(false);
        var all = await projects.ListAsync(cancellationToken).ConfigureAwait(false);
        var place = wanted.Trim().TrimEnd('\\', '/').Replace('/', '\\');

        return all.FirstOrDefault(project => string.Equals(project.Name, wanted.Trim(), StringComparison.OrdinalIgnoreCase))
            ?? all.FirstOrDefault(project => string.Equals(project.Location.TrimEnd('\\'), place, StringComparison.OrdinalIgnoreCase))
            ?? throw new McpException(all.Count == 0
                ? "DevServer knows no project yet. The user adds one in DevServer, on the Projects page."
                : $"There is no project called {wanted}. There are: {string.Join(", ", all.Select(project => project.Name))}.");
    }

    private async Task<ServiceSubject> ServerAsync(string wanted, string? version, CancellationToken cancellationToken)
    {
        await ready.WhenAsync(cancellationToken).ConfigureAwait(false);
        var installed = await InstalledAsync(cancellationToken).ConfigureAwait(false);
        var named = installed.Where(subject => string.Equals(subject.Installation.PackageId.Value, wanted.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();

        if (named.Count == 0)
        {
            throw new McpException($"{wanted} is not installed. Installed are: {string.Join(", ", installed.Select(subject => subject.Installation.PackageId.Value).Distinct())}. The user installs more in DevServer, on the Packages page.");
        }

        if (version is not null)
        {
            named = [.. named.Where(subject => subject.Installation.Version == version.Trim())];
        }

        return named is [{ } only]
            ? only
            : throw new McpException($"Say which version of {wanted}: {string.Join(", ", installed.Where(subject => subject.Installation.PackageId.Value == wanted.Trim().ToLowerInvariant()).Select(subject => subject.Installation.Version))}.");
    }

    /// <summary>Every installation that runs as a service.</summary>
    private async Task<IReadOnlyList<ServiceSubject>> InstalledAsync(CancellationToken cancellationToken)
    {
        var found = (await installations.ListAsync(cancellationToken).ConfigureAwait(false)).Select(entry => entry.Subject).ToArray();

        var reports = await services.StatusAsync(found, cancellationToken).ConfigureAwait(false);

        return [.. found.Zip(reports).Where(pair => pair.Second.IsDeclared).Select(pair => pair.First)];
    }

    // ---- describing ----

    private async Task<ProjectStatus?> StatusAsync(Project project, CancellationToken cancellationToken) =>
        (await projects.StatusAsync(project.Id, cancellationToken).ConfigureAwait(false)).Value?.Status;

    private async Task<ProjectSummary> SummaryAsync(Project project, IReadOnlyDictionary<ProjectId, Uri> addresses, CancellationToken cancellationToken)
    {
        var assigned = await projects.AssignedEnvironmentAsync(project.Id, cancellationToken).ConfigureAwait(false);
        var environment = (await environments.ListAsync(cancellationToken).ConfigureAwait(false)).FirstOrDefault(candidate => candidate.Id == assigned.Value);

        return new ProjectSummary(
            project.Name,
            project.Location,
            project.Type.Value,
            await StatusAsync(project, cancellationToken).ConfigureAwait(false) == ProjectStatus.Running,
            addresses.GetValueOrDefault(project.Id)?.AbsoluteUri,
            [.. (environment?.Supplies ?? []).Select(supplied => $"{supplied.PackageId.Value} {supplied.Version}")]);
    }

    private async Task<IReadOnlyList<ServerState>> ServersAsync(IReadOnlyList<ServiceSubject> subjects, CancellationToken cancellationToken)
    {
        var reports = await services.StatusAsync(subjects, cancellationToken).ConfigureAwait(false);
        var found = new List<ServerState>();

        foreach (var (subject, report) in subjects.Zip(reports))
        {
            var record = subject.Installation;
            var extensions = await modules.ReadAsync(record, cancellationToken).ConfigureAwait(false) is { } known
                ? ModuleList.Parse(subject.ConfigurationValues.GetValueOrDefault(known.Value))
                    .Concat(known.Modules.Where(module => module.IsSetByUser).Select(module => module.Name))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList()
                : null;

            found.Add(new ServerState(
                record.PackageId.Value,
                record.Version,
                report.IsRunning,
                endpoints.Endpoints(record.PackageId, subject.ConfigurationValues) is [{ } endpoint, ..] ? endpoint.Port : null,
                record.InstallRoot,
                extensions));
        }

        return found;
    }

    private static void Demand(OperationResult result, string otherwise)
    {
        if (!result.IsSuccess)
        {
            throw new McpException(Explain.Say(otherwise, result.Problems));
        }
    }
}

[JsonConverter(typeof(JsonStringEnumConverter<ServerAction>))]
internal enum ServerAction
{
    Start = 0,

    Stop = 1,

    Restart = 2,
}

internal sealed record ProjectList(IReadOnlyList<ProjectSummary> Projects);

internal sealed record ProjectSummary(string Name, string Folder, string Kind, bool IsRunning, string? Address, IReadOnlyList<string> RunsOn);

internal sealed record ProjectDetails(ProjectSummary Project, IReadOnlyList<ServerState> Servers, IReadOnlyList<ProgramPlace> Programs);

/// <param name="Folder">Where the program is. Put it first on PATH, or call the program there.</param>
internal sealed record ProgramPlace(string Name, string Version, string Folder);

internal sealed record ServerList(IReadOnlyList<ServerState> Servers);

internal sealed record ServerState(string Id, string Version, bool IsRunning, int? Port, string Folder, IReadOnlyList<string>? Extensions);

internal sealed record LogList(IReadOnlyList<LogText> Logs);

/// <param name="Note">Why there is nothing in it, or null.</param>
internal sealed record LogText(string Kind, string Path, IReadOnlyList<string> Lines, string? Note = null);

internal sealed record DatabaseList(IReadOnlyList<DatabaseNames> Servers);

internal sealed record DatabaseNames(string Server, string Version, bool IsRunning, IReadOnlyList<string> Databases, string? Failure);
