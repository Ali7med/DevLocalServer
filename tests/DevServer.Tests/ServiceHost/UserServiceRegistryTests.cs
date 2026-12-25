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
    private readonly FakeInstalledPackageStore _installed = new();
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

        var refused = await Registry().DeregisterAsync(_name);
        Assert.False(refused.IsSuccess);

        var stopped = await Registry().StopAsync(_name);
        Assert.True(stopped.IsSuccess, Describe(stopped));
        Assert.Equal(ServiceRunState.Stopped, Registry().Query(_name).State);

        Assert.True((await Registry().DeregisterAsync(_name)).IsSuccess);
        Assert.False(Registry().Query(_name).IsRegistered);
    }

    /// <summary>The window and the program AI tools start. Only one of the two hosts goes on, and the service runs.</summary>
    [Fact]
    public async Task Two_processes_that_start_it_in_the_same_moment_are_both_told_that_it_runs()
    {
        await Register(Waits, "/T", "600", "DevServerTest" + Guid.NewGuid().ToString("N"));

        for (var round = 0; round < 3; round++)
        {
            var started = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => Task.Run(() => Registry().StartAsync(_name))));

            Assert.All(started, result => Assert.True(result.IsSuccess, Describe(result)));
            Assert.True((await Registry().StopAsync(_name)).IsSuccess);
        }
    }

    [Fact]
    public async Task Registering_again_replaces_what_the_service_is_started_with()
    {
        await Register(Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/c", "exit 3");
        Assert.False((await StartOneThatEndsAsync()).IsSuccess);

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

        var started = await StartOneThatEndsAsync();

        Assert.False(started.IsSuccess);
        var problem = Assert.Single(started.Problems);
        Assert.Equal(ProblemCodes.ServiceStartFailed, problem.Code);

        // Without the time and the sentence its host puts around it.
        Assert.Equal("port is taken", problem.Detail);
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

    [Fact]
    public async Task Whoever_looks_can_tell_a_service_that_was_asked_to_stop_from_one_that_ended_by_itself()
    {
        await Register(Waits, "/T", "600", "DevServerTest" + Guid.NewGuid().ToString("N"));
        Assert.True(Registry().Query(_name).WasAskedToStop, "Nothing has started it yet.");

        var log = new HostProcessId();
        Assert.True((await Registry(log).StartAsync(_name)).IsSuccess);
        Assert.False(Registry().Query(_name).WasAskedToStop);

        // Each with a registry of its own, as the window and the program AI tools start.
        Assert.True((await Registry().StopAsync(_name)).IsSuccess);
        Assert.Equal((ServiceRunState.Stopped, true), (Registry().Query(_name).State, Registry().Query(_name).WasAskedToStop));

        Assert.True((await Registry(log).StartAsync(_name)).IsSuccess);

        using (var process = Process.GetProcessById(log.Value))
        {
            process.Kill();
            await process.WaitForExitAsync();
        }

        for (var waited = Stopwatch.StartNew(); Registry().Query(_name).State == ServiceRunState.Running && waited.Elapsed < TimeSpan.FromSeconds(5);)
        {
            await Task.Delay(20);
        }

        // Asked for after it had gone, which does not make it the reason.
        await Registry().StopAsync(_name);
        Assert.Equal((ServiceRunState.Stopped, false), (Registry().Query(_name).State, Registry().Query(_name).WasAskedToStop));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task What_is_asked_while_a_service_is_starting_waits_until_it_has(bool stops)
    {
        await Register(Waits, "/T", "600", "DevServerTest" + Guid.NewGuid().ToString("N"));
        var registry = Registry();

        // Not awaited: its host is launched, which its log shows, and is not there yet for whoever looks.
        var starting = registry.StartAsync(_name);
        var log = Path.Combine(_services.GetRequiredService<IAppPaths>().LogDirectory, "services", _name.Value + ".log");

        while (!File.Exists(log) && !starting.IsCompleted)
        {
            await Task.Delay(5);
        }

        var asked = await (stops ? registry.StopAsync(_name) : registry.DeregisterAsync(_name));

        // Nothing runs that is not registered, and nothing runs that was stopped.
        Assert.True((await starting).IsSuccess);
        Assert.Equal(stops, asked.IsSuccess);
        Assert.Equal((true, stops ? ServiceRunState.Stopped : ServiceRunState.Running), (registry.Query(_name).IsRegistered, registry.Query(_name).State));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("as declared")]
    public async Task A_server_does_not_search_other_versions_or_copies_of_itself_and_finds_every_other_tool(string? declared)
    {
        // The command prompt stands for the server: it says what it was given.
        var server = Path.Combine(Environment.SystemDirectory, "cmd.exe");
        string Folder(string name) => Directory.CreateDirectory(Path.Combine(_directory.Path, name)).FullName;
        var (tool, newer, copy, users) = (Folder(@"tool\2.0"), Folder(@"sample\2.0"), Folder("copy"), Folder("users"));
        await File.WriteAllTextAsync(Path.Combine(copy, "cmd.exe"), "another copy");

        // Without a program of the server's name in it: a library alone is enough to be taken.
        _installed.With("tool", "2.0", tool).With("sample", "2.0", newer).With("sample", "1.0", Environment.SystemDirectory);
        var said = Path.Combine(_directory.Path, "said.txt");

        var registry = new UserServiceRegistry(
            new TestAppPaths(_directory), _services.GetRequiredService<IJsonFileStore>(), _installed, NullLogger<UserServiceRegistry>.Instance, Host())
        {
            Inherited = () => string.Join(';', tool, newer, Path.Combine(newer, "ext"), copy, users, Environment.SystemDirectory),
        };

        await registry.RegisterAsync(new ServiceRegistration
        {
            Name = _name,
            DisplayName = "Sample",
            StartType = ServiceStartType.Manual,
            Account = ServiceAccount.LocalSystem,
            Executable = server,
            Arguments = ["/c", $"echo %PATH%>{said}&{Waits} /T 600 DevServerTest{Guid.NewGuid():N}"],
            Environment = declared is null ? [] : new Dictionary<string, string> { ["PATH"] = declared },
            WorkingDirectory = _directory.Path,
        });

        var started = await registry.StartAsync(_name);
        Assert.True(started.IsSuccess, Describe(started));

        // It runs before it has said anything, and the file is there before its line is.
        var line = string.Empty;

        for (var waited = 0; waited < 300 && line.Length == 0; waited++)
        {
            await Task.Delay(100);
            line = File.Exists(said) ? (await Read(said)).Trim() : string.Empty;
        }

        Assert.Equal(declared ?? $"{tool};{users};{Environment.SystemDirectory}", line);
    }

    [Fact]
    public async Task A_host_says_it_has_stopped_only_when_the_programs_its_tool_started_are_gone_too()
    {
        var powershell = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
        var ready = Path.Combine(_directory.Path, "ready.txt");
        var name = "Local\\DevServerTest" + Guid.NewGuid().ToString("N");

        // As a worker that a server starts: it has the port, and it does not hear the request to end,
        // because its console is its own.
        var worker = Path.Combine(_directory.Path, "worker.ps1");
        await File.WriteAllTextAsync(
            worker,
            $"$l = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback, 0); $l.Start(); " +
            $"[IO.File]::WriteAllText('{ready}.new', \"$PID $($l.LocalEndpoint.Port)\"); Move-Item '{ready}.new' '{ready}'; Start-Sleep 600");

        var start = new ProcessStartInfo(Host()) { UseShellExecute = false, CreateNoWindow = true };

        foreach (var argument in new[]
        {
            "--child", powershell, "--working-directory", _directory.Path, "--stop-event", name, "--", "-NoProfile", "-Command",
            $"Start-Process '{powershell}' -WindowStyle Hidden -ArgumentList '-NoProfile -ExecutionPolicy Bypass -File \"{worker}\"'; Start-Sleep 600",
        })
        {
            start.ArgumentList.Add(argument);
        }

        using var host = Process.Start(start)!;

        try
        {
            for (var waited = 0; waited < 300 && !File.Exists(ready); waited++)
            {
                await Task.Delay(100);
            }

            var said = (await File.ReadAllTextAsync(ready)).Split(' ');
            using var process = Process.GetProcessById(int.Parse(said[0]));

            Assert.True(EventWaitHandle.TryOpenExisting(name, out var stop));
            stop.Set();
            stop.Dispose();

            // Looked at without a pause: what is wrong here is wrong for less than a tenth of a second.
            var clock = Stopwatch.StartNew();

            while (EventWaitHandle.TryOpenExisting(name, out stop))
            {
                stop.Dispose();
                Assert.True(clock.Elapsed < TimeSpan.FromSeconds(25), "The host did not stop.");
            }

            Assert.True(process.HasExited, "The host said it had stopped while the worker was still running.");

            var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, int.Parse(said[1]));
            listener.Start();
            listener.Stop();
        }
        finally
        {
            if (!host.HasExited)
            {
                host.Kill();
            }
        }
    }

    private UserServiceRegistry Registry(ILogger<UserServiceRegistry>? log = null) => new(
        new TestAppPaths(_directory),
        _services.GetRequiredService<IJsonFileStore>(),
        _installed,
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

        // Both lines: they are read separately, and either may be written down first. The limit is only
        // for a command that never speaks, because a busy computer can take many seconds over three lines.
        var waited = Stopwatch.StartNew();

        while (!(await Says(log, "hello my friend from me") && await Says(log, "oh")) && waited.Elapsed < TimeSpan.FromMinutes(1))
        {
            await Task.Delay(100);
        }

        Assert.True(await Says(log, "hello my friend from me"), await Read(log));
        Assert.True(await Says(log, "oh"), await Read(log));

        // A batch file would ask whether it may end, and wait until the host ends it by force. The host
        // writes down which of the two it was, which a clock here could only guess on a busy computer.
        var stopped = await Registry().StopAsync(_name);
        Assert.True(stopped.IsSuccess, Describe(stopped));
        Assert.Contains("ended on request", await Read(log), StringComparison.Ordinal);
    }

    /// <summary>
    /// Starts a tool that ends at once. The host looks for a quarter of a second, and on a busy computer the tool
    /// may need longer just to begin. It is started again then: never seen ending in time would still fail.
    /// </summary>
    private async Task<OperationResult> StartOneThatEndsAsync()
    {
        var started = await Registry().StartAsync(_name);

        for (var attempt = 1; attempt < 10 && started.IsSuccess; attempt++)
        {
            for (var waited = 0; waited < 300 && Registry().Query(_name).State != ServiceRunState.Stopped; waited++)
            {
                await Task.Delay(100);
            }

            started = await Registry().StartAsync(_name);
        }

        return started;
    }

    private static async Task<bool> Says(string log, string line) =>
        (await Read(log)).Split('\n').Any(said => said.TrimEnd() == line);

    private static async Task<string> Read(string log)
    {
        using var reader = new StreamReader(new FileStream(log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
        return await reader.ReadToEndAsync();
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
