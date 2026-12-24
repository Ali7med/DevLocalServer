using System.ComponentModel;
using System.Diagnostics;
using System.IO.Compression;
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

    public DatabaseCommands(ILogger<DatabaseCommands> log)
    {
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
                await using (var packed = new GZipStream(stored, CompressionLevel.Fastest, leaveOpen: true))
                {
                    if (note is not null)
                    {
                        await packed.WriteAsync(DatabaseFileNote.Bytes(note), cancellationToken).ConfigureAwait(false);
                    }

                    result = await ExecuteAsync(request, input: null, packed, cancellationToken, cancellationToken).ConfigureAwait(false);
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

            return await ExecuteAsync(request, text, output: null, cancellationToken, cancellationToken).ConfigureAwait(false);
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
            start.ArgumentList.Add(argument);
        }

        foreach (var (name, value) in request.Environment)
        {
            start.Environment[name] = value;
        }

        using var process = new Process { StartInfo = start };

        try
        {
            process.Start();
        }
        catch (Win32Exception ex)
        {
            _log.LogError(ex, "{Program} could not be started", request.Command.Executable);
            return OperationResult.Failure(Problem.Error(ProblemCodes.DatabaseProgramMissing, program, ex.Message));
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
    private static int LengthOfOurs(ReadOnlySpan<byte> start)
    {
        var note = DatabaseFileNote.LengthIn(start);
        return note + LengthOfSafetyLine(start[note..]);
    }

    /// <summary>
    /// Some servers begin a file with a line that tells their own client to run no commands from it.
    /// Another server's client stops at it. Nothing here runs a file that was not written by a server
    /// of the user's, so it is left out.
    /// </summary>
    private static int LengthOfSafetyLine(ReadOnlySpan<byte> start) =>
        start.StartsWith("/*M!999999\\-"u8) && start.IndexOf((byte)'\n') is >= 0 and var end ? end + 1 : 0;

    /// <summary>The start of what it complained about, and the rest read so that it cannot get stuck.</summary>
    private static async Task<string> ReadErrorsAsync(StreamReader reader, CancellationToken cancellationToken)
    {
        var said = new StringBuilder();
        var buffer = new char[1024];

        while (await reader.ReadAsync(buffer, cancellationToken).ConfigureAwait(false) is > 0 and var count)
        {
            said.Append(buffer, 0, Math.Min(count, ErrorLimit - Math.Min(ErrorLimit, said.Length)));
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
