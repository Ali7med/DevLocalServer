using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Results;
using DevServer.Infrastructure.Logging;
using DevServer.Infrastructure.Paths;
using Microsoft.Extensions.Logging;

namespace DevServer.Infrastructure.Discovery;

/// <summary>
/// Runs services as ordinary programs of the signed-in user (CR-49). Nothing here elevates.
/// </summary>
/// <remarks>
/// <para>
/// A registration is one file under <c>{DataDirectory}\services</c>. Running is a named event
/// held by <c>DevServer.ServiceHost</c> for as long as the tool is up: Windows removes it when
/// that process ends for any reason, so it cannot go stale the way a stored process id can.
/// Setting it asks the host to stop. Both work from a later run of the application, because
/// services deliberately outlive the window that started them.
/// </para>
/// <para>
/// The event name includes the data directory, so two installations on one machine do not
/// answer for each other's services.
/// </para>
/// </remarks>
public sealed class UserServiceRegistry : IServiceRegistry
{
    /// <summary>Longer than the host's own stop bound, so its hard stop is seen rather than raced.</summary>
    private static readonly TimeSpan SettleBound = TimeSpan.FromSeconds(30);

    private static readonly TimeSpan SettleInterval = TimeSpan.FromMilliseconds(100);

    private readonly IJsonFileStore _files;
    private readonly ILogger<UserServiceRegistry> _log;
    private readonly string _directory;
    private readonly IAppPaths _paths;
    private readonly string _host;

    /// <summary>Creates the registry over the application's own directories.</summary>
    /// <param name="paths">Where registrations and service logs are kept.</param>
    /// <param name="files">Writes a registration atomically and reads it back.</param>
    /// <param name="log">Records what was started and what would not.</param>
    /// <param name="serviceHost">The host image, or null for the one shipped beside the application.</param>
    public UserServiceRegistry(
        IAppPaths paths,
        IJsonFileStore files,
        ILogger<UserServiceRegistry> log,
        string? serviceHost = null)
    {
        ArgumentNullException.ThrowIfNull(paths);

        _files = files;
        _log = log;
        _directory = Path.Combine(paths.DataDirectory, "services");
        _paths = paths;
        _host = serviceHost ?? Path.Combine(InstallationFolder.Path, ElevatedServiceRegistry.ServiceHostName);
    }

    /// <inheritdoc />
    public ServiceRegistryEntry Query(ServiceName name)
    {
        if (!File.Exists(FileOf(name)))
        {
            return ServiceRegistryEntry.Absent;
        }

        return new ServiceRegistryEntry
        {
            IsRegistered = true,
            State = IsRunning(name) ? ServiceRunState.Running : ServiceRunState.Stopped,

            // Nothing starts one of these but a person or a Project, whatever was declared.
            StartType = ServiceStartType.Manual,
        };
    }

