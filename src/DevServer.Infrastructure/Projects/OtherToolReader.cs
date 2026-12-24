using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using DevServer.Core.Abstractions;
using DevServer.Core.Capabilities;
using DevServer.Core.Results;
using Microsoft.Extensions.Logging;

namespace DevServer.Infrastructure.Projects;

/// <summary>Finds another tool on this computer and reads its databases from a copy (CR-67).</summary>
internal sealed partial class OtherToolReader : IOtherToolReader
{
    private const string WorkFolder = "import";

    /// <summary>What the copy needs beside its own size, for the server's temporary files and the dumps.</summary>
    private const long Spare = 512L * 1024 * 1024;

    private readonly IAppPaths _paths;
    private readonly IDatabaseCommands _commands;
    private readonly ILogger<OtherToolReader> _log;

    public OtherToolReader(IAppPaths paths, IDatabaseCommands commands, ILogger<OtherToolReader> log)
    {
        _paths = paths;
        _commands = commands;
        _log = log;
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<FoundTool>> FindAsync(IReadOnlyList<OtherTool> tools, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(tools);

        return Task.Run<IReadOnlyList<FoundTool>>(() =>
        {
            var drives = DriveInfo.GetDrives().Where(drive => drive is { DriveType: DriveType.Fixed, IsReady: true }).ToList();

            return
            [
                .. tools.SelectMany(tool => tool.Places
                    .SelectMany(place => drives.Select(drive => Path.Combine(drive.Name, place)))
                    .Select(folder => Look(folder, tool)).OfType<FoundTool>()),
            ];
        }, cancellationToken);
    }

    /// <inheritdoc />
    public Task<FoundTool?> LookAsync(string folder, IReadOnlyList<OtherTool> tools, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(tools);

        return Task.Run(() => tools.Select(tool => Look(folder, tool)).FirstOrDefault(found => found is not null), cancellationToken);
    }

    private FoundTool? Look(string folder, OtherTool tool)
    {
        try
        {
            if (!tool.Marks.All(mark => Path.Exists(Path.Combine(folder, mark))))
            {
                return null;
            }

            var root = Path.GetFullPath(folder);
            var sites = Path.Combine(root, tool.Sites);

            return new FoundTool
            {
                Name = tool.Name,
                Folder = root,
                Sites = Directory.Exists(sites)
                    ? [.. new DirectoryInfo(sites).EnumerateDirectories()
                        .Where(site => (site.Attributes & (FileAttributes.Hidden | FileAttributes.System)) == 0 &&
                            !site.Name.StartsWith('.') && !tool.Skip.Contains(site.Name, StringComparer.OrdinalIgnoreCase))
                        .Select(site => site.FullName).Order(StringComparer.OrdinalIgnoreCase)]
                    : [],
                Databases = [.. tool.Databases.SelectMany(databases => ServersOf(root, databases)).DistinctBy(found => found.Data, StringComparer.OrdinalIgnoreCase)],
            };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            _log.LogWarning(ex, "{Folder} could not be examined", folder);
            return null;
        }
    }

    private static IEnumerable<FoundDatabases> ServersOf(string root, OtherToolDatabases declared)
    {
        foreach (var programs in Matching(root, declared.Programs))
        {
            var settings = Path.GetFullPath(declared.Settings, programs);
            var text = File.Exists(settings) ? File.ReadAllText(settings) : string.Empty;

            // Inside the folder first: a copy that was moved still names the place it came from.
            var data = declared.Data is { } usual && Directory.Exists(Path.Combine(root, usual))
                ? Path.GetFullPath(Path.Combine(root, usual))
                : SettingOf(text, "datadir") is { } written ? Path.GetFullPath(written, root) : null;

            if (data is null || !Directory.Exists(data) ||
                Program(programs, declared.Server) is not { } server ||
                Program(programs, declared.Dump) is not { } dump ||
                Program(programs, declared.Client) is not { } client)
            {
                continue;
            }

            yield return new FoundDatabases
            {
                Server = server,
                Dump = dump,
                Client = client,
                Data = data,
                LowerCaseNames = SettingOf(text, "lower_case_table_names"),
                Names = [.. Directory.EnumerateDirectories(data)
                    .Select(folder => NameOf(Path.GetFileName(folder)))
                    .Where(name => !name.StartsWith('#') && !declared.Own.Contains(name, StringComparer.OrdinalIgnoreCase))
                    .Order(StringComparer.OrdinalIgnoreCase)],
                Into = declared.Into,
                Describe = declared.Describe,
                Events = declared.Events,
            };
        }
    }

    private static string? Program(string folder, IReadOnlyList<string> names) =>
        names.Select(name => Path.Combine(folder, name)).FirstOrDefault(File.Exists);

    /// <summary>The folders a path stands for, where one part of it may be a <c>*</c>.</summary>
    private static IEnumerable<string> Matching(string root, string path)
    {
        IEnumerable<string> folders = [root];

        foreach (var part in path.Split('/'))
        {
            folders = part == "*"
                ? folders.Where(Directory.Exists).SelectMany(Directory.EnumerateDirectories)
                : folders.Select(folder => Path.Combine(folder, part));
        }

        return folders.Where(Directory.Exists);
    }

    private static string? SettingOf(string text, string name)
    {
        var found = Regex.Match(
            text, $@"^[ \t]*{Regex.Escape(name).Replace("_", "[_-]", StringComparison.Ordinal)}[ \t]*=[ \t]*""?(?<value>[^""\r\n#]+?)""?[ \t]*(#.*)?\r?$",
            RegexOptions.Multiline | RegexOptions.IgnoreCase);

        return found.Success ? found.Groups["value"].Value : null;
    }

    /// <summary>A server writes any other sign in a folder's name as <c>@</c> and its number.</summary>
    private static string NameOf(string folder) => EncodedSign().Replace(
        folder, match => ((char)ushort.Parse(match.Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture)).ToString());

    /// <inheritdoc />
    public async Task<OperationResult<IOtherToolServer>> OpenAsync(FoundDatabases databases, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(databases);

        var work = Path.Combine(_paths.DataDirectory, WorkFolder);
        ClearOld(work);
        var folder = Path.Combine(work, Guid.NewGuid().ToString("N"));

        try
        {
            if (IsOpen(databases))
            {
                return OperationResult<IOtherToolServer>.Failure(Problem.Error(ProblemCodes.ImportToolRunning, detail: databases.Server));
            }

            var copy = Path.Combine(folder, "data");
            var incomplete = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var enough = await Task.Run(() => Copy(databases, copy, incomplete, cancellationToken), cancellationToken).ConfigureAwait(false);

            if (!enough)
            {
                Remove(folder);
                return OperationResult<IOtherToolServer>.Failure(Problem.Error(ProblemCodes.ImportNoSpace, detail: folder));
            }

            var server = new Server(databases, folder, copy, incomplete, _commands, _log);
            var ready = await server.StartAsync(cancellationToken).ConfigureAwait(false);

            if (ready.IsSuccess)
            {
                return OperationResult<IOtherToolServer>.Success(server);
            }

            await server.DisposeAsync().ConfigureAwait(false);

            return ready.IsCancelled
                ? OperationResult<IOtherToolServer>.Cancelled()
                : OperationResult<IOtherToolServer>.Failure([.. ready.Problems]);
        }
        catch (OperationCanceledException)
        {
            Remove(folder);
            return OperationResult<IOtherToolServer>.Cancelled();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.LogError(ex, "The databases in {Data} could not be copied", databases.Data);
            Remove(folder);
            return OperationResult<IOtherToolServer>.Failure(Problem.Error(ProblemCodes.ImportNotReadable, detail: ex.Message));
        }
    }

    /// <summary>
    /// Whether the other tool's server has its files open. Copied while it writes, they would not
    /// belong together.
    /// </summary>
    private static bool IsOpen(FoundDatabases databases)
    {
        foreach (var file in Directory.EnumerateFiles(databases.Data, "ib*").Concat(Directory.EnumerateFiles(databases.Data, "*.ibd")))
        {
            try
            {
                // Allowed only while nobody may write to it.
                using var opened = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
            }
            catch (IOException)
            {
                return true;
            }
        }

        return false;
    }

    /// <param name="incomplete">
    /// Told of each database with a part that is not in the copy, and which part. The others can still
    /// be brought over; read from the copy, this one would look empty.
    /// </param>
    /// <returns>False when the drive has no room for it.</returns>
    private static bool Copy(FoundDatabases databases, string target, Dictionary<string, string> incomplete, CancellationToken cancellationToken)
    {
        var source = databases.Data;
        var files = FolderWalk.Read(new DirectoryInfo(source), Missing, Missing)
            .OfType<FileInfo>()
            .Where(file => !IsLeftOut().IsMatch(file.Name))
            .ToList();

        void Missing(FileSystemInfo entry)
        {
            if (entry is FileInfo && IsLeftOut().IsMatch(entry.Name))
            {
                return;
            }

            var name = NameOf(Path.GetRelativePath(source, entry.FullName).Split(Path.DirectorySeparatorChar)[0]);

            // What belongs to the server itself is needed for all of them.
            if (!databases.Names.Contains(name, StringComparer.OrdinalIgnoreCase))
            {
                throw new UnauthorizedAccessException($"{entry.FullName} cannot be read, or is a link.");
            }

            incomplete.TryAdd(name, entry.FullName);
        }

        if (new DriveInfo(Path.GetPathRoot(target)!).AvailableFreeSpace < files.Sum(file => file.Length) + Spare)
        {
            return false;
        }

        Directory.CreateDirectory(target);

        // An empty database is only a folder.
        foreach (var folder in Directory.EnumerateDirectories(source))
        {
            Directory.CreateDirectory(Path.Combine(target, Path.GetFileName(folder)));
        }

        foreach (var file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var place = Path.Combine(target, Path.GetRelativePath(source, file.FullName));
            Directory.CreateDirectory(Path.GetDirectoryName(place)!);
            file.CopyTo(place).IsReadOnly = false;
        }

        return true;
    }

    /// <summary>What an application that was ended in the middle left. One that is still open stays.</summary>
    private void ClearOld(string work)
    {
        if (Directory.Exists(work))
        {
            foreach (var old in Directory.EnumerateDirectories(work))
            {
                Remove(old);
            }
        }
    }

    private void Remove(string folder) => Remove(folder, _log);

    private static void Remove(string folder, ILogger log)
    {
        try
        {
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.LogWarning(ex, "{Folder} could not be deleted", folder);
        }
    }

    /// <summary>The other tool's own server, on the copy.</summary>
    /// <remarks>
    /// It asks for no password, because the user's may be lost and the files are the user's anyway.
    /// So it listens on no network, only on a pipe whose name nobody else knows.
    /// </remarks>
    private sealed class Server(
        FoundDatabases databases,
        string folder,
        string data,
        IReadOnlyDictionary<string, string> incomplete,
        IDatabaseCommands commands,
        ILogger log) : IOtherToolServer
    {
        private static readonly TimeSpan StartLimit = TimeSpan.FromMinutes(3);

        /// <summary>What every version of these servers writes once it can be spoken to.</summary>
        private const string Ready = "ready for connections";

        /// <summary>For one that would word it differently.</summary>
        private static readonly TimeSpan WordLimit = TimeSpan.FromMinutes(1);

        private readonly string _pipe = $"devserver-{Guid.NewGuid():N}";
        private readonly StringBuilder _said = new();
        private readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private Process? _process;

        /// <inheritdoc />
        public string Folder => folder;

        public async Task<OperationResult> StartAsync(CancellationToken cancellationToken)
        {
            var start = new ProcessStartInfo(databases.Server)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                WorkingDirectory = folder,
            };

            // Its own settings file is not read: that one names the original's folders.
            foreach (var argument in (IEnumerable<string>)
            [
                "--no-defaults", $"--datadir={data}", $"--tmpdir={folder}", "--skip-networking", "--named-pipe=ON", $"--socket={_pipe}",
                "--skip-grant-tables", "--loose-mysqlx=OFF", "--loose-skip-log-bin", "--console",
                .. databases.LowerCaseNames is { } names ? [$"--lower-case-table-names={names}"] : Array.Empty<string>(),
            ])
            {
                start.ArgumentList.Add(argument);
            }

            _process = new Process { StartInfo = start };
            _process.OutputDataReceived += Hear;
            _process.ErrorDataReceived += Hear;

            try
            {
                _process.Start();
            }
            catch (Win32Exception ex)
            {
                _process = null;
                return OperationResult.Failure(Problem.Error(ProblemCodes.ImportNotReadable, detail: ex.Message));
            }

            _process.BeginOutputReadLine();
            _process.BeginErrorReadLine();

            var clock = Stopwatch.StartNew();
            var question = Request(databases.Client, "--execute=SELECT 1");

            while (!_process.HasExited && clock.Elapsed < StartLimit)
            {
                cancellationToken.ThrowIfCancellationRequested();

                // MariaDB 10.4, which XAMPP brings, ends when somebody connects while it is starting.
                if (!_ready.Task.IsCompleted && clock.Elapsed < WordLimit)
                {
                    await Task.WhenAny(_ready.Task, Task.Delay(500, cancellationToken)).ConfigureAwait(false);
                    continue;
                }

                if ((await commands.RunAsync(question, cancellationToken).ConfigureAwait(false)).IsSuccess)
                {
                    return OperationResult.Success();
                }

                await Task.Delay(500, cancellationToken).ConfigureAwait(false);
            }

            string said;

            lock (_said)
            {
                said = _said.ToString();
            }

            log.LogError("The copied databases could not be opened: {Said}", said);
            return OperationResult.Failure(Problem.Error(ProblemCodes.ImportNotReadable, detail: said));
        }

        /// <inheritdoc />
        public async Task<OperationResult> SaveAsync(string database, string file, CancellationToken cancellationToken = default)
        {
            if (!DatabaseName.IsUsable(database))
            {
                return OperationResult.Failure(Problem.Error(ProblemCodes.DatabaseNameUnusable, database));
            }

            if (incomplete.TryGetValue(database, out var missing))
            {
                log.LogError("The database {Database} is not brought over, because {Path} cannot be read or is a link", database, missing);
                return OperationResult.Failure(Problem.Error(ProblemCodes.ImportNotReadable, database, missing));
            }

            var made = databases.Describe is { } question
                ? (await AskAsync(question, database, cancellationToken).ConfigureAwait(false)).Value
                : null;

            return await commands.SaveAsync(
                Request(databases.Dump, "--single-transaction", "--routines", "--triggers", "--hex-blob",
                    "--default-character-set=utf8mb4", "--loose-set-gtid-purged=OFF", database),
                file, DatabaseOptions.Write(DatabaseOptions.Read(made)), cancellationToken).ConfigureAwait(false);
        }

        /// <inheritdoc />
        public async Task<IReadOnlyList<string>?> EventsAsync(string database, CancellationToken cancellationToken = default)
        {
            foreach (var question in DatabaseName.IsUsable(database) ? databases.Events : [])
            {
                // Which of them a server can answer without its accounts depends on its version.
                if ((await AskAsync(question, database, cancellationToken).ConfigureAwait(false)).Value is { } said)
                {
                    return said.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                }
            }

            return null;
        }

        private Task<OperationResult<string>> AskAsync(string question, string database, CancellationToken cancellationToken) =>
            commands.RunAsync(
                Request(databases.Client, "--batch", "--skip-column-names", "--default-character-set=utf8mb4",
                    $"--execute={question.Replace(DeclaredDatabaseServer.DatabasePlaceholder, database, StringComparison.Ordinal)}"),
                cancellationToken);

        private DatabaseCommandRequest Request(string program, params string[] arguments) => new(
            new DatabaseCommand(program, ["--no-defaults", "--protocol=pipe", $"--socket={_pipe}", "--user=root", .. arguments]),
            new Dictionary<string, string>());

        private void Hear(object sender, DataReceivedEventArgs received)
        {
            lock (_said)
            {
                if (received.Data is { Length: > 0 } line && _said.Length < 8192)
                {
                    _said.AppendLine(line);
                }
            }

            if (received.Data?.Contains(Ready, StringComparison.OrdinalIgnoreCase) == true)
            {
                _ready.TrySetResult();
            }
        }

        public async ValueTask DisposeAsync()
        {
            if (_process is { } process)
            {
                try
                {
                    // It holds a copy that is deleted next, so there is nothing to close properly.
                    if (!process.HasExited)
                    {
                        process.Kill(entireProcessTree: true);
                    }

                    await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(15)).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or TimeoutException)
                {
                    log.LogWarning(ex, "The server on the copied databases did not end");
                }

                process.Dispose();
            }

            await Task.Run(() => Remove(folder, log)).ConfigureAwait(false);
        }
    }

    [GeneratedRegex("@([0-9a-fA-F]{4})")]
    private static partial Regex EncodedSign();

    /// <summary>Logs, and what a server writes anew when it starts.</summary>
    [GeneratedRegex(@"(\.(err|pid|log)|^(binlog|mysql-bin|.*-bin|.*-relay-bin)\.(\d+|index)|^ibtmp\d*|\.ibt)$", RegexOptions.IgnoreCase)]
    private static partial Regex IsLeftOut();
}
