using System.Globalization;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Results;
using Microsoft.Extensions.Logging;

namespace DevServer.Core.Capabilities;

/// <summary>Runs the commands of a Project (CR-78, CR-79).</summary>
public sealed class ProjectProcesses : IProjectProcesses
{
    private const string PortPlaceholder = "{port}";

    /// <summary>Where the ports of Projects' own programs begin: what most of them use themselves.</summary>
    private const int FirstPort = 3000;

    private const int LastPort = 65535;

    /// <summary>A command with a mistake in it ends within so many looks, and the user is told.</summary>
    private const int LooksUntilSettled = 15;

    /// <summary>
    /// How often a program is looked at until it answers. One that takes longer, because it is being built,
    /// goes on starting, and its address says so.
    /// </summary>
    private const int LooksUntilAnswer = 100;

    /// <summary>The time between two looks at a command that was just started.</summary>
    public TimeSpan Interval { get; init; } = TimeSpan.FromMilliseconds(200);

    private readonly IProjectStore _projects;
    private readonly IProjectConfigurationStore _configuration;
    private readonly IProjectTypeSource _types;
    private readonly IProjectInspector _inspector;
    private readonly IProjectTools _tools;
    private readonly IServiceRegistry _registry;
    private readonly IStartedProjects _started;
    private readonly IFreePorts _ports;
    private readonly IPortProbe _probe;
    private readonly ILogFiles _logs;
    private readonly ILogger<ProjectProcesses> _log;

