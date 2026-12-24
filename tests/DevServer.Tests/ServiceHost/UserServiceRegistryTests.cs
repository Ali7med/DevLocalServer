using System.Diagnostics;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Results;
using DevServer.Infrastructure.DependencyInjection;
using DevServer.Infrastructure.Discovery;
using DevServer.Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DevServer.Tests.ServiceHost;

/// <summary>
/// CR-49, driven for real: the built host, a real child process and no fake in between.
/// </summary>
/// <remarks>
/// The defect that kept every service from ever starting sat behind a faked registry. So the
/// one thing these do not do is fake the registry.
/// </remarks>
public sealed class UserServiceRegistryTests : IDisposable
{
    // Not ping, which JobObjectDriveTests finds its own child by.
    private static readonly string Waits = Path.Combine(Environment.SystemDirectory, "waitfor.exe");

    private readonly TemporaryDirectory _directory = new();
    private readonly ServiceProvider _services;
    private readonly ServiceName _name = ServiceName.Derive(PackageId.TryCreate("sample", out var id) ? id.Value : default, "1.0");

    public UserServiceRegistryTests()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IAppPaths>(new TestAppPaths(_directory));
        services.AddLogging();
        services.AddInfrastructure();
        _services = services.BuildServiceProvider();
    }

    public void Dispose()
    {
        Registry().StopAsync(_name).GetAwaiter().GetResult();
        _services.Dispose();
        _directory.Dispose();
    }

    [Fact]
    public void The_application_runs_services_as_the_user_and_not_through_the_elevated_helper()
    {
        Assert.IsType<UserServiceRegistry>(_services.GetRequiredService<IServiceRegistry>());
    }

    [Fact]
    public async Task A_service_starts_and_a_later_run_of_the_application_can_see_and_stop_it()
    {
        Assert.False(Registry().Query(_name).IsRegistered);

        await Register(Waits, "/T", "600", "DevServerTest" + Guid.NewGuid().ToString("N"));
        Assert.Equal(ServiceRunState.Stopped, Registry().Query(_name).State);

        var started = await Registry().StartAsync(_name);
        Assert.True(started.IsSuccess, Describe(started));

        // A different instance each time, which is all a restarted application would have.
        Assert.Equal(ServiceRunState.Running, Registry().Query(_name).State);

        var refused = await Registry().DeregisterAsync(_name, _directory.Path);
        Assert.False(refused.IsSuccess);

        var stopped = await Registry().StopAsync(_name);
        Assert.True(stopped.IsSuccess, Describe(stopped));
        Assert.Equal(ServiceRunState.Stopped, Registry().Query(_name).State);

        Assert.True((await Registry().DeregisterAsync(_name, _directory.Path)).IsSuccess);
        Assert.False(Registry().Query(_name).IsRegistered);
    }

    [Fact]
    public async Task Registering_again_replaces_what_the_service_is_started_with()
    {
        await Register(Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/c", "exit 3");
        Assert.False((await Registry().StartAsync(_name)).IsSuccess);

        await Register(Waits, "/T", "600", "DevServerTest" + Guid.NewGuid().ToString("N"));

        var started = await Registry().StartAsync(_name);
        Assert.True(started.IsSuccess, Describe(started));
    }

    [Fact]
    public async Task Everything_running_can_be_stopped_at_once_before_an_update()
    {
        await Register(Waits, "/T", "600", "DevServerTest" + Guid.NewGuid().ToString("N"));
        Assert.True((await Registry().StartAsync(_name)).IsSuccess);

        var stopped = await Registry().StopAllAsync();

        Assert.True(stopped.IsSuccess, Describe(stopped));
        Assert.Equal(ServiceRunState.Stopped, Registry().Query(_name).State);
    }

    [Fact]
    public async Task A_tool_that_will_not_run_is_reported_with_its_own_words()
    {
        await Register(Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/c", "echo port is taken>&2 & exit 3");

        var started = await Registry().StartAsync(_name);

        Assert.False(started.IsSuccess);
        var problem = Assert.Single(started.Problems);
        Assert.Equal(ProblemCodes.ServiceStartFailed, problem.Code);
        Assert.Contains("port is taken", problem.Detail, StringComparison.Ordinal);
        Assert.Equal(ServiceRunState.Stopped, Registry().Query(_name).State);
    }

    [Fact]
    public async Task A_service_whose_host_was_killed_is_not_reported_as_running()
    {
        await Register(Waits, "/T", "600", "DevServerTest" + Guid.NewGuid().ToString("N"));

        var log = new HostProcessId();
        Assert.True((await Registry(log).StartAsync(_name)).IsSuccess);

        using (var process = Process.GetProcessById(log.Value))
        {
            process.Kill();
            await process.WaitForExitAsync();
        }

        // Windows reports the exit a moment before it has closed the process's last handles.
        var waited = Stopwatch.StartNew();

        while (Registry().Query(_name).State == ServiceRunState.Running && waited.Elapsed < TimeSpan.FromSeconds(5))
        {
            await Task.Delay(20);
        }

        Assert.Equal(ServiceRunState.Stopped, Registry().Query(_name).State);
    }

    private UserServiceRegistry Registry(ILogger<UserServiceRegistry>? log = null) => new(
        new TestAppPaths(_directory),
        _services.GetRequiredService<IJsonFileStore>(),
        log ?? NullLogger<UserServiceRegistry>.Instance,
        Host());

    [Fact]
    public async Task A_command_runs_as_typed_keeps_what_it_says_and_ends_when_asked()
    {
        var tools = Directory.CreateDirectory(Path.Combine(_directory.Path, "tools")).FullName;
        File.WriteAllText(Path.Combine(tools, "greet.cmd"), $"@echo off\r\necho hello %~1 from %GREETER%\r\necho oh 1>&2\r\n\"{Waits}\" /T 600 DevServerTest{Guid.NewGuid():N}\r\n");

        await Registry().RegisterAsync(new ServiceRegistration
        {
            Name = _name,
            DisplayName = "Command",
            StartType = ServiceStartType.Manual,
            Account = ServiceAccount.LocalSystem,
            Executable = "greet \"my friend\" && echo done",
            Arguments = [],
            Environment = new Dictionary<string, string> { ["GREETER"] = "me" },
            SearchFirst = [tools],
            WorkingDirectory = _directory.Path,
            IsCommand = true,
        });

        var started = await Registry().StartAsync(_name);
        Assert.True(started.IsSuccess, Describe(started));

        var log = Path.Combine(_services.GetRequiredService<IAppPaths>().LogDirectory, "services", _name.Value + ".log");
        var said = string.Empty;

        for (var waited = 0; waited < 50 && !said.Contains("oh", StringComparison.Ordinal); waited++)
        {
            await Task.Delay(100);
            using var reader = new StreamReader(new FileStream(log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
            said = await reader.ReadToEndAsync();
        }

        Assert.Contains("hello my friend from me", said, StringComparison.Ordinal);

        // A batch file would ask whether it may end, and wait.
        var clock = Stopwatch.StartNew();
        var stopped = await Registry().StopAsync(_name);
        Assert.True(stopped.IsSuccess, Describe(stopped));
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(5), clock.Elapsed.ToString());
    }

    private async Task Register(string executable, params string[] arguments)
    {
        var registered = await Registry().RegisterAsync(new ServiceRegistration
        {
            Name = _name,
            DisplayName = "Sample",
            StartType = ServiceStartType.Manual,
            Account = ServiceAccount.LocalSystem,
            Executable = executable,
            Arguments = arguments,
            WorkingDirectory = _directory.Path,
        });

        Assert.True(registered.IsSuccess, Describe(registered));
    }

    private static string Describe(OperationResult result) =>
        string.Join("; ", result.Problems.Select(problem => $"{problem.Code} {problem.Component} {problem.Detail}"));

    /// <summary>The built host, found the way a Release or Debug run of the suite needs it.</summary>
    internal static string Host()
    {
        var built = new DirectoryInfo(AppContext.BaseDirectory);
        var root = built;

        while (root is not null && !File.Exists(Path.Combine(root.FullName, "DevServer.slnx")))
        {
            root = root.Parent;
        }

        Assert.NotNull(root);

        var host = Path.Combine(
            root.FullName, "src", "DevServer.ServiceHost", "bin", built.Parent!.Name, built.Name, "DevServer.ServiceHost.exe");

        Assert.True(File.Exists(host), $"No service host at {host}.");
        return host;
    }

    /// <summary>Reads the started host's process id out of the line that records it.</summary>
    private sealed class HostProcessId : ILogger<UserServiceRegistry>
    {
        public int Value { get; private set; }

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (state is IEnumerable<KeyValuePair<string, object?>> values &&
                values.FirstOrDefault(value => value.Key == "ProcessId").Value is int id)
            {
                Value = id;
            }
        }
    }
}
