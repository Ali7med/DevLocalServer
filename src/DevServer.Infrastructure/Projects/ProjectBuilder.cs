using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using DevServer.Core.Abstractions;
using DevServer.Core.Capabilities;
using DevServer.Core.Domain;
using DevServer.Core.Results;
using DevServer.Infrastructure.Discovery;
using DevServer.Infrastructure.Logging;
using DevServer.Infrastructure.Repository;
using DevServer.Infrastructure.Packages.Steps;
using DevServer.Infrastructure.Storage;
using Microsoft.Extensions.Logging;

namespace DevServer.Infrastructure.Projects;

/// <summary>Makes a new Project's folder and fills it (CR-65).</summary>
internal sealed partial class ProjectBuilder : IProjectBuilder
{
    /// <summary>How many of a program's last lines explain a failure.</summary>
    private const int KeptLines = 15;


    /// <summary>A program that says nothing for this long is stuck, on a question or on the network.</summary>
    private static readonly TimeSpan SilenceLimit = TimeSpan.FromMinutes(10);

    /// <summary>How often a folder that is still in use is tried again, and how long after.</summary>
    private const int DiscardAttempts = 10;

    private static readonly TimeSpan DiscardPause = TimeSpan.FromMilliseconds(300);

    private readonly HttpClient _http;
    private readonly IDownloads _downloads;
    private readonly ILogger<ProjectBuilder> _log;
    private readonly IEnvironmentFacts _facts;
    private readonly ConcurrentDictionary<string, bool> _claimed = new(StringComparer.OrdinalIgnoreCase);

    public ProjectBuilder(HttpClient http, ILogger<ProjectBuilder> log, IDownloads? downloads = null, IEnvironmentFacts? facts = null)
    {
        _facts = facts ?? new WindowsEnvironmentFacts();
        _downloads = downloads ?? new Downloads();
        _http = http;
        _log = log;
    }

    /// <inheritdoc />
    public Task<OperationResult<string>> ClaimFolderAsync(
        string parent,
        string name,
        CancellationToken cancellationToken = default) => Task.Run(() => Claim(parent, name), cancellationToken);

