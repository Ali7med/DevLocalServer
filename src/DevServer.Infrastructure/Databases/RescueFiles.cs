using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using DevServer.Core.Abstractions;
using DevServer.Core.Results;
using DevServer.Infrastructure.Packages.Steps;
using DevServer.Infrastructure.Sharing;
using Microsoft.Extensions.Logging;

namespace DevServer.Infrastructure.Databases;

/// <inheritdoc />
internal sealed partial class RescueFiles(ILogger<RescueFiles> log) : IRescueFiles
{
    /// <summary>A server with much in it reads its log first.</summary>
    private static readonly TimeSpan LongestStart = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan LongestRun = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(200);

    private static readonly EnumerationOptions Everything = new() { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint };

    public bool Exists(string folder) => Directory.Exists(folder);

    public long SizeOf(string folder) => new DirectoryInfo(folder).EnumerateFiles("*", Everything).Sum(file => file.Length);

    public long RoomFor(string folder) => new DriveInfo(Path.GetPathRoot(Path.GetFullPath(folder))!).AvailableFreeSpace;

    public Task CopyAsync(string from, string to, CancellationToken cancellationToken) => Task.Run(
        () =>
        {
            Delete(to);
            Directory.CreateDirectory(to);

            foreach (var folder in Directory.EnumerateDirectories(from, "*", Everything))
            {
                Directory.CreateDirectory(Path.Combine(to, Path.GetRelativePath(from, folder)));
            }

            foreach (var file in Directory.EnumerateFiles(from, "*", Everything))
            {
                cancellationToken.ThrowIfCancellationRequested();
                File.Copy(file, Path.Combine(to, Path.GetRelativePath(from, file)));
            }
        },
        cancellationToken);

    public void Move(string from, string to) => Directory.Move(from, to);

    public void Delete(string folder)
    {
        // A server that has just ended can hold a file for a moment longer.
        for (var attempt = 0; Directory.Exists(folder); attempt++)
        {
            try
            {
                Directory.Delete(folder, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && attempt < 25)
            {
                Thread.Sleep(Pause);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                log.LogWarning(ex, "{Folder} could not be removed", folder);
                return;
            }
        }
    }

    public IReadOnlyDictionary<string, string> DatabasesIn(string data, IReadOnlyList<string> own) => new DirectoryInfo(data).EnumerateDirectories()
        .Where(folder => folder.Name[0] != '#' && !own.Contains(folder.Name, StringComparer.OrdinalIgnoreCase) && folder.EnumerateFiles().Any())
        .ToDictionary(folder => NameOf(folder.Name), folder => folder.Name, StringComparer.OrdinalIgnoreCase);

    /// <summary>What is no letter, digit or underscore stands in the name of a file by its number: <c>my@002dshop</c>.</summary>
    internal static string NameOf(string file) => Encoded().Replace(
        file, match => ((char)int.Parse(match.Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture)).ToString());

    public void Exchange(string data, IReadOnlyList<string> remove, IReadOnlyList<string> take, string from)
    {
        foreach (var pattern in remove.Concat(take))
        {
            foreach (var entry in Directory.EnumerateFileSystemEntries(data, pattern).ToArray())
            {
                if (Directory.Exists(entry))
                {
                    Directory.Delete(entry, recursive: true);
                }
                else
                {
                    File.Delete(entry);
                }
            }
        }

        foreach (var entry in take.SelectMany(pattern => Directory.EnumerateFileSystemEntries(from, pattern)))
        {
            var target = Path.Combine(data, Path.GetFileName(entry));

            if (Directory.Exists(entry))
            {
                Directory.CreateDirectory(target);
                CopyFiles(entry, target);
            }
            else
            {
                File.Copy(entry, target);
            }
        }
    }

    public IReadOnlyList<string> TablesIn(string folder, string ending) =>
        [.. Directory.EnumerateFiles(folder, "*" + ending).Select(file => NameOf(Path.GetFileName(file)[..^ending.Length])).Order(StringComparer.OrdinalIgnoreCase)];

    public void CopyFiles(string from, string to)
    {
        foreach (var file in Directory.EnumerateFiles(from))
        {
            File.Copy(file, Path.Combine(to, Path.GetFileName(file)), overwrite: true);
        }
    }

    public async Task<OperationResult> RunAsync(DatabaseCommand command, CancellationToken cancellationToken)
    {
        var program = Path.GetFileNameWithoutExtension(command.Executable);
        var ran = await ProcessRunner.RunAsync(command.Executable, command.Arguments, Path.GetDirectoryName(command.Executable), LongestRun, cancellationToken)
            .ConfigureAwait(false);

        return ran switch
        {
            { Completion: ProcessCompletion.Exited, ExitCode: 0 } => OperationResult.Success(),
            { Completion: ProcessCompletion.Cancelled } => OperationResult.Cancelled(),
            { Completion: ProcessCompletion.DidNotStart } => OperationResult.Failure(Problem.Error(ProblemCodes.DatabaseProgramMissing, program, ran.StartFailure)),
            _ => OperationResult.Failure(Problem.Error(ProblemCodes.DatabaseCommandFailed, program, ran.Output)),
        };
    }

    public async Task<IRescueServer?> StartAsync(
        DatabaseCommand command, IReadOnlyDictionary<string, string> environment, int port, CancellationToken cancellationToken)
    {
        var start = new ProcessStartInfo(command.Executable)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = Path.GetDirectoryName(command.Executable),
        };

        foreach (var argument in command.Arguments)
        {
            start.ArgumentList.Add(argument);
        }

        foreach (var (name, value) in environment)
        {
            start.Environment[name] = value;
        }

        var process = new Process { StartInfo = start };

        ChildLifetime lifetime;

        try
        {
            lifetime = ChildLifetime.Start(process);
        }
        catch (Win32Exception ex)
        {
            log.LogError(ex, "{Program} could not be started", command.Executable);
            process.Dispose();
            return null;
        }

        // Read, or it would stop when nobody does. What it says about damaged files is long, and known.
        process.OutputDataReceived += (_, _) => { };
        process.ErrorDataReceived += (_, _) => { };
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        var server = new Server(process, lifetime);

        try
        {
            for (var clock = Stopwatch.StartNew(); clock.Elapsed < LongestStart && server.IsRunning; await Task.Delay(Pause, cancellationToken).ConfigureAwait(false))
            {
                if (await AnswersAsync(port, cancellationToken).ConfigureAwait(false))
                {
                    return server;
                }
            }
        }
        catch (OperationCanceledException)
        {
            await server.DisposeAsync().ConfigureAwait(false);
            throw;
        }

        await server.DisposeAsync().ConfigureAwait(false);
        return null;
    }

    private static async Task<bool> AnswersAsync(int port, CancellationToken cancellationToken)
    {
        using var client = new TcpClient();

        try
        {
            await client.ConnectAsync("127.0.0.1", port, cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (SocketException)
        {
            return false;
        }
    }

    [GeneratedRegex("@([0-9a-f]{4})", RegexOptions.IgnoreCase)]
    private static partial Regex Encoded();

    private sealed class Server(Process process, ChildLifetime lifetime) : IRescueServer
    {
        public bool IsRunning => !process.HasExited;

        public async ValueTask DisposeAsync()
        {
            try
            {
                if (!process.HasExited)
                {
                    // It works on a copy that is thrown away, so nothing is lost by not waiting for it.
                    process.Kill(entireProcessTree: true);
                }

                await process.WaitForExitAsync().ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
            {
                // Already gone.
            }

            lifetime.Dispose();
            process.Dispose();
        }
    }
}
