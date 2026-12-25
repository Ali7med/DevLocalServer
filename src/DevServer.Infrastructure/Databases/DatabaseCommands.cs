using System.ComponentModel;
using System.Diagnostics;
using System.IO.Compression;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using DevServer.Core.Abstractions;
using DevServer.Core.Results;
using DevServer.Infrastructure.Storage;
using Microsoft.Extensions.Logging;

namespace DevServer.Infrastructure.Databases;

/// <summary>Runs a database's own programs without a window, and moves their text to and from files.</summary>
/// <remarks>
/// What they write goes straight to the file. A database can be larger than this computer's memory,
/// and nothing here needs to read it.
/// </remarks>
internal sealed class DatabaseCommands : IDatabaseCommands
{
    private const int ErrorLimit = 4096;

    /// <summary>Enough for every line that is not for the program, however the file was packed.</summary>
    private const int StartLength = 8192;

    /// <summary>For a question or a single statement. Saving and loading take as long as they take.</summary>
    private static readonly TimeSpan AnswerLimit = TimeSpan.FromMinutes(1);

    private readonly ILogger<DatabaseCommands> _log;

    private readonly string _exchange;

    public DatabaseCommands(ILogger<DatabaseCommands> log, IAppPaths? paths = null)
    {
        _exchange = Path.Combine(paths?.DataDirectory ?? Path.GetTempPath(), "exchange");
        _log = log;
    }

    /// <inheritdoc />
    public async Task<OperationResult<string>> RunAsync(
        DatabaseCommandRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        using var limited = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limited.CancelAfter(AnswerLimit);

        using var written = new MemoryStream();
        var result = await ExecuteAsync(request, input: null, written, limited.Token, cancellationToken).ConfigureAwait(false);

        return result.IsSuccess ? OperationResult<string>.Success(Encoding.UTF8.GetString(written.ToArray()))
            : result.IsCancelled ? OperationResult<string>.Cancelled()
            : OperationResult<string>.Failure([.. result.Problems]);
    }

    /// <inheritdoc />
    public async Task<OperationResult> SaveAsync(
        DatabaseCommandRequest request,
        string file,
        string? note = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(file);

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);

            var result = OperationResult.Cancelled();

            await WholeFile.WriteAsync(file, async stored =>
            {
                var isPacked = file.EndsWith(".gz", StringComparison.OrdinalIgnoreCase);
                var written = isPacked ? new GZipStream(stored, CompressionLevel.Fastest, leaveOpen: true) : stored;

                try
                {
                    if (note is not null)
                    {
                        await written.WriteAsync(DatabaseFileNote.Bytes(note), cancellationToken).ConfigureAwait(false);
                    }

                    result = NamesFile(request)
                        ? await ByFileAsync(
                            request, file => ExecuteAsync(file, input: null, output: null, cancellationToken, cancellationToken),
                            after: path => CopyAsync(path, written, cancellationToken)).ConfigureAwait(false)
                        : await ExecuteAsync(request, input: null, written, cancellationToken, cancellationToken).ConfigureAwait(false);
                }
                finally
                {
                    if (isPacked)
                    {
                        await written.DisposeAsync().ConfigureAwait(false);
                    }
                }

                return result.IsSuccess;
            }).ConfigureAwait(false);