    private OperationResult<string> Claim(string parent, string name)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(parent) || !Path.IsPathFullyQualified(parent))
            {
                return OperationResult<string>.Failure(Problem.Error(ProblemCodes.ProjectLocationMissing, detail: parent));
            }

            var folder = Path.Combine(Path.GetFullPath(parent), FolderName(name));

            // An empty folder is taken as it is, but was not made here, so it is never deleted here.
            if (Directory.Exists(folder) || File.Exists(folder))
            {
                return Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any()
                    ? OperationResult<string>.Success(folder)
                    : OperationResult<string>.Failure(Problem.Error(ProblemCodes.ProjectFolderTaken, detail: folder));
            }

            Directory.CreateDirectory(folder);
            _claimed[folder] = true;

            return OperationResult<string>.Success(folder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            _log.LogError(ex, "No folder for {Name} could be made in {Parent}", name, parent);
            return OperationResult<string>.Failure(Problem.Error(ProblemCodes.ProjectFolderNotCreated, detail: ex.Message));
        }
    }

    /// <summary>
    /// The Project's name as a folder. Letters of every language stay; the rest becomes a hyphen,
    /// because tools of every kind stumble over a space or a sign in a path.
    /// </summary>
    internal static string FolderName(string name)
    {
        var folder = new StringBuilder();

        foreach (var character in name.Trim())
        {
            if (char.IsLetterOrDigit(character) || character is '_' or '.')
            {
                folder.Append(char.ToLowerInvariant(character));
            }
            else if (folder.Length > 0 && folder[^1] != '-')
            {
                folder.Append('-');
            }
        }

        var trimmed = folder.ToString().Trim('-', '.');

        return trimmed.Length == 0 || ReservedName().IsMatch(trimmed) ? $"site-{trimmed}".TrimEnd('-') : trimmed;
    }

    /// <inheritdoc />
    public Task<OperationResult> EnsureFolderAsync(string folder, CancellationToken cancellationToken = default) => Task.Run(() =>
    {
        try
        {
            Directory.CreateDirectory(folder);
            return OperationResult.Success();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            _log.LogError(ex, "{Folder} could not be made", folder);
            return OperationResult.Failure(Problem.Error(ProblemCodes.ProjectFolderNotCreated, detail: ex.Message));
        }
    }, cancellationToken);

    /// <inheritdoc />
    public Task DiscardAsync(string folder) => Task.Run(async () =>
    {
        if (!_claimed.TryRemove(folder, out _))
        {
            return;
        }

        for (var attempt = 1; Directory.Exists(folder); attempt++)
        {
            try
            {
                ReadOnlyFiles.Release(folder);
                Directory.Delete(folder, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (attempt == DiscardAttempts)
                {
                    _log.LogWarning(ex, "The unfinished project in {Folder} could not be deleted", folder);
                    return;
                }

                // A program that was stopped a moment ago has not let go of all its files yet (CR-88).
                await Task.Delay(DiscardPause).ConfigureAwait(false);
            }
        }
    });

    /// <inheritdoc />
    public Task<OperationResult> WorkAsync(
        ProjectToolset tools,
        ProjectWork work,
        IProgress<string>? activity = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(tools);
        ArgumentNullException.ThrowIfNull(work);

        return work.Download is { } archive
            ? DownloadAsync(tools.Location, archive, work, activity, cancellationToken)
            : RunAndTakeAsync(tools, work, activity, cancellationToken);
    }

    private async Task<OperationResult> RunAndTakeAsync(
        ProjectToolset tools,
        ProjectWork work,
        IProgress<string>? activity,
        CancellationToken cancellationToken)
    {
        var name = ProgramName(Path.GetFileName(Path.TrimEndingDirectorySeparator(tools.Location)));
        var arguments = work.Arguments
            .Select(argument => argument.Replace(ProjectWork.FolderPlaceholder, name, StringComparison.Ordinal))
            .ToArray();

        var result = await RunAsync(tools, work, arguments, work.Patience ?? SilenceLimit, activity, cancellationToken)
            .ConfigureAwait(false);

        return result.IsSuccess && work.Makes is { } makes
            ? await TakeOutAsync(tools.Location, makes.Replace(ProjectWork.FolderPlaceholder, name, StringComparison.Ordinal), cancellationToken).ConfigureAwait(false)
            : result;
    }

    /// <summary>
    /// The folder's name as the name of a program: what makes one refuses every other letter, and
    /// refuses it after it has begun.
    /// </summary>
    internal static string ProgramName(string folder)
    {
        var name = string.Concat(folder.Select(letter => char.IsAsciiLetterOrDigit(letter) || letter is '_' or '-' ? letter : '-'))
            .Trim('-', '_');

        return name.Length == 0 ? "site" : char.IsAsciiLetter(name[0]) ? name : $"site-{name}";
    }

    /// <summary>Moves what a program put into a folder of its own up into the Project's.</summary>
    private async Task<OperationResult> TakeOutAsync(string location, string made, CancellationToken cancellationToken)
    {
        // Under another name first: it may hold something that is called as it is itself.
        var from = Path.Combine(location, made);
        var aside = Path.Combine(location, $".devserver-{Guid.NewGuid():N}");

        try
        {
            await PatientlyAsync(() => Directory.Move(from, aside), cancellationToken).ConfigureAwait(false);

            foreach (var entry in new DirectoryInfo(aside).EnumerateFileSystemInfos().ToArray())
            {
                var target = Path.Combine(location, entry.Name);
                await PatientlyAsync(() => Directory.Move(entry.FullName, target), cancellationToken).ConfigureAwait(false);
            }

            Directory.Delete(aside);
            return OperationResult.Success();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.LogError(ex, "The files in {Folder} could not be moved up", from);
            return OperationResult.Failure(Problem.Error(ProblemCodes.ProjectFolderNotCreated, detail: ex.Message));
        }
    }

    /// <summary>A virus scanner still holds what was just written, for a moment.</summary>
    private static async Task PatientlyAsync(Action work, CancellationToken cancellationToken)
    {
        const int Tries = 20;

        for (var attempt = 1; ; attempt++)
        {
            try
            {
                work();
                return;
            }
            catch (Exception ex) when (attempt < Tries && ex is IOException or UnauthorizedAccessException && ex is not DirectoryNotFoundException)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(250), cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private async Task<OperationResult> RunAsync(
        ProjectToolset tools,
        ProjectWork work,
        IReadOnlyList<string> arguments,
        TimeSpan patience,
        IProgress<string>? activity,
        CancellationToken cancellationToken)
    {
        var program = work.Run ?? string.Empty;

        if (ProjectPrograms.Find(tools, work, _facts) is not { } executable)
        {
            return OperationResult.Failure(Problem.Error(ProblemCodes.ProjectWorkFailed, program, "not found"));
        }

        var start = new ProcessStartInfo(executable)
        {
            WorkingDirectory = tools.Location,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };

        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        start.Environment[SearchPath.Variable] = SearchPath.Compose(
            tools.Tools.Select(tool => tool.Directory),
            Environment.GetEnvironmentVariable(SearchPath.Variable),
            tools.OtherVersions);

        // Colours would arrive as signs in the text.
        start.Environment["NO_COLOR"] = "1";

        using var silent = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        silent.CancelAfter(patience);

        var said = new Queue<string>();
        using var process = new Process { StartInfo = start };

        void Hear(object sender, DataReceivedEventArgs received)
        {
            var line = received.Data is { } data ? PlainLine.Of(data).Trim() : string.Empty;

            if (line.Length == 0)
            {
                return;
            }

            lock (said)
            {
                said.Enqueue(line);

                if (said.Count > KeptLines)
                {
                    said.Dequeue();
                }

                if (!silent.IsCancellationRequested)
                {
                    silent.CancelAfter(patience);
                }
            }

            _log.LogDebug("{Program}: {Line}", program, line);
            activity?.Report(line);
        }

        process.OutputDataReceived += Hear;
        process.ErrorDataReceived += Hear;

        try
        {
            process.Start();
        }
        catch (Win32Exception ex)
        {
            _log.LogError(ex, "{Program} could not be started", executable);
            return OperationResult.Failure(Problem.Error(ProblemCodes.ProjectWorkFailed, program, ex.Message));
        }

        GiveWay(process);

        try
        {
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();

            // Nobody is there to answer a question, so it gets the end of the input at once.
            process.StandardInput.Close();

            await process.WaitForExitAsync(silent.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            Stop(process);

            return cancellationToken.IsCancellationRequested
                ? OperationResult.Cancelled()
                : OperationResult.Failure(Problem.Error(ProblemCodes.ProjectWorkFailed, program, "no answer"));
        }

        if (process.ExitCode == 0)
        {
            return OperationResult.Success();
        }

        string end;

        lock (said)
        {
            end = string.Join(Environment.NewLine, said.Select(Reason));
        }

        _log.LogError("{Program} ended with {Code}: {End}", program, process.ExitCode, end);
        return OperationResult.Failure(Problem.Error(ProblemCodes.ProjectWorkFailed, program, end));
    }

    /// <summary>What went wrong, from a program that reports to other programs in JSON.</summary>
    private static string Reason(string line)
    {
        if (!line.StartsWith('{'))
        {
            return line;
        }

        try
        {
            using var report = JsonDocument.Parse(line);

            return report.RootElement.TryGetProperty("error", out var error) && error.GetString() is { Length: > 0 } reason
                ? report.RootElement.TryGetProperty("tail", out var tail) && tail.GetString() is { Length: > 0 } last
                    ? $"{reason}{Environment.NewLine}{last.ReplaceLineEndings()}"
                    : reason
                : line;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            return line;
        }
    }

    private async Task<OperationResult> DownloadAsync(
        string folder,
        Uri archive,
        ProjectWork work,
        IProgress<string>? activity,
        CancellationToken caller)
    {
        // Under the name of its file, since nobody here knows what is in it.
        await using var download = _downloads.Begin(new DownloadSubject(Path.GetFileName(archive.LocalPath)), caller);
        var cancellationToken = download.Token;

        // Beside the user's temporary files and not in the folder, which holds the Project only.
        var file = Path.Combine(Path.GetTempPath(), $"devserver-{Guid.NewGuid():N}.zip");

        try
        {
            string received;

            using (var response = await _http.GetAsync(archive, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false))
            {
                response.EnsureSuccessStatusCode();
                RequireSecure(response);
                download.From(archive, response.Content.Headers.ContentLength);

                received = await ReceiveAsync(archive, response, file, activity, download, cancellationToken).ConfigureAwait(false);
            }

            download.Checking();

            if (work.Checksum is { } checksum)
            {
                using var answer = await _http.GetAsync(checksum, cancellationToken).ConfigureAwait(false);
                answer.EnsureSuccessStatusCode();
                RequireSecure(answer);

                var published = (await answer.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false)).Trim();

                if (!string.Equals(published, received, StringComparison.OrdinalIgnoreCase))
                {
                    _log.LogError("{Archive} does not match its published checksum", archive);
                    await download.EndAsync(DownloadOutcome.Failed, ProblemCodes.RepositoryHashMismatch).ConfigureAwait(false);
                    return OperationResult.Failure(Problem.Error(ProblemCodes.ProjectDownloadFailed, archive.Host, "checksum"));
                }
            }

            await download.EndAsync(DownloadOutcome.Completed).ConfigureAwait(false);

            var refusal = await Task
                .Run(() => ArchiveExtractor.Extract(file, folder, work.Strip, archive.Host, _log, cancellationToken, out _), cancellationToken)
                .ConfigureAwait(false);

            return refusal is null ? OperationResult.Success() : OperationResult.Failure(refusal);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return OperationResult.Cancelled();
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            _log.LogError(ex, "{Archive} could not be downloaded", archive);
            await download.EndAsync(DownloadOutcome.Failed, ProblemCodes.ProjectDownloadFailed).ConfigureAwait(false);
            return OperationResult.Failure(Problem.Error(ProblemCodes.ProjectDownloadFailed, archive.Host, ex.Message));
        }
        finally
        {
            File.Delete(file);
        }
    }

    /// <summary>Writes the file and returns its SHA-1, the only sum some providers publish.</summary>
    /// <remarks>
    /// It is compared over the provider's own secure connection, so it finds a damaged download.
    /// It is no signature, and these files are the user's website rather than a program DevServer runs.
    /// </remarks>
    private async Task<string> ReceiveAsync(
        Uri archive,
        HttpResponseMessage response,
        string file,
        IProgress<string>? activity,
        IDownload download,
        CancellationToken cancellationToken)
    {
        const int Megabyte = 1024 * 1024;

#pragma warning disable CA5350 // See the remark above.
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA1);
#pragma warning restore CA5350

        await using var source = await PausableContent
            .OpenAsync(_http, () => new HttpRequestMessage(HttpMethod.Get, archive), response, download, TimeSpan.FromMinutes(1), cancellationToken)
            .ConfigureAwait(false);
        await using var target = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None);

        var buffer = new byte[81920];
        long received = 0;
        var total = response.Content.Headers.ContentLength;

        while (true)
        {
            var count = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);

            if (count == 0)
            {
                break;
            }

            hash.AppendData(buffer, 0, count);
            await target.WriteAsync(buffer.AsMemory(0, count), cancellationToken).ConfigureAwait(false);

            if ((received + count) / Megabyte != received / Megabyte)
            {
                activity?.Report(total is { } all
                    ? $"{(received + count) / Megabyte} / {all / Megabyte} MB"
                    : $"{(received + count) / Megabyte} MB");
            }

            received += count;
        }

        return Convert.ToHexString(hash.GetHashAndReset());
    }

    private static void RequireSecure(HttpResponseMessage response)
    {
        if (response.RequestMessage?.RequestUri?.Scheme != Uri.UriSchemeHttps)
        {
            throw new HttpRequestException("The provider answered over an insecure connection.");
        }
    }

    /// <inheritdoc />
    public Task<OperationResult> WriteSettingsAsync(
        string folder,
        ProjectSettingsFile file,
        IReadOnlyDictionary<string, string> values,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(values);

        return Task.Run(() => WriteSettingsAsync(folder, file, values), cancellationToken);
    }

    private async Task<OperationResult> WriteSettingsAsync(string folder, ProjectSettingsFile file, IReadOnlyDictionary<string, string> values)
    {
        var target = Path.Combine(folder, file.File);

        try
        {
            var example = file.From is null ? target : Path.Combine(folder, file.From);
            var text = SettingsFile.Read(folder, File.Exists(target) ? target : example);

            // One with nothing in it is as good as none.
            if (string.IsNullOrWhiteSpace(text.Text) && File.Exists(example))
            {
                text = SettingsFile.Read(folder, example);
            }

            WholeFile.TakeAwayLeft(target);
            await SettingsFile.WriteAsync(folder, target, text with { Text = ProjectSettingsText.Write(text.Text, file.Format, values) }).ConfigureAwait(false);

            return OperationResult.Success();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or EncoderFallbackException)
        {
            _log.LogError(ex, "{File} could not be written", target);
            return OperationResult.Failure(Problem.Error(ProblemCodes.ProjectSettingsNotWritten, file.File, ex.Message));
        }
    }

    /// <inheritdoc />
    public Task<OperationResult<LeftOutOfCopy>> CopyAsync(
        string source,
        string folder,
        IProgress<string>? activity = null,
        CancellationToken cancellationToken = default) => Task.Run(() =>
    {
        const int Every = 200;

        try
        {
            var copied = 0;
            var from = new DirectoryInfo(source);
            var links = new List<string>();
            var refused = new List<string>();

            foreach (var entry in FolderWalk.Read(
                from,
                link => links.Add(Path.GetRelativePath(from.FullName, link.FullName)),
                closed => refused.Add(Path.GetRelativePath(from.FullName, closed.FullName))))
            {
                cancellationToken.ThrowIfCancellationRequested();

                var target = Path.Combine(folder, Path.GetRelativePath(from.FullName, entry.FullName));

                if (entry is not FileInfo file)
                {
                    Directory.CreateDirectory(target);
                    continue;
                }

                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                file.CopyTo(target);

                if (++copied % Every == 0)
                {
                    activity?.Report(copied.ToString(System.Globalization.CultureInfo.InvariantCulture));
                }
            }

            if (links.Count + refused.Count > 0)
            {
                _log.LogWarning(
                    "The copy of {Source} is without the folders {Folders} and the links {Links}",
                    source, string.Join(", ", refused), string.Join(", ", links));
            }

            return OperationResult<LeftOutOfCopy>.Success(new LeftOutOfCopy(refused, links));
        }
        catch (OperationCanceledException)
        {
            return OperationResult<LeftOutOfCopy>.Cancelled();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.LogError(ex, "{Source} could not be copied", source);
            return OperationResult<LeftOutOfCopy>.Failure(Problem.Error(ProblemCodes.ImportCopyFailed, detail: ex.Message));
        }
    }, CancellationToken.None);

    /// <inheritdoc />
    public Task<IReadOnlyDictionary<string, string>> ReadSettingsAsync(
        string folder,
        ProjectSettingsFile file,
        IReadOnlyList<string> names,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(file);

        return Task.Run<IReadOnlyDictionary<string, string>>(() =>
        {
            try
            {
                var path = Path.Combine(folder, file.File);
                return File.Exists(path)
                    ? ProjectSettingsText.Read(SettingsFile.Read(folder, path).Text, file.Format, names)
                    : new Dictionary<string, string>(StringComparer.Ordinal);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _log.LogWarning(ex, "{File} in {Folder} could not be read", file.File, folder);
                return new Dictionary<string, string>(StringComparer.Ordinal);
            }
        }, cancellationToken);
    }

    /// <summary>
    /// Lets everything else go first. A compiler takes every processor there is for minutes, and the user's
    /// servers took fifteen seconds to start beside it (CR-88). What it starts itself inherits this.
    /// </summary>
    private static void GiveWay(Process process)
    {
        try
        {
            process.PriorityClass = ProcessPriorityClass.BelowNormal;
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
        {
            // It is over already.
        }
    }

    private static void Stop(Process process)
    {
        try
        {
            process.Kill(entireProcessTree: true);
            process.WaitForExit(TimeSpan.FromSeconds(10));
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or AggregateException)
        {
            // Already gone.
        }
    }

    [GeneratedRegex(@"^(con|prn|aux|nul|com\d|lpt\d)(\..*)?$", RegexOptions.IgnoreCase)]
    private static partial Regex ReservedName();
}