    /// <inheritdoc />
    public async Task<OperationResult> RegisterAsync(
        ServiceRegistration registration,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(registration);

        if (!File.Exists(_host))
        {
            return OperationResult.Failure(Problem.Error(ProblemCodes.ServiceHostMissing, _host));
        }

        return await _files.WriteAsync(
            FileOf(registration.Name),
            new Definition
            {
                Executable = registration.Executable,
                WorkingDirectory = registration.WorkingDirectory,
                Arguments = [.. registration.Arguments],
                Environment = new Dictionary<string, string>(registration.Environment, StringComparer.Ordinal),
                IsCommand = registration.IsCommand,
                SearchFirst = [.. registration.SearchFirst],
            },
            cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public Task<OperationResult> DeregisterAsync(
        ServiceName name,
        string installRoot,
        CancellationToken cancellationToken = default)
    {
        // The caller stops a service before it takes the entry away. Deleting the entry of a
        // running one would leave a program holding its files with nothing left to stop it by.
        if (IsRunning(name))
        {
            return Task.FromResult(OperationResult.Failure(
                Problem.Error(ProblemCodes.ServiceDeregistrationFailed, name.Value, "It is still running.")));
        }

        try
        {
            File.Delete(FileOf(name));
            return Task.FromResult(OperationResult.Success());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Task.FromResult(OperationResult.Failure(
                Problem.Error(ProblemCodes.ServiceDeregistrationFailed, name.Value, ex.Message)));
        }
    }

    /// <inheritdoc />
    public async Task<OperationResult> StartAsync(ServiceName name, CancellationToken cancellationToken = default)
    {
        if (IsRunning(name))
        {
            return OperationResult.Success();
        }

        var read = await _files.ReadAsync<Definition>(FileOf(name), cancellationToken).ConfigureAwait(false);

        if (read.Value is not { } definition)
        {
            return OperationResult.Failure(
                [.. read.Problems, Problem.Error(ProblemCodes.ServiceStartFailed, name.Value)]);
        }

        var log = LogFiles.ServiceLog(_paths, name);

        try
        {
            using var host = Process.Start(StartInfo(name, definition, log));

            if (host is null)
            {
                return Failed(name, null);
            }

            for (var waited = TimeSpan.Zero; waited < SettleBound; waited += SettleInterval)
            {
                if (IsRunning(name))
                {
                    _log.LogInformation("Started {Service} as process {ProcessId}", name.Value, host.Id);
                    return OperationResult.Success();
                }

                if (host.HasExited)
                {
                    return Failed(name, LastLine(log));
                }

                // Not cancelled part-way: the program is already launched, and abandoning the
                // wait would leave it starting with nobody told whether it did.
                await Task.Delay(SettleInterval, CancellationToken.None).ConfigureAwait(false);
            }

            return Failed(name, LastLine(log));
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            return Failed(name, ex.Message);
        }
    }

    /// <inheritdoc />
    public Task<OperationResult> StopAsync(ServiceName name, CancellationToken cancellationToken = default) =>
        StopAsync(name.Value, cancellationToken);

    /// <summary>Stops everything this registry can start. Used before DevServer is replaced or removed.</summary>
    /// <remarks>
    /// Running services hold the service host's files open, so an update or an uninstallation
    /// would otherwise fail on them, or kill a database to get past them.
    /// </remarks>
    public async Task<OperationResult> StopAllAsync(CancellationToken cancellationToken = default)
    {
        if (!Directory.Exists(_directory))
        {
            return OperationResult.Success();
        }

        var stopped = await Task.WhenAll(Directory
            .EnumerateFiles(_directory, "*.json")
            .Select(file => StopAsync(Path.GetFileNameWithoutExtension(file), cancellationToken))).ConfigureAwait(false);

        var problems = stopped.SelectMany(result => result.Problems).ToArray();

        return problems.Length == 0 ? OperationResult.Success() : OperationResult.Failure(problems);
    }

    private async Task<OperationResult> StopAsync(string name, CancellationToken cancellationToken)
    {
        // Opened, set and closed at once. A handle kept here would keep the event alive after
        // the host had gone, and this would then wait for something it was itself preventing.
        if (EventWaitHandle.TryOpenExisting(EventOf(name), out var stop))
        {
            using (stop)
            {
                stop.Set();
            }
        }

        for (var waited = TimeSpan.Zero; waited < SettleBound; waited += SettleInterval)
        {
            if (!IsRunning(name))
            {
                return OperationResult.Success();
            }

            await Task.Delay(SettleInterval, cancellationToken).ConfigureAwait(false);
        }

        return OperationResult.Failure(Problem.Error(ProblemCodes.ServiceStopFailed, name));
    }

    private ProcessStartInfo StartInfo(ServiceName name, Definition definition, string log)
    {
        var start = new ProcessStartInfo
        {
            FileName = _host,
            WorkingDirectory = definition.WorkingDirectory,
            UseShellExecute = false,

            // A console of its own that nobody sees. The tool shares it with the host, which
            // is what lets the host ask it to stop instead of killing it.
            CreateNoWindow = true,
        };

        // A command goes through the command prompt, as in a terminal: npm and composer are batch files.
        var program = definition.IsCommand ? Path.Combine(Environment.SystemDirectory, "cmd.exe") : definition.Executable;
        var arguments = definition.IsCommand ? ["/D", "/S", "/C", $"\"{definition.Executable}\""] : definition.Arguments;

        if (definition.IsCommand)
        {
            // Now and not when it was written down: what the user has may have changed since.
            start.Environment["PATH"] = string.Join(
                Path.PathSeparator, definition.SearchFirst.Append(Environment.GetEnvironmentVariable("PATH")));
        }

        foreach (var argument in new[]
        {
            "--child", program,
            "--working-directory", definition.WorkingDirectory,
            "--stop-event", EventOf(name.Value),
            "--log", log,
        })
        {
            start.ArgumentList.Add(argument);
        }

        if (definition.IsCommand)
        {
            start.ArgumentList.Add("--command");
        }

        foreach (var (variable, value) in definition.Environment)
        {
            start.ArgumentList.Add("--environment");
            start.ArgumentList.Add($"{variable}={value}");
        }

        start.ArgumentList.Add("--");

        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        return start;
    }

    private OperationResult Failed(ServiceName name, string? reason)
    {
        _log.LogWarning("{Service} did not start: {Reason}", name.Value, reason);
        return OperationResult.Failure(Problem.Error(ProblemCodes.ServiceStartFailed, name.Value, reason));
    }

    private bool IsRunning(ServiceName name) => IsRunning(name.Value);

    private bool IsRunning(string name)
    {
        if (!EventWaitHandle.TryOpenExisting(EventOf(name), out var held))
        {
            return false;
        }

        held.Dispose();
        return true;
    }

    private string FileOf(ServiceName name) => Path.Combine(_directory, name.Value + ".json");

    private string EventOf(string name)
    {
        var directory = SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(_directory).ToUpperInvariant()));

        return $@"Local\{name}_{Convert.ToHexString(directory, 0, 8)}";
    }

    /// <summary>
    /// The host's last error, which is where it puts the tool's own error output, or its last
    /// line when it recorded none. A host whose tool died goes on to say it is shutting down.
    /// </summary>
    private static string? LastLine(string path)
    {
        try
        {
            // Shared for writing as well: the host still has this open when it is only slow to
            // start, and for a moment after Windows has reported that it ended.
            using var reader = new StreamReader(
                new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));

            var lines = reader.ReadToEnd().Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);

            return lines.LastOrDefault(line => line.Contains(" [Error] ", StringComparison.Ordinal))
                ?? lines.LastOrDefault();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>What is needed to start a service again, as it is kept on disk.</summary>
    private sealed record Definition
    {
        public required string Executable { get; init; }

        public required string WorkingDirectory { get; init; }

        public required IReadOnlyList<string> Arguments { get; init; }

        public required IReadOnlyDictionary<string, string> Environment { get; init; }

        public bool IsCommand { get; init; }

        public IReadOnlyList<string> SearchFirst { get; init; } = [];
    }
}
