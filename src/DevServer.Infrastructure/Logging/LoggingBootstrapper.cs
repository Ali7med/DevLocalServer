using System.IO;
using DevServer.Core.Results;
using Serilog;
using Serilog.Events;

namespace DevServer.Infrastructure.Logging;

/// <summary>
/// Configures the logging sink.
/// </summary>
/// <remarks>
/// <para>
/// This is the <em>only</em> place in the solution besides the composition root that
/// names the logging product. Every other type logs through
/// <c>Microsoft.Extensions.Logging</c> abstractions, which is what keeps
/// 10-TECHNOLOGY_STACK.md's "logging technology is implementation-defined" true in
/// practice rather than only on paper (14-SOLUTION_ARCHITECTURE.md §16.1).
/// </para>
/// <para>
/// Called at startup stage 3 — before configuration, before storage, before the
/// container — so that a failure in any later stage has somewhere to be recorded.
/// </para>
/// </remarks>
public static class LoggingBootstrapper
{
    private const int RetainedFileCount = 14;
    private const long FileSizeLimitBytes = 32L * 1024 * 1024;

    /// <summary>
    /// Configures rolling file logging under the supplied directory.
    /// </summary>
    /// <remarks>
    /// Never throws. Logging that cannot start must not prevent the application from
    /// starting — but it is reported, because a silently log-less application is
    /// undiagnosable, which 11-NON_FUNCTIONAL_REQUIREMENTS.md does not accept.
    /// </remarks>
    public static OperationResult Initialize(string logDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(logDirectory);

        try
        {
            Directory.CreateDirectory(logDirectory);

            Log.Logger = new LoggerConfiguration()
                .MinimumLevel.Debug()
                .Enrich.FromLogContext()
                .WriteTo.File(
                    path: Path.Combine(logDirectory, "devserver-.log"),
                    restrictedToMinimumLevel: LogEventLevel.Debug,
                    rollingInterval: RollingInterval.Day,
                    retainedFileCountLimit: RetainedFileCount,
                    fileSizeLimitBytes: FileSizeLimitBytes,
                    rollOnFileSizeLimit: true,
                    shared: true,
                    // Timestamps are written in a fixed, culture-independent form so the
                    // log reads identically regardless of the user's language (CR-7).
                    outputTemplate: "{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz} [{Level:u3}] {Message:lj}{NewLine}{Exception}",
                    formatProvider: System.Globalization.CultureInfo.InvariantCulture)
                .CreateLogger();

            return OperationResult.Success();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // Leave the silent logger in place so every later Log call is a harmless no-op
            // rather than a second failure.
            Log.Logger = Serilog.Core.Logger.None;

            return OperationResult.Failure(Problem.Warning(
                ProblemCodes.LoggingInitializationFailed,
                component: logDirectory,
                detail: ex.Message));
        }
    }

    /// <summary>Flushes buffered log entries. Called last during shutdown.</summary>
    public static void Shutdown() => Log.CloseAndFlush();
}