    public ProjectProcesses(
        IProjectStore projects,
        IProjectConfigurationStore configuration,
        IProjectTypeSource types,
        IProjectInspector inspector,
        IProjectTools tools,
        IServiceRegistry registry,
        IStartedProjects started,
        IFreePorts ports,
        IPortProbe probe,
        ILogFiles logs,
        ILogger<ProjectProcesses> log)
    {
        _projects = projects;
        _configuration = configuration;
        _types = types;
        _inspector = inspector;
        _tools = tools;
        _registry = registry;
        _started = started;
        _ports = ports;
        _probe = probe;
        _logs = logs;
        _log = log;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<ProjectProcess>> ListAsync(ProjectId projectId, CancellationToken cancellationToken = default)
    {
        if (await PlanAsync(projectId, cancellationToken).ConfigureAwait(false) is not { } plan)
        {
            return [];
        }

        var isStarted = (await _started.StartedAsync(cancellationToken).ConfigureAwait(false)).Contains(projectId);
        var listed = new List<ProjectProcess>();

        foreach (var process in plan.Processes)
        {
            var isRunning = IsRunning(projectId, process.Id);

            listed.Add(process with
            {
                IsRunning = isRunning,
                Reason = isStarted && process is { IsOn: true, Command.Length: > 0 } && !isRunning
                    ? await LastWordAsync(projectId, process.Id, cancellationToken).ConfigureAwait(false)
                    : null,
            });
        }

        return listed;
    }

    /// <inheritdoc />
    public async Task<OperationResult> SwitchAsync(ProjectId projectId, string id, bool on, CancellationToken cancellationToken = default)
    {
        if (await PlanAsync(projectId, cancellationToken).ConfigureAwait(false) is not { } plan ||
            plan.Processes.FirstOrDefault(process => process.Id == id) is not { } process)
        {
            return Absent(id);
        }

        var before = plan.Configuration.Processes.FirstOrDefault(entry => entry.Id == id) ?? new ConfiguredProcess { Id = id };
        var written = await WriteAsync(plan.Configuration, before with { IsOn = on }, cancellationToken).ConfigureAwait(false);

        return !written.IsSuccess ? written
            : !on ? await StopOneAsync(projectId, id, cancellationToken).ConfigureAwait(false)
            : await IsStartedAsync(projectId, cancellationToken).ConfigureAwait(false)
                ? await StartOneAsync(plan, process, cancellationToken).ConfigureAwait(false)
                : OperationResult.Success();
    }

    /// <inheritdoc />
    public async Task<OperationResult> SaveAsync(
        ProjectId projectId,
        string? id,
        string name,
        string command,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(command);

        if (await PlanAsync(projectId, cancellationToken).ConfigureAwait(false) is not { } plan)
        {
            return Absent(id ?? name);
        }

        var known = plan.Processes.FirstOrDefault(process => process.Id == id);
        command = command.Trim();
        name = name.Trim();

        // Only the Project's own program may have none: somebody else starts it then.
        if ((command.Length == 0 && known is not { IsApp: true }) || command.AsSpan().ContainsAny('\r', '\n') ||
            (known is null or { IsOwn: true } && name.Length == 0))
        {
            return OperationResult.Failure(Problem.Error(ProblemCodes.ProjectProcessInvalid));
        }

        var entry = new ConfiguredProcess
        {
            Id = known?.Id ?? NewId(plan),
            Name = known is null or { IsOwn: true } ? name : null,
            Command = command,
            IsOn = known?.IsOn ?? true,
        };

        var written = await WriteAsync(plan.Configuration, entry, cancellationToken).ConfigureAwait(false);

        if (!written.IsSuccess)
        {
            return written;
        }

        var stopped = await StopOneAsync(projectId, entry.Id, cancellationToken).ConfigureAwait(false);

        return stopped.IsSuccess && entry.IsOn && await IsStartedAsync(projectId, cancellationToken).ConfigureAwait(false)
            ? await StartOneAsync(plan, new ProjectProcess { Id = entry.Id, Name = entry.Name, Command = command, IsOn = true }, cancellationToken).ConfigureAwait(false)
            : stopped;
    }

    /// <inheritdoc />
    public async Task<OperationResult> RemoveAsync(ProjectId projectId, string id, CancellationToken cancellationToken = default)
    {
        var read = await _configuration.ReadAsync(projectId, cancellationToken).ConfigureAwait(false);

        if (read.Value is not { } configuration)
        {
            return OperationResult.Failure([.. read.Problems]);
        }

        var stopped = await StopOneAsync(projectId, id, cancellationToken).ConfigureAwait(false);

        if (!stopped.IsSuccess)
        {
            return stopped;
        }

        await _registry.DeregisterAsync(ServiceName.ForProject(projectId, id), cancellationToken).ConfigureAwait(false);

        return await _configuration
            .WriteAsync(configuration with { Processes = [.. configuration.Processes.Where(entry => entry.Id != id)] }, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<int?> PortAsync(ProjectId projectId, CancellationToken cancellationToken = default) =>
        (await _configuration.ReadAsync(projectId, cancellationToken).ConfigureAwait(false)).Value?.AppPort;

    /// <inheritdoc />
    public async Task<OperationResult> UsePortAsync(ProjectId projectId, int port, CancellationToken cancellationToken = default)
    {
        if (port is < 1 or > LastPort)
        {
            return OperationResult.Failure(Problem.Error(ProblemCodes.ProjectProcessInvalid));
        }

        if (await PlanAsync(projectId, cancellationToken).ConfigureAwait(false) is not { } plan)
        {
            return Absent(ProjectProcess.App);
        }

        var configuration = plan.Configuration with { AppPort = port };
        var written = await _configuration.WriteAsync(configuration, cancellationToken).ConfigureAwait(false);

        if (!written.IsSuccess || plan.Processes.FirstOrDefault(process => process.IsApp) is not { } app || !IsRunning(projectId, app.Id))
        {
            return written;
        }

        var stopped = await StopOneAsync(projectId, app.Id, cancellationToken).ConfigureAwait(false);

        return stopped.IsSuccess
            ? await StartOneAsync(plan with { Configuration = configuration }, app, cancellationToken).ConfigureAwait(false)
            : stopped;
    }

    /// <inheritdoc />
    public async Task<OperationResult> PrepareAsync(ProjectId projectId, CancellationToken cancellationToken = default)
    {
        if (await PlanAsync(projectId, cancellationToken).ConfigureAwait(false) is not { } plan ||
            plan.Configuration.AppPort is not null || !plan.Kind.IsApp)
        {
            return OperationResult.Success();
        }

        var others = new HashSet<int>();

        foreach (var other in await _projects.GetAllAsync(cancellationToken).ConfigureAwait(false))
        {
            if ((await _configuration.ReadAsync(other.Id, cancellationToken).ConfigureAwait(false)).Value?.AppPort is { } taken)
            {
                others.Add(taken);
            }
        }

        var port = await _ports.NextAsync(FirstPort, null, cancellationToken).ConfigureAwait(false);

        while (others.Contains(port) && port < LastPort)
        {
            port = await _ports.NextAsync(port + 1, null, cancellationToken).ConfigureAwait(false);
        }

        return await ChangeAsync(projectId, now => now with { AppPort = port }, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<bool> HasMovedAsync(ProjectId projectId, CancellationToken cancellationToken = default)
    {
        var read = await _configuration.ReadAsync(projectId, cancellationToken).ConfigureAwait(false);

        if (read.Value is not { AppPort: { } port } configuration || !await _probe.IsInUseAsync(port, cancellationToken).ConfigureAwait(false))
        {
            return false;
        }

        var isOnIpv6 = await _probe.IsOnlyOnIpv6Async(port, cancellationToken).ConfigureAwait(false);

        return isOnIpv6 != configuration.AppIsOnIpv6 &&
            (await ChangeAsync(projectId, now => now with { AppIsOnIpv6 = isOnIpv6 }, cancellationToken).ConfigureAwait(false)).IsSuccess;
    }

    /// <summary>
    /// Read again just before. Asking for ports takes a while, and the same file says meanwhile that the project is being
    /// prepared, or no longer is: written from what was read before, that would be taken back.
    /// </summary>
    private async Task<OperationResult> ChangeAsync(
        ProjectId projectId, Func<ProjectConfiguration, ProjectConfiguration> change, CancellationToken cancellationToken)
    {
        var read = await _configuration.ReadAsync(projectId, cancellationToken).ConfigureAwait(false);

        return read.Value is { } now
            ? await _configuration.WriteAsync(change(now), cancellationToken).ConfigureAwait(false)
            : OperationResult.Failure([.. read.Problems]);
    }

    /// <inheritdoc />
    public async Task<OperationResult> StartAsync(ProjectId projectId, CancellationToken cancellationToken = default)
    {
        if (await PlanAsync(projectId, cancellationToken).ConfigureAwait(false) is not { } plan)
        {
            return OperationResult.Success();
        }

        var results = await Task
            .WhenAll(plan.Processes
                .Where(process => process is { IsOn: true, Command.Length: > 0 })
                .Select(process => StartOneAsync(plan, process, cancellationToken)))
            .ConfigureAwait(false);
        var problems = results.SelectMany(result => result.Problems).ToArray();

        return problems.Length == 0 ? OperationResult.Success() : OperationResult.Failure(problems);
    }

    /// <inheritdoc />
    public async Task<OperationResult> StopAsync(ProjectId projectId, CancellationToken cancellationToken = default)
    {
        if (await PlanAsync(projectId, cancellationToken).ConfigureAwait(false) is not { } plan)
        {
            return OperationResult.Success();
        }

        var results = await Task
            .WhenAll(plan.Processes.Select(process => StopOneAsync(projectId, process.Id, cancellationToken)))
            .ConfigureAwait(false);
        var problems = results.SelectMany(result => result.Problems).ToArray();

        return problems.Length == 0 ? OperationResult.Success() : OperationResult.Failure(problems);
    }

    /// <inheritdoc />
    public async Task<bool?> AnswersAsync(ProjectId projectId, CancellationToken cancellationToken = default) =>
        await PlanAsync(projectId, cancellationToken).ConfigureAwait(false) is { Kind.IsApp: true } plan &&
            plan.Processes.FirstOrDefault(process => process.IsApp) is { Command.Length: > 0 }
                ? IsRunning(projectId, ProjectProcess.App)
                : null;

    /// <inheritdoc />
    public async Task ForgetAsync(ProjectId projectId, CancellationToken cancellationToken = default)
    {
        await StopAsync(projectId, cancellationToken).ConfigureAwait(false);

        foreach (var process in (await PlanAsync(projectId, cancellationToken).ConfigureAwait(false))?.Processes ?? [])
        {
            await _registry.DeregisterAsync(ServiceName.ForProject(projectId, process.Id), cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task<OperationResult> StartOneAsync(Plan plan, ProjectProcess process, CancellationToken cancellationToken)
    {
        var name = ServiceName.ForProject(plan.Project.Id, process.Id);

        if (process.Command.Length == 0 || IsRunning(plan.Project.Id, process.Id))
        {
            return OperationResult.Success();
        }

        var port = plan.Configuration.AppPort?.ToString(CultureInfo.InvariantCulture);

        // Said before it is started: many programs quietly take the next port, where nobody looks.
        if (process.IsApp && plan.Configuration.AppPort is { } wanted &&
            await _probe.IsInUseAsync(wanted, cancellationToken).ConfigureAwait(false))
        {
            var holder = await _probe.DescribeListenerAsync(wanted, cancellationToken).ConfigureAwait(false);
            return OperationResult.Failure(Problem.Error(ProblemCodes.ServicePortInUse, plan.Project.Name, $"{wanted}: {holder}"));
        }

        var tools = await _tools.ForAsync(plan.Project.Id, cancellationToken).ConfigureAwait(false);

        if (tools.Value is not { } toolset)
        {
            return OperationResult.Failure([.. tools.Problems]);
        }

        var environment = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            // It is read in a file and not in a terminal.
            ["NO_COLOR"] = "1",
        };

        foreach (var (variable, value) in plan.Kind.Environment)
        {
            environment[variable] = value.Replace(PortPlaceholder, port, StringComparison.Ordinal);
        }

        var registered = await _registry.RegisterAsync(
            new ServiceRegistration
            {
                Name = name,
                DisplayName = $"{plan.Project.Name}: {process.Name ?? process.Id}",
                StartType = ServiceStartType.Manual,
                Account = ServiceAccount.LocalSystem,
                Executable = process.Command.Replace(PortPlaceholder, port, StringComparison.Ordinal),
                Arguments = [],
                Environment = environment,
                SearchFirst = [.. toolset.Tools.Select(tool => tool.Directory)],
                SearchNot = toolset.OtherVersions,
                WorkingDirectory = plan.Project.Location,
                IsCommand = true,
            },
            cancellationToken).ConfigureAwait(false);

        if (!registered.IsSuccess)
        {
            return registered;
        }

        var started = await _registry.StartAsync(name, cancellationToken).ConfigureAwait(false);

        if (started.IsSuccess && await StaysAsync(plan, process, cancellationToken).ConfigureAwait(false))
        {
            _log.LogInformation("{Project} runs {Process}", plan.Project.Id.Value, process.Id);
            return OperationResult.Success();
        }

        return OperationResult.Failure(Problem.Error(
            ProblemCodes.ProjectProcessFailed,
            component: process.Name ?? process.Id,
            detail: await LastWordAsync(plan.Project.Id, process.Id, cancellationToken).ConfigureAwait(false)));
    }

    /// <summary>Whether it is still there after a moment, or as soon as it answers.</summary>
    private async Task<bool> StaysAsync(Plan plan, ProjectProcess process, CancellationToken cancellationToken)
    {
        for (var looks = 0; looks < (process.IsApp ? LooksUntilAnswer : LooksUntilSettled); looks++)
        {
            await Task.Delay(Interval, cancellationToken).ConfigureAwait(false);

            if (!IsRunning(plan.Project.Id, process.Id))
            {
                return false;
            }

            if (process.IsApp && plan.Configuration.AppPort is { } port && await _probe.IsInUseAsync(port, cancellationToken).ConfigureAwait(false))
            {
                return true;
            }
        }

        return true;
    }

    private async Task<OperationResult> StopOneAsync(ProjectId projectId, string id, CancellationToken cancellationToken)
    {
        if (!IsRunning(projectId, id))
        {
            return OperationResult.Success();
        }

        var stopped = await _registry.StopAsync(ServiceName.ForProject(projectId, id), cancellationToken).ConfigureAwait(false);

        // Stopped means that its port can be used, for its own next start as well.
        if (stopped.IsSuccess && id == ProjectProcess.App &&
            await PortAsync(projectId, CancellationToken.None).ConfigureAwait(false) is { } port)
        {
            await _probe.IsReleasedAsync(port, CancellationToken.None).ConfigureAwait(false);
        }

        return stopped;
    }

    private bool IsRunning(ProjectId projectId, string id) =>
        _registry.Query(ServiceName.ForProject(projectId, id)).State == ServiceRunState.Running;

    private async Task<bool> IsStartedAsync(ProjectId projectId, CancellationToken cancellationToken) =>
        (await _started.StartedAsync(cancellationToken).ConfigureAwait(false)).Contains(projectId);

    private async Task<string?> LastWordAsync(ProjectId projectId, string id, CancellationToken cancellationToken)
    {
        const int MostLetters = 300;

        if (await _logs.ReadAsync(_logs.OfService(ServiceName.ForProject(projectId, id)).Path, 0, cancellationToken).ConfigureAwait(false) is not { } tail)
        {
            return null;
        }

        // What the command said itself. The lines around it are the runner's, and begin with a time.
        var own = tail.Lines.Where(line => line.Trim().Length > 0 && !line.Contains(" [Information] ", StringComparison.Ordinal) &&
            !line.Contains(" [Error] ", StringComparison.Ordinal) && !line.Contains(" [Warning] ", StringComparison.Ordinal)).ToArray();
        var line = own.LastOrDefault(text => text.Contains("error", StringComparison.OrdinalIgnoreCase)) ?? own.LastOrDefault();

        return line is null ? null : line.Trim() is { Length: > MostLetters } long_ ? long_[..MostLetters] : line.Trim();
    }

    private Task<OperationResult> WriteAsync(ProjectConfiguration configuration, ConfiguredProcess entry, CancellationToken cancellationToken) =>
        _configuration.WriteAsync(
            configuration with
            {
                Processes = configuration.Processes.Any(existing => existing.Id == entry.Id)
                    ? [.. configuration.Processes.Select(existing => existing.Id == entry.Id ? entry : existing)]
                    : [.. configuration.Processes, entry],
            },
            cancellationToken);

    private static string NewId(Plan plan)
    {
        var number = 1;

        while (plan.Processes.Any(process => process.Id == Named(number)))
        {
            number++;
        }

        return Named(number);

        static string Named(int number) => string.Create(CultureInfo.InvariantCulture, $"own-{number}");
    }

    private static OperationResult Absent(string id) =>
        OperationResult.Failure(Problem.Error(ProblemCodes.ProjectProcessInvalid, detail: id));

    private async Task<Plan?> PlanAsync(ProjectId projectId, CancellationToken cancellationToken)
    {
        var project = await _projects.GetAsync(projectId, cancellationToken).ConfigureAwait(false);
        var read = await _configuration.ReadAsync(projectId, cancellationToken).ConfigureAwait(false);

        if (project.Value is not { } known || read.Value is not { } configuration)
        {
            return null;
        }

        var types = await _types.ReadAsync(cancellationToken).ConfigureAwait(false);
        var kind = types.Value?.FirstOrDefault(type => type.Type == known.Type)
            ?? new ProjectTypeMarks { Type = known.Type, Name = known.Type.Value };
        var fitting = (await _inspector.ProcessesAsync(known.Location, kind, cancellationToken).ConfigureAwait(false)).ToList();

        // One whose program cannot be told from its files still has one, and the user says which.
        if (kind.IsApp && fitting.All(mark => mark.Id != ProjectProcess.App))
        {
            fitting.Insert(0, new ProjectProcessMark(ProjectProcess.App, string.Empty, IsOn: true, When: null));
        }

        var processes = fitting.Select(mark =>
        {
            var decided = configuration.Processes.FirstOrDefault(entry => entry.Id == mark.Id);

            return new ProjectProcess
            {
                Id = mark.Id,
                Command = decided?.Command ?? mark.Command,
                IsOn = decided?.IsOn ?? mark.IsOn,
            };
        });

        var own = configuration.Processes
            .Where(entry => entry is { Name: not null, Command: not null } && fitting.All(mark => mark.Id != entry.Id))
            .Select(entry => new ProjectProcess { Id = entry.Id, Name = entry.Name, Command = entry.Command!, IsOn = entry.IsOn });

        return new Plan(known, kind, configuration, [.. processes, .. own]);
    }

    private sealed record Plan(
        Project Project, ProjectTypeMarks Kind, ProjectConfiguration Configuration, IReadOnlyList<ProjectProcess> Processes);
}
