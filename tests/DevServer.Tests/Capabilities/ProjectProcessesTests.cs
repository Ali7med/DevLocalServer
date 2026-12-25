using DevServer.Core.Abstractions;
using DevServer.Core.Capabilities;
using DevServer.Core.Domain;
using DevServer.Core.Results;
using DevServer.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DevServer.Tests.Capabilities;

/// <summary>The commands that run with a Project (CR-78), and the program that answers for it (CR-79).</summary>
public sealed class ProjectProcessesTests
{
    private readonly FakeProjectStore _projects = new();
    private readonly Settings _settings = new();
    private readonly FakeServiceRegistry _registry = new();
    private readonly FakeProjectProcesses.Logs _logs = new();
    private FakePortProbe _probe = new();
    private IReadOnlyList<ProjectProcessMark> _fitting = [new("queue", "work --all", IsOn: false, When: null)];

    private ProjectProcesses Processes() => new(
        _projects,
        _settings,
        new Kinds(),
        new Folder(() => _fitting),
        new FakeProjectTools { Toolset = new ProjectToolset { Location = @"D:\shop", Tools = [new ProjectTool("Runtime", "1.0", @"C:\runtime")], OtherVersions = [@"C:\older"] } },
        _registry,
        _projects,
        new Ports(() => _probe.OnAsked?.Invoke()),
        _probe,
        _logs,
        NullLogger<ProjectProcesses>.Instance)
    {
        Interval = TimeSpan.Zero,
    };

    [Fact]
    public async Task What_the_kind_of_project_can_run_is_offered_and_not_started()
    {
        var project = await AddAsync();

        Assert.Equal([("queue", "work --all", false)], (await Processes().ListAsync(project)).Select(process => (process.Id, process.Command, process.IsOn)));
        Assert.True((await Processes().StartAsync(project)).IsSuccess);
        Assert.Empty(_registry.Starts);
    }

    [Fact]
    public async Task One_that_is_switched_on_starts_with_the_project_in_its_folder_with_its_tools()
    {
        var project = await AddAsync();
        await Processes().SwitchAsync(project, "queue", on: true);

        // The project does not run, so neither does this.
        Assert.Empty(_registry.Starts);

        Assert.True((await Processes().StartAsync(project)).IsSuccess);
        var started = Assert.Single(_registry.Registrations);
        Assert.Equal((Name(project, "queue"), "work --all", @"D:\shop", true), (started.Name.Value, started.Executable, started.WorkingDirectory, started.IsCommand));
        Assert.Equal([@"C:\runtime"], started.SearchFirst);
        Assert.Equal([@"C:\older"], started.SearchNot);
        Assert.True(Assert.Single(await Processes().ListAsync(project)).IsRunning);

        await Processes().StopAsync(project);
        Assert.Equal([Name(project, "queue")], _registry.Stops);
    }

    [Fact]
    public async Task In_a_project_that_runs_the_switch_acts_at_once()
    {
        var project = await AddAsync();
        await _projects.SetStartedAsync(project, started: true);

        await Processes().SwitchAsync(project, "queue", on: true);
        Assert.Single(_registry.Starts);

        await Processes().SwitchAsync(project, "queue", on: false);
        Assert.Single(_registry.Stops);
    }

