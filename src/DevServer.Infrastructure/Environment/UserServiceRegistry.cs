using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using DevServer.Core.Abstractions;
using DevServer.Core.Capabilities;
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
/// <para>
/// A stop that was asked for is written down beside the registration, until the next start. The
/// window and the program AI tools start each remember only what they did themselves, and the one
/// would report as crashed what the other had stopped.
/// </para>
/// </remarks>
public sealed class UserServiceRegistry : IServiceRegistry
{
    /// <summary>The one program every service is started by (CR-34), in a folder of its own beside the application.</summary>
    internal const string ServiceHostName = @"ServiceHost\DevServer.ServiceHost.exe";

    /// <summary>Longer than the host's own stop bound, so its hard stop is seen rather than raced.</summary>
    private static readonly TimeSpan SettleBound = TimeSpan.FromSeconds(30);

    private static readonly TimeSpan SettleInterval = TimeSpan.FromMilliseconds(100);

    private readonly IJsonFileStore _files;
    private readonly IInstalledPackageStore _installed;
    private readonly ILogger<UserServiceRegistry> _log;
    private readonly string _directory;
    private readonly IAppPaths _paths;
    private readonly string _host;

    /// <summary>
    /// One start, stop or removal of an entry at a time. A service is not there yet for some hundred
    /// milliseconds after it was launched, and a stop or a removal in that time found nothing to stop.
    /// </summary>
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _turns = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Creates the registry over the application's own directories.</summary>
    /// <param name="paths">Where registrations and service logs are kept.</param>
    /// <param name="files">Writes a registration atomically and reads it back.</param>
    /// <param name="installed">Where the other versions of a server are, so that it finds no files in them.</param>
    /// <param name="log">Records what was started and what would not.</param>
    /// <param name="serviceHost">The host image, or null for the one shipped beside the application.</param>
    public UserServiceRegistry(
        IAppPaths paths,
        IJsonFileStore files,
        IInstalledPackageStore installed,
        ILogger<UserServiceRegistry> log,
        string? serviceHost = null)
    {
        ArgumentNullException.ThrowIfNull(paths);

        _files = files;
        _installed = installed;
        _log = log;
        _directory = Path.Combine(paths.DataDirectory, "services");
        _paths = paths;
        _host = serviceHost ?? Path.Combine(InstallationFolder.Path, ServiceHostName);
    }

