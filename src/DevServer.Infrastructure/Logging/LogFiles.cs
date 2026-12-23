using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using Microsoft.Extensions.Logging;

namespace DevServer.Infrastructure.Logging;

/// <summary>Finds and reads logs that other programs are writing at the same time (CR-63).</summary>
internal sealed partial class LogFiles : ILogFiles
{
    /// <summary>A log can be gigabytes. What just happened is at the end of it.</summary>
    internal const int MostBytes = 1024 * 1024;

    internal const int MostLines = 5000;

    private readonly IDeclaredLogSource _declared;
    private readonly IAppPaths _paths;
    private readonly ILogger<LogFiles> _log;

    public LogFiles(IDeclaredLogSource declared, IAppPaths paths, ILogger<LogFiles> log)
    {
        _declared = declared;
        _paths = paths;
        _log = log;
    }

    public Task<IReadOnlyList<LogFile>> OfAsync(InstallationRecord record, CancellationToken cancellationToken = default) =>
        Task.Run<IReadOnlyList<LogFile>>(
            () =>
            [
                .. _declared.Logs(record)
                    .Append(new DeclaredLog(
                        LogKind.Service, ServiceLog(_paths, ServiceName.Derive(record.PackageId, record.Version))))
                    .Select(log => (log.Kind, Path: Newest(log.Path)))
                    .Where(log => log.Path is not null)
                    .Select(log => new LogFile(log.Kind, log.Path!)),
            ],
            cancellationToken);

    public LogFile OfService(ServiceName name) => new(LogKind.Service, ServiceLog(_paths, name));

    /// <inheritdoc />
    public Task<LogFile?> OwnAsync(CancellationToken cancellationToken = default) =>
        Task.Run(
            () => Newest(Path.Combine(_paths.LogDirectory, "devserver-*.log")) is { } path
                ? new LogFile(LogKind.Service, path)
                : null,
            cancellationToken);

    /// <summary>Where the host of a service writes, by the name of the service.</summary>
    internal static string ServiceLog(IAppPaths paths, ServiceName name) =>
        Path.Combine(paths.LogDirectory, "services", name.Value + ".log");

    public LogStamp? StampOf(string path)
    {
        try
        {
            // Opened, because Windows brings the size in the folder up to date only when a
            // program closes the file, and a server keeps its log open.
            using var file = Open(path);

            return new LogStamp(file.Length, File.GetLastWriteTimeUtc(path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public async Task<LogTail?> ReadAsync(string path, long from = 0, CancellationToken cancellationToken = default)
    {
        try
        {
            await using var file = Open(path);

            var length = file.Length;

            // Shorter than it was: it was emptied or started again, and all of it is new.
            var first = from > length ? 0 : from;
            var start = Math.Max(first, length - MostBytes);
            var bytes = new byte[length - start];

            file.Position = start;

            var read = await file.ReadAtLeastAsync(bytes, bytes.Length, throwOnEndOfStream: false, cancellationToken)
                .ConfigureAwait(false);

            var lines = Encoding.UTF8.GetString(bytes, 0, read).TrimStart('\uFEFF').Split('\n').ToList();

            // Whatever is before the first line break began somewhere else.
            if (start > first && lines.Count > 1)
            {
                lines.RemoveAt(0);
            }

            // What follows the last line break is a line only once there is something in it.
            var end = start + (bytes.AsSpan(0, read).LastIndexOf((byte)'\n') + 1);
            var unfinished = lines[^1].Length > 0;

            if (!unfinished)
            {
                lines.RemoveAt(lines.Count - 1);
            }

            var partial = start > first || lines.Count > MostLines;

            return new LogTail(
                [.. lines.TakeLast(MostLines).Select(line => Colours().Replace(line.TrimEnd('\r'), string.Empty))],
                partial,
                new LogStamp(length, File.GetLastWriteTimeUtc(path)),
                end,
                unfinished,
                from > length);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.LogWarning(ex, "{Log} could not be read", path);
            return null;
        }
    }

    private static FileStream Open(string path) =>
        new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

    private string? Newest(string path)
    {
        try
        {
            if (!path.Contains('*'))
            {
                return File.Exists(path) ? path : null;
            }

            return Directory.Exists(Path.GetDirectoryName(path))
                ? Directory.EnumerateFiles(Path.GetDirectoryName(path)!, Path.GetFileName(path))
                    .MaxBy(File.GetLastWriteTimeUtc)
                : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.LogWarning(ex, "{Log} could not be looked for", path);
            return null;
        }
    }

    /// <summary>What a terminal takes for a colour and a page shows as signs. Some programs write it into files too.</summary>
    [GeneratedRegex(@"\x1B\[[0-9;?]*[A-Za-z]")]
    private static partial Regex Colours();
}