            return result;
        }
        catch (OperationCanceledException)
        {
            return OperationResult.Cancelled();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            _log.LogError(ex, "{File} could not be written", file);
            return OperationResult.Failure(Problem.Error(ProblemCodes.DatabaseFileUnwritable, detail: ex.Message));
        }
    }

    /// <inheritdoc />
    public async Task<string?> NoteAsync(string file, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(file);

        try
        {
            await using var stored = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
            await using Stream text = IsCompressed(stored) ? new GZipStream(stored, CompressionMode.Decompress) : stored;

            var start = new byte[StartLength];
            var count = await text.ReadAtLeastAsync(start, start.Length, throwOnEndOfStream: false, cancellationToken).ConfigureAwait(false);

            return DatabaseFileNote.Read(start.AsSpan(0, count));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or NotSupportedException)
        {
            // Reading the file into the server comes next, and says what is wrong with it.
            _log.LogWarning(ex, "The start of {File} could not be read", file);
            return null;
        }
    }

    /// <inheritdoc />
    public async Task<OperationResult> LoadAsync(
        DatabaseCommandRequest request,
        string file,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(file);

        try
        {
            await using var stored = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
            await using Stream text = IsCompressed(stored) ? new GZipStream(stored, CompressionMode.Decompress) : stored;

            return NamesFile(request)
                ? await ByFileAsync(
                    request, named => ExecuteAsync(named, input: null, output: null, cancellationToken, cancellationToken),
                    before: async path =>
                    {
                        await using var whole = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                        await text.CopyToAsync(whole, cancellationToken).ConfigureAwait(false);
                    }).ConfigureAwait(false)
                : await ExecuteAsync(request, text, output: null, cancellationToken, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return OperationResult.Cancelled();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or NotSupportedException)
        {
            _log.LogError(ex, "{File} could not be read", file);
            return OperationResult.Failure(Problem.Error(ProblemCodes.DatabaseFileUnreadable, detail: ex.Message));
        }
    }

    private static bool NamesFile(DatabaseCommandRequest request) =>
        request.Command.Arguments.Any(argument => argument.Contains(DeclaredDatabaseServer.FilePlaceholder, StringComparison.Ordinal));

    /// <summary>
    /// For a server that writes and reads the file itself. It runs as an account that cannot see the user's folders, so
    /// the file goes through one folder it is let into, which is gone again afterwards.
    /// </summary>
    private async Task<OperationResult> ByFileAsync(
        DatabaseCommandRequest request,
        Func<DatabaseCommandRequest, Task<OperationResult>> run,
        Func<string, Task>? before = null,
        Func<string, Task>? after = null)
    {
        var folder = Directory.CreateDirectory(Path.Combine(request.Exchange ?? _exchange, Guid.NewGuid().ToString("N")));

        try
        {
            if (request.Account is { } account)
            {
                var access = folder.GetAccessControl();
                access.AddAccessRule(new FileSystemAccessRule(
                    account.StartsWith("S-1-", StringComparison.Ordinal) ? new SecurityIdentifier(account) : new NTAccount(account), FileSystemRights.Modify,
                    InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
                folder.SetAccessControl(access);
            }

            var path = Path.Combine(folder.FullName, "database");

            if (before is not null)
            {
                await before(path).ConfigureAwait(false);
            }

            // It stands in a text of the server's language, where a quote is written twice.
            var written = path.Replace("'", "''", StringComparison.Ordinal);
            var result = await run(request with
            {
                Command = request.Command with
                {
                    Arguments = [.. request.Command.Arguments.Select(
                        argument => argument.Replace(DeclaredDatabaseServer.FilePlaceholder, written, StringComparison.Ordinal))],
                },
            }).ConfigureAwait(false);

            if (result.IsSuccess && after is not null)
            {
                await after(path).ConfigureAwait(false);
            }

            return result;
        }
        catch (Exception ex) when (ex is IdentityNotMappedException or PrivilegeNotHeldException)
        {
            _log.LogError(ex, "{Account} could not be let into {Folder}", request.Account, folder.FullName);
            return OperationResult.Failure(Problem.Error(ProblemCodes.DatabaseFileUnwritable, detail: ex.Message));
        }
        finally
        {
            try
            {
                folder.Delete(recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _log.LogWarning(ex, "{Folder} could not be removed", folder.FullName);
            }
        }
    }

    private static async Task CopyAsync(string path, Stream target, CancellationToken cancellationToken)
    {
        await using var whole = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        await whole.CopyToAsync(target, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<OperationResult<DatabaseFileContent>> InspectAsync(
        DatabaseFormat format,
        string file,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(format);
        ArgumentException.ThrowIfNullOrWhiteSpace(file);

        try
        {
            await using var stored = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
            await using Stream text = IsCompressed(stored) ? new GZipStream(stored, CompressionMode.Decompress) : stored;

            var start = new byte[format.Begins.Max(mark => mark.Length)];
            var count = await text.ReadAtLeastAsync(start, start.Length, throwOnEndOfStream: false, cancellationToken).ConfigureAwait(false);
            var begins = Encoding.Latin1.GetString(start, 0, count);

            if (MongoArchive.Begins(start.AsSpan(0, count)))
            {
                return OperationResult<DatabaseFileContent>.Success(new DatabaseFileContent(await MongoArchive.DatabasesInAsync(text, cancellationToken).ConfigureAwait(false), []));
            }

            return format.Begins.Any(mark => begins.StartsWith(mark, StringComparison.Ordinal))
                ? OperationResult<DatabaseFileContent>.Success(new DatabaseFileContent([], []))
                : OperationResult<DatabaseFileContent>.Failure(Problem.Error(ProblemCodes.DatabaseFileOtherKind, format.Extension, file));
        }
        catch (OperationCanceledException)
        {
            return OperationResult<DatabaseFileContent>.Cancelled();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or NotSupportedException)
        {
            _log.LogError(ex, "{File} could not be read", file);
            return OperationResult<DatabaseFileContent>.Failure(Problem.Error(ProblemCodes.DatabaseFileUnreadable, detail: ex.Message));
        }
    }

    /// <inheritdoc />
    public async Task<OperationResult<DatabaseFileContent>> InspectAsync(
        DeclaredDatabaseImport import,
        string file,
        IProgress<DatabaseFileProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(import);
        ArgumentException.ThrowIfNullOrWhiteSpace(file);

        var filter = new DatabaseTextFilter(import);

        // Not on the caller's thread: unpacking hundreds of megabytes is work.
        var read = await Task.Run(() => ReadAsync(filter, import, file, progress, (text, token) => PassAsync(text, token), cancellationToken), CancellationToken.None)
            .ConfigureAwait(false);

        return filter.Command is { } command ? Refused(ProblemCodes.DatabaseFileCommands, command)
            : filter.Beyond is { } beyond ? Refused(ProblemCodes.DatabaseFileBeyond, beyond)
            : read.IsCancelled ? OperationResult<DatabaseFileContent>.Cancelled()
            : !read.IsSuccess ? OperationResult<DatabaseFileContent>.Failure([.. read.Problems])
            : filter.IsOpen ? Refused(ProblemCodes.DatabaseFileCutShort)
            : filter.Count == 0 ? Refused(ProblemCodes.DatabaseFileEmpty)
            : OperationResult<DatabaseFileContent>.Success(new DatabaseFileContent(filter.Databases, filter.Tied, filter.LeftAccounts));

        OperationResult<DatabaseFileContent> Refused(string code, string? detail = null)
        {
            _log.LogWarning("{File} is not imported: {Code} {Detail}", file, code, detail);
            return OperationResult<DatabaseFileContent>.Failure(Problem.Error(code, detail: detail ?? file));
        }

        static async Task<OperationResult> PassAsync(Stream text, CancellationToken cancellationToken)
        {
            await text.CopyToAsync(Stream.Null, cancellationToken).ConfigureAwait(false);
            return OperationResult.Success();
        }
    }

    /// <inheritdoc />
    public Task<OperationResult> ImportAsync(
        DatabaseCommandRequest request,
        DeclaredDatabaseImport import,
        string file,
        IProgress<DatabaseFileProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(import);
        ArgumentException.ThrowIfNullOrWhiteSpace(file);

        return Task.Run(
            () => ReadAsync(
                new DatabaseTextFilter(import), import, file, progress,
                (text, token) => ExecuteAsync(request, text, output: null, token, token), cancellationToken),
            CancellationToken.None);
    }

    /// <summary>Opens a file from elsewhere for something that reads all of it.</summary>
    private async Task<OperationResult> ReadAsync(
        DatabaseTextFilter filter,
        DeclaredDatabaseImport import,
        string file,
        IProgress<DatabaseFileProgress>? progress,
        Func<Stream, CancellationToken, Task<OperationResult>> read,
        CancellationToken cancellationToken)
    {
        try
        {
            var opened = await DatabaseTextFile.OpenAsync(file, import, filter, progress, cancellationToken).ConfigureAwait(false);

            if (opened.Value is not { } text)
            {
                return OperationResult.Failure([.. opened.Problems]);
            }

            await using (text)
            {
                return await read(text, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            return OperationResult.Cancelled();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or NotSupportedException)
        {
            _log.LogError(ex, "{File} could not be read", file);
            return OperationResult.Failure(Problem.Error(ProblemCodes.DatabaseFileUnreadable, detail: ex.Message));
        }
    }

    /// <summary>The first two bytes of every gzip file. The name can say anything.</summary>
    private static bool IsCompressed(FileStream stored)
    {
        var compressed = stored.ReadByte() == 0x1F && stored.ReadByte() == 0x8B;
        stored.Position = 0;

        return compressed;
    }

    /// <param name="limit">Ends the program when it is signalled.</param>
    /// <param name="asked">Signalled only when the user stopped it, which is not a failure.</param>
    private async Task<OperationResult> ExecuteAsync(
        DatabaseCommandRequest request,
        Stream? input,
        Stream? output,
        CancellationToken limit,
        CancellationToken asked)
    {
        var program = Path.GetFileNameWithoutExtension(request.Command.Executable);
        var secret = request.Environment.GetValueOrDefault(DeclaredDatabaseServer.SecretSetting) ?? string.Empty;

        if (request.Command.Executable == MongoCommand.Name)
        {
            return await AskAsync(request, secret, output, limit, asked).ConfigureAwait(false);
        }

        await using var hidden = request.Command.Arguments.Any(argument => argument.Contains(DeclaredDatabaseServer.SecretPlaceholder, StringComparison.Ordinal))
            ? new SecretPipe(secret)
            : null;
        var start = new ProcessStartInfo(request.Command.Executable)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardErrorEncoding = Encoding.UTF8,
            WorkingDirectory = Path.GetDirectoryName(request.Command.Executable),
        };

        foreach (var argument in request.Command.Arguments)
        {
            start.ArgumentList.Add(hidden is null ? argument : argument.Replace(DeclaredDatabaseServer.SecretPlaceholder, hidden.Path, StringComparison.Ordinal));
        }

        foreach (var (name, value) in request.Environment.Where(setting => !setting.Key.StartsWith(DeclaredDatabaseServer.OwnMark)))
        {
            start.Environment[name] = value;
        }

        using var process = new Process { StartInfo = start };

        // Not on the caller's thread, which can be the window's: Windows may look through a program before it starts it.
        if (await Task.Run(() => Start(process), CancellationToken.None).ConfigureAwait(false) is { } reason)
        {
            return OperationResult.Failure(Problem.Error(ProblemCodes.DatabaseProgramMissing, program, reason));
        }

        try
        {
            var errors = ReadErrorsAsync(process.StandardError, limit);
            var reading = process.StandardOutput.BaseStream.CopyToAsync(output ?? Stream.Null, limit);

            await FeedAsync(process, input, limit).ConfigureAwait(false);
            await reading.ConfigureAwait(false);

            var said = await errors.ConfigureAwait(false);
            await process.WaitForExitAsync(limit).ConfigureAwait(false);

            if (process.ExitCode == 0)
            {
                return OperationResult.Success();
            }

            _log.LogError("{Program} ended with {Code}: {Error}", program, process.ExitCode, said);
            return OperationResult.Failure(Problem.Error(ProblemCodes.DatabaseCommandFailed, program, said));
        }
        catch (OperationCanceledException)
        {
            return asked.IsCancellationRequested
                ? OperationResult.Cancelled()
                : OperationResult.Failure(Problem.Error(ProblemCodes.DatabaseCommandFailed, program, "no answer"));
        }
        finally
        {
            Stop(process);
        }
    }

    /// <summary>The same for a server that comes without such a program.</summary>
    private async Task<OperationResult> AskAsync(
        DatabaseCommandRequest request, string secret, Stream? output, CancellationToken limit, CancellationToken asked)
    {
        const string Program = "MongoDB";

        try
        {
            var (answer, refusal) = await MongoCommand.AskAsync(request.Command.Arguments, secret, limit).ConfigureAwait(false);

            if (answer is null)
            {
                _log.LogError("{Program} refused: {Error}", Program, refusal);
                return OperationResult.Failure(Problem.Error(
                    refusal == MongoCommand.HungUp ? ProblemCodes.DatabaseServerHungUp : ProblemCodes.DatabaseCommandFailed, Program, refusal));
            }

            await (output ?? Stream.Null).WriteAsync(Encoding.UTF8.GetBytes(answer), limit).ConfigureAwait(false);
            return OperationResult.Success();
        }
        catch (OperationCanceledException)
        {
            return asked.IsCancellationRequested
                ? OperationResult.Cancelled()
                : OperationResult.Failure(Problem.Error(ProblemCodes.DatabaseCommandFailed, Program, "no answer"));
        }
    }

    /// <returns>Why it did not start, or null.</returns>
    private string? Start(Process process)
    {
        try
        {
            process.Start();
            return null;
        }
        catch (Win32Exception ex)
        {
            _log.LogError(ex, "{Program} could not be started", process.StartInfo.FileName);
            return ex.Message;
        }
    }

    /// <summary>Hands the program its text. One that stops reading has already said why.</summary>
    private static async Task FeedAsync(Process process, Stream? input, CancellationToken cancellationToken)
    {
        try
        {
            if (input is not null)
            {
                // Read apart from the writing: a damaged file must not pass for a program that stopped.
                var buffer = new byte[81920];
                var count = await input.ReadAtLeastAsync(buffer, StartLength, throwOnEndOfStream: false, cancellationToken).ConfigureAwait(false);
                var from = LengthOfOurs(buffer.AsSpan(0, count));

                for (; count > 0; count = await input.ReadAsync(buffer, cancellationToken).ConfigureAwait(false), from = 0)
                {
                    try
                    {
                        await process.StandardInput.BaseStream.WriteAsync(buffer.AsMemory(from, count - from), cancellationToken).ConfigureAwait(false);
                    }
                    catch (IOException)
                    {
                        return;
                    }
                }
            }
        }
        finally
        {
            try
            {
                process.StandardInput.Close();
            }
            catch (IOException)
            {
                // It has ended.
            }
        }
    }

    /// <summary>What at the start of a file is not for the program: our own note, and the line after it.</summary>
    internal static int LengthOfOurs(ReadOnlySpan<byte> start)
    {
        var note = DatabaseFileNote.LengthIn(start);
        return note + LengthOfSafetyLine(start[note..]);
    }

    /// <summary>
    /// Some servers begin a file with a line that tells their own client to run no commands from it.
    /// Another server's client stops at it. A backup was written by a server of the user's, and a file from
    /// elsewhere is refused when there is a command in it, so it is left out.
    /// </summary>
    private static int LengthOfSafetyLine(ReadOnlySpan<byte> start) =>
        start.StartsWith("/*M!999999\\-"u8) && start.IndexOf((byte)'\n') is >= 0 and var end ? end + 1 : 0;

    /// <summary>
    /// The start and the end of what it complained about, and all of it read so that it cannot get stuck. Some repeat
    /// the statement first, which can be megabytes of data, and say what is wrong with it at the end.
    /// </summary>
    private static async Task<string> ReadErrorsAsync(StreamReader reader, CancellationToken cancellationToken)
    {
        var said = new StringBuilder();
        var buffer = new char[1024];

        while (await reader.ReadAsync(buffer, cancellationToken).ConfigureAwait(false) is > 0 and var count)
        {
            said.Append(buffer, 0, count);

            if (said.Length > ErrorLimit)
            {
                said.Remove(ErrorLimit / 2, said.Length - ErrorLimit);
            }
        }

        return said.ToString().Trim();
    }

    private static void Stop(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
        {
            // Already gone.
        }
    }
}