    /// <inheritdoc />
    public ServiceRegistryEntry Query(ServiceName name)
    {
        if (!File.Exists(FileOf(name)))
        {
            return ServiceRegistryEntry.Absent;
        }

        var isRunning = IsRunning(name);

        return new ServiceRegistryEntry
        {
            IsRegistered = true,
            State = isRunning ? ServiceRunState.Running : ServiceRunState.Stopped,
            WasAskedToStop = !isRunning && File.Exists(StoppedFileOf(name.Value)),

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

        var isNew = !File.Exists(FileOf(registration.Name));
        var written = await _files.WriteAsync(
            FileOf(registration.Name),
            new Definition
            {
                Executable = registration.Executable,
                WorkingDirectory = registration.WorkingDirectory,
                Arguments = [.. registration.Arguments],
                Environment = new Dictionary<string, string>(registration.Environment, StringComparer.Ordinal),
                IsCommand = registration.IsCommand,
                SearchFirst = [.. registration.SearchFirst],
                SearchNot = [.. registration.SearchNot],
            },
            cancellationToken).ConfigureAwait(false);

        // One of this name that ran before is gone, and this one has not run yet.
        if (written.IsSuccess && isNew)
        {
            Remember(registration.Name.Value);
        }

        return written;
    }

    /// <inheritdoc />
    public async Task<OperationResult> DeregisterAsync(
        ServiceName name,
        CancellationToken cancellationToken = default)
    {
        using var turn = await TurnAsync(name.Value).ConfigureAwait(false);

        // The caller stops a service before it takes the entry away. Deleting the entry of a
        // running one would leave a program holding its files with nothing left to stop it by.
        if (IsRunning(name))
        {
            return OperationResult.Failure(
                Problem.Error(ProblemCodes.ServiceDeregistrationFailed, name.Value, "It is still running."));
        }

        try
        {
            File.Delete(FileOf(name));
            Forget(name.Value);
            return OperationResult.Success();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return OperationResult.Failure(
                Problem.Error(ProblemCodes.ServiceDeregistrationFailed, name.Value, ex.Message));
        }
    }

    /// <inheritdoc />
    public async Task<OperationResult> StartAsync(ServiceName name, CancellationToken cancellationToken = default)
    {
        using var turn = await TurnAsync(name.Value).ConfigureAwait(false);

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

        Forget(name.Value);

        var log = LogFiles.ServiceLog(_paths, name);
        var path = definition.IsCommand
            ? SearchPath.Compose(definition.SearchFirst, Inherited(), definition.SearchNot)
            : SearchPath.Compose([], Inherited(), await OfOthersAsync(definition.Executable, cancellationToken).ConfigureAwait(false));

        try
        {
            using var host = Process.Start(StartInfo(name, definition, log, path));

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
        using var turn = await TurnAsync(name).ConfigureAwait(false);

        // Opened, set and closed at once. A handle kept here would keep the event alive after
        // the host had gone, and this would then wait for something it was itself preventing.
        if (EventWaitHandle.TryOpenExisting(EventOf(name), out var stop))
        {
            using (stop)
            {
                // First, so that nobody sees it gone and not why.
                Remember(name);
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

        // It still runs, and may yet end by itself.
        Forget(name);

        return OperationResult.Failure(Problem.Error(ProblemCodes.ServiceStopFailed, name));
    }

    /// <summary>
    /// Waits for what is being done with this service now. Not cancelled: a start ends by itself within
    /// <see cref="SettleBound"/>, and a stop that was given up here would not have been asked for at all.
    /// </summary>
    private async Task<IDisposable> TurnAsync(string name)
    {
        var turn = _turns.GetOrAdd(name, _ => new SemaphoreSlim(1));
        await turn.WaitAsync(CancellationToken.None).ConfigureAwait(false);

        // And for the other process: the window and the program AI tools start may do something with one service at
        // once, and two hosts of one name would both start its program.
        var everywhere = new Semaphore(1, 1, EventOf(name) + ".turn");
        var isMine = everywhere.WaitOne(TimeSpan.Zero);

        // Not for ever. A process that was killed in the middle never says that it is done.
        for (var waited = TimeSpan.Zero; !isMine && waited < SettleBound; waited += SettleInterval)
        {
            await Task.Delay(SettleInterval, CancellationToken.None).ConfigureAwait(false);
            isMine = everywhere.WaitOne(TimeSpan.Zero);
        }

        return new Turn(turn, everywhere, isMine);
    }

    private sealed class Turn(SemaphoreSlim held, Semaphore everywhere, bool isMine) : IDisposable
    {
        public void Dispose()
        {
            if (isMine)
            {
                everywhere.Release();
            }

            everywhere.Dispose();
            held.Release();
        }
    }

    private void Remember(string name) => Note(name, File.Create);

    private void Forget(string name) => Note(name, file =>
    {
        File.Delete(file);
        return null;
    });

    /// <summary>What it is for is a sentence on the screen, so a failure to write it stops nothing.</summary>
    private void Note(string name, Func<string, IDisposable?> write)
    {
        try
        {
            write(StoppedFileOf(name))?.Dispose();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.LogDebug(ex, "Whether {Service} was asked to stop could not be written down", name);
        }
    }

    /// <summary>Asked at each start and not written down: what the user has may have changed since.</summary>
    internal Func<string?> Inherited { get; init; } = () => Environment.GetEnvironmentVariable(SearchPath.Variable);

    /// <summary>
    /// Tells the folders on the user's search path that a server must not find files in: those of the
    /// other versions of its own package, and any that holds another copy of the same program.
    /// </summary>
    /// <remarks>
    /// Only their libraries have the names of the server's own. Every other tool stays, as in a project's
    /// commands: what a page runs by its bare name has to be found. The second kind is for a copy this
    /// application has no record of.
    /// </remarks>
    private async Task<Func<string, bool>> OfOthersAsync(string executable, CancellationToken cancellationToken)
    {
        var installed = await _installed.GetAllAsync(cancellationToken).ConfigureAwait(false);
        var package = installed.FirstOrDefault(record => SearchPath.IsIn(executable, record.InstallRoot))?.PackageId;
        var others = installed
            .Where(record => record.PackageId == package && !SearchPath.IsIn(executable, record.InstallRoot))
            .Select(record => record.InstallRoot)
            .ToArray();
        var own = Path.GetDirectoryName(executable) ?? string.Empty;
        var program = Path.GetFileName(executable);

        return folder => others.Any(root => SearchPath.IsIn(folder, root)) ||
            (!SearchPath.IsIn(folder, own) && File.Exists(Path.Combine(folder, program)));
    }

    private ProcessStartInfo StartInfo(ServiceName name, Definition definition, string log, string path)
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

        // The host passes it on. What a declaration sets itself is set after this, and counts.
        start.Environment[SearchPath.Variable] = path;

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

    private string StoppedFileOf(string name) => Path.Combine(_directory, name + ".stopped");

    private string EventOf(string name)
    {
        var directory = SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(_directory).ToUpperInvariant()));

        return $@"Local\{name}_{Convert.ToHexString(directory, 0, 8)}";
    }

    /// <summary>What the tool itself said was wrong, without what its host wrote around it.</summary>
    private static string? LastLine(string path)
    {
        try
        {
            // Shared for writing as well: the host still has this open when it is only slow to
            // start, and for a moment after Windows has reported that it ended.
            using var reader = new StreamReader(
                new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));

            var lines = reader.ReadToEnd().Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);

            return LastWords.Of(lines);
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

        public IReadOnlyList<string> SearchNot { get; init; } = [];
    }
}
