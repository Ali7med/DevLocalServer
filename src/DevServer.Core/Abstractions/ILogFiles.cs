using DevServer.Core.Domain;

namespace DevServer.Core.Abstractions;

/// <summary>What a log is about.</summary>
public enum LogKind
{
    /// <summary>What went wrong.</summary>
    Errors = 0,

    /// <summary>Every request that was answered.</summary>
    Requests = 1,

    /// <summary>Starting, stopping, and what the program said while it ran.</summary>
    Service = 2,
}

/// <summary>Reads which logs a Package writes out of the catalog (CR-63).</summary>
public interface IDeclaredLogSource
{
    IReadOnlyList<DeclaredLog> Logs(InstallationRecord record);
}

/// <param name="Kind">What it is about.</param>
/// <param name="Path">Where it is. The file name may hold a <c>*</c>, for a program that names it after the computer.</param>
public sealed record DeclaredLog(LogKind Kind, string Path);

/// <summary>Finds and reads the logs on this computer. Never writes to one.</summary>
public interface ILogFiles
{
    /// <summary>The logs of an installation that exist, whether there is anything in them or not.</summary>
    Task<IReadOnlyList<LogFile>> OfAsync(InstallationRecord record, CancellationToken cancellationToken = default);

    /// <summary>This application's own newest log, or null.</summary>
    /// <summary>What something started by its name says, whether or not it has said anything yet.</summary>
    LogFile OfService(ServiceName name);

    Task<LogFile?> OwnAsync(CancellationToken cancellationToken = default);

    /// <summary>The end of a log.</summary>
    /// <param name="path">Which one.</param>
    /// <param name="from">Nothing before this position is read, to add to what was read before.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    /// <returns>Null when it cannot be read.</returns>
    Task<LogTail?> ReadAsync(string path, long from = 0, CancellationToken cancellationToken = default);

    /// <summary>What <see cref="LogTail.Stamp"/> would be now, to know whether to read again.</summary>
    LogStamp? StampOf(string path);
}

public sealed record LogFile(LogKind Kind, string Path);

/// <summary>Changes when the file does.</summary>
public readonly record struct LogStamp(long Length, DateTime Written);

/// <param name="Lines">Oldest first.</param>
/// <param name="IsPartial">Whether there is more before them.</param>
/// <param name="Stamp">What the file was when it was read.</param>
/// <param name="End">Where to go on reading: after the last line that is finished.</param>
/// <param name="IsUnfinished">Whether the last of the lines is still being written.</param>
/// <param name="StartedAgain">Whether the file is shorter than it was, so that all of this is new.</param>
public sealed record LogTail(
    IReadOnlyList<string> Lines, bool IsPartial, LogStamp Stamp, long End, bool IsUnfinished, bool StartedAgain);