    [Fact]
    public async Task A_command_of_the_users_own_is_added_changed_and_taken_away()
    {
        var project = await AddAsync();
        await _projects.SetStartedAsync(project, started: true);

        Assert.True((await Processes().SaveAsync(project, null, " Worker ", " node worker.js ")).IsSuccess);
        var own = (await Processes().ListAsync(project)).Single(process => process.IsOwn);
        Assert.Equal(("Worker", "node worker.js", true, true), (own.Name, own.Command, own.IsOn, own.IsRunning));

        await Processes().SaveAsync(project, own.Id, "Worker", "node other.js");
        Assert.Equal("node other.js", _registry.Registrations[^1].Executable);
        Assert.Single(_registry.Stops);

        await Processes().RemoveAsync(project, own.Id);
        Assert.DoesNotContain(await Processes().ListAsync(project), process => process.IsOwn);
        Assert.Contains(own.Id, Assert.Single(_registry.Deregistrations), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("", "node worker.js")]
    [InlineData("Worker", " ")]
    [InlineData("Worker", "one\ntwo")]
    public async Task A_command_without_a_name_or_of_more_than_one_line_is_refused(string name, string command)
    {
        var project = await AddAsync();

        Assert.Equal(ProblemCodes.ProjectProcessInvalid, Assert.Single((await Processes().SaveAsync(project, null, name, command)).Problems).Code);
        Assert.Single(await Processes().ListAsync(project));
    }

    [Fact]
    public async Task One_that_ends_at_once_is_named_with_what_it_said_and_the_others_run()
    {
        var project = await AddAsync();
        await Processes().SaveAsync(project, null, "Worker", "node missing.js");
        await Processes().SwitchAsync(project, "queue", on: true);
        _logs.Lines =
        [
            "2026-12-23 10:00:00.000 +03:00 [Information] Started 'cmd.exe'", "Error: Cannot find module", "at somewhere",
            "2026-12-23 10:00:01.000 +03:00 [Error] 'cmd.exe' exited",
        ];
        _registry.StartFailure = Problem.Error(ProblemCodes.ServiceStartFailed);

        var result = await Processes().StartAsync(project);

        Assert.Equal(2, result.Problems.Count);
        var problem = result.Problems.Single(candidate => candidate.Component == "Worker");
        Assert.Equal((ProblemCodes.ProjectProcessFailed, "Error: Cannot find module"), (problem.Code, problem.Detail));
    }

    [Fact]
    public async Task A_program_of_the_projects_own_gets_a_port_that_no_other_project_has()
    {
        _fitting = [new("app", "serve --port {port}", IsOn: true, When: null)];
        var first = await AddAsync("app");
        var second = await AddAsync("app");

        await Processes().PrepareAsync(first);
        await Processes().PrepareAsync(second);
        await Processes().PrepareAsync(second);
        Assert.Equal((3000, 3001), (await Processes().PortAsync(first), await Processes().PortAsync(second)));

        await Processes().StartAsync(second);
        var started = Assert.Single(_registry.Registrations);
        Assert.Equal("serve --port 3001", started.Executable);
        Assert.Equal("3001", started.Environment["PORT"]);
        Assert.True(await Processes().AnswersAsync(second));
        Assert.False(await Processes().AnswersAsync(first));

        // A project that a web server answers for has none.
        var site = await AddAsync();
        await Processes().PrepareAsync(site);
        Assert.Null(await Processes().PortAsync(site));
        Assert.Null(await Processes().AnswersAsync(site));
    }

    [Fact]
    public async Task A_port_somebody_else_has_is_said_before_anything_is_started()
    {
        _fitting = [new("app", "serve", IsOn: true, When: null)];
        var project = await AddAsync("app");
        await Processes().PrepareAsync(project);
        _probe = new FakePortProbe { InUse = [3000], Listener = "other (12)" };

        var problem = Assert.Single((await Processes().StartAsync(project)).Problems);

        Assert.Equal((ProblemCodes.ServicePortInUse, "3000: other (12)"), (problem.Code, problem.Detail));
        Assert.Empty(_registry.Starts);
    }

    [Fact]
    public async Task A_program_that_cannot_be_told_from_the_files_is_the_users_to_name_or_to_start()
    {
        _fitting = [];
        var project = await AddAsync("app");
        await Processes().PrepareAsync(project);

        var app = Assert.Single(await Processes().ListAsync(project));
        Assert.True(app is { IsApp: true, IsOn: true, Command: "" });

        // Somebody else starts it: nothing is started and nothing is wrong.
        Assert.True((await Processes().StartAsync(project)).IsSuccess);
        Assert.Null(await Processes().AnswersAsync(project));

        Assert.True((await Processes().SaveAsync(project, "app", "", "python app.py {port}")).IsSuccess);
        await Processes().StartAsync(project);
        Assert.Equal("python app.py 3000", Assert.Single(_registry.Registrations).Executable);

        Assert.True((await Processes().SaveAsync(project, "app", "", "")).IsSuccess);
        Assert.Equal("", Assert.Single(await Processes().ListAsync(project)).Command);
    }

    [Fact]
    public async Task Where_it_answers_is_noticed_once()
    {
        _fitting = [new("app", "serve", IsOn: true, When: null)];
        var project = await AddAsync("app");
        await Processes().PrepareAsync(project);
        _probe = new FakePortProbe { InUse = [3000], OnIpv6 = true };

        Assert.True(await Processes().HasMovedAsync(project));
        Assert.False(await Processes().HasMovedAsync(project));
        Assert.True(_settings.All[project].AppIsOnIpv6);
    }

    [Fact]
    public async Task What_is_written_down_while_a_port_is_looked_for_stays()
    {
        _fitting = [new("app", "serve", IsOn: true, When: null)];
        var project = await AddAsync("app");
        var isPreparing = true;
        _probe = new FakePortProbe { OnIpv6 = true, OnAsked = () => _settings.All[project] = Now() with { IsPreparing = isPreparing } };

        await Processes().PrepareAsync(project);
        Assert.Equal((3000, true), (_settings.All[project].AppPort, _settings.All[project].IsPreparing));

        isPreparing = false;
        _probe = new FakePortProbe { InUse = [3000], OnIpv6 = true, OnAsked = _probe.OnAsked };
        Assert.True(await Processes().HasMovedAsync(project));
        Assert.Equal((true, false), (_settings.All[project].AppIsOnIpv6, _settings.All[project].IsPreparing));

        ProjectConfiguration Now() => _settings.All.GetValueOrDefault(project) ??
            new ProjectConfiguration { ProjectId = project, Values = new Dictionary<string, string>() };
    }

    [Fact]
    public async Task Of_a_removed_project_nothing_is_left()
    {
        var project = await AddAsync();
        await Processes().SwitchAsync(project, "queue", on: true);
        await Processes().StartAsync(project);

        await Processes().ForgetAsync(project);

        Assert.Equal([Name(project, "queue")], _registry.Stops);
        Assert.Equal([Name(project, "queue")], _registry.Deregistrations);
    }

    private static string Name(ProjectId project, string id) => $"DevServer_project_{project.Value}_{id}";

    private async Task<ProjectId> AddAsync(string kind = "site")
    {
        Assert.True(ProjectType.TryCreate(kind, out var type));
        var project = new Project
        {
            Id = ProjectId.New(), Name = "Shop", Location = @"D:\shop", Type = type.Value, Origin = ProjectOrigin.Registered, RegisteredAt = DateTimeOffset.UnixEpoch,
        };
        Assert.True((await _projects.AddAsync(project)).IsSuccess);

        return project.Id;
    }

    private sealed class Kinds : IProjectTypeSource
    {
        public Task<OperationResult<IReadOnlyList<ProjectTypeMarks>>> ReadAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(OperationResult<IReadOnlyList<ProjectTypeMarks>>.Success(
            [
                new ProjectTypeMarks { Type = ProjectType.TryCreate("site", out var site) ? site.Value : default, Name = "Site" },
                new ProjectTypeMarks
                {
                    Type = ProjectType.TryCreate("app", out var app) ? app.Value : default,
                    Name = "App",
                    IsApp = true,
                    Environment = new Dictionary<string, string> { ["PORT"] = "{port}" },
                },
            ]));
    }

    private sealed class Folder(Func<IReadOnlyList<ProjectProcessMark>> fitting) : IProjectInspector
    {
        // Everything fits a site, and an application only has a program.
        public Task<IReadOnlyList<ProjectProcessMark>> ProcessesAsync(string location, ProjectTypeMarks type, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ProjectProcessMark>>([.. fitting().Where(mark => type.IsApp == (mark.Id == ProjectProcess.App))]);

        public Task<string?> ReadWordAsync(string location, IReadOnlyList<string> files, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<OperationResult<ProjectLocation>> InspectAsync(string location, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ProjectTypeMarks?> RecogniseAsync(
            string fullPath, IReadOnlyList<ProjectTypeMarks> types, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class Ports(Action asked) : IFreePorts
    {
        public Task<int> NextAsync(int wanted, InstallationRecord? except = null, CancellationToken cancellationToken = default)
        {
            asked();
            return Task.FromResult(wanted);
        }

        public Task<IReadOnlyList<int>> ChooseAsync(IReadOnlyList<WantedPort> wanted, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<PortHolder?> HolderAsync(int port, InstallationRecord? except = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public IReadOnlyDictionary<string, int> PortsOf(DevServer.Core.Modules.ServiceManager.ServiceSubject subject) => throw new NotSupportedException();
    }

    private sealed class Settings : IProjectConfigurationStore
    {
        public Dictionary<ProjectId, ProjectConfiguration> All { get; } = [];

        public Task<OperationResult<ProjectConfiguration>> ReadAsync(ProjectId projectId, CancellationToken cancellationToken = default) =>
            Task.FromResult(OperationResult<ProjectConfiguration>.Success(All.GetValueOrDefault(projectId)
                ?? new ProjectConfiguration { ProjectId = projectId, Values = new Dictionary<string, string>() }));

        public Task<OperationResult> WriteAsync(ProjectConfiguration configuration, CancellationToken cancellationToken = default)
        {
            All[configuration.ProjectId] = configuration;
            return Task.FromResult(OperationResult.Success());
        }

        public Task<OperationResult> RemoveAsync(ProjectId projectId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
