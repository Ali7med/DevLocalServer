using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace DevServer.Infrastructure.Packages.Steps;

/// <summary>
/// How a process this application started came to an end.
/// </summary>
internal enum ProcessCompletion
{
    /// <summary>The process could not be started at all.</summary>
    DidNotStart = 0,

    /// <summary>The process ran and exited on its own.</summary>
    Exited = 1,

    /// <summary>The process exceeded the step's timeout and was stopped.</summary>
    TimedOut = 2,

    /// <summary>The caller cancelled, and the process was stopped.</summary>
    Cancelled = 3,
}

/// <summary>
/// What a started process did, as data.
/// </summary>
/// <param name="Completion">How it ended.</param>
/// <param name="ExitCode">Its exit code, meaningful only when it exited.</param>
/// <param name="Output">Captured standard output and error, for the log.</param>
/// <param name="StartFailure">Why it could not be started, when it could not.</param>
internal sealed record ProcessOutcome(
    ProcessCompletion Completion,
    int ExitCode,
    string Output,
    string? StartFailure);

/// <summary>
/// Starts a process with no shell, bounded by a timeout, capturing everything it writes.
/// </summary>
/// <remarks>
/// <para>
/// <c>UseShellExecute</c> is false and arguments go in <c>ArgumentList</c>, one element
/// per argument, and both halves are the security requirement rather than a style
/// preference (`17` §3.5 rule 2, C38). A concatenated command line hands quoting to a
/// parser this application does not control: a declared argument containing a quote or an
/// ampersand stops being an argument and becomes a second command. That is command
/// injection, and it would be reachable from a data file — which is exactly the execution
/// engine C47 says this format must not be.
/// </para>
/// <para>
/// The shell would also bring what a shell brings: <c>PATH</c> resolution deciding which
/// executable actually runs, environment expansion inside arguments, and a console window
/// appearing over the user's work.
/// </para>
/// <para>
/// Output is captured through the streaming events rather than read at the end. A
/// redirected pipe holds a few kilobytes; once it is full the child blocks writing and
/// never exits, while a parent waiting for exit before reading never drains it. That
/// deadlock is indistinguishable from a hung installer and would consume the step's whole
/// timeout on every verbose tool. The handlers drain continuously and stop appending past
/// <see cref="OutputLimit"/>, so a tool that writes a gigabyte is bounded in memory
/// without ever being bounded in the pipe.
/// </para>
/// </remarks>
internal static class ProcessRunner
{
    /// <summary>
    /// How much captured output is kept.
    /// </summary>
    /// <remarks>
    /// Enough for a failing installer's last words, which is all the log needs. Unbounded
    /// capture would let a chatty tool's output decide this application's memory use, and
    /// the step that most needs diagnosing is the one most likely to be chatty.
    /// </remarks>
    private const int OutputLimit = 64 * 1024;

    /// <summary>
    /// Runs <paramref name="executable"/> to completion, or stops it at the timeout.
    /// </summary>
    /// <param name="executable">The absolute path of the executable to run.</param>
    /// <param name="arguments">One element per argument. Never a command line.</param>
    /// <param name="workingDirectory">The directory the process starts in.</param>
    /// <param name="timeout">How long the process may run before it is stopped.</param>
    /// <param name="cancellationToken">Stops the process when the caller cancels.</param>
    /// <returns>What the process did.</returns>
    internal static async Task<ProcessOutcome> RunAsync(
        string executable,
        IReadOnlyList<string> arguments,
        string? workingDirectory,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        var start = new ProcessStartInfo
        {
            FileName = executable,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = workingDirectory ?? string.Empty,
        };

        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using var process = new Process { StartInfo = start, EnableRaisingEvents = true };

        var captured = new StringBuilder();
        var gate = new object();

        void Capture(object? sender, DataReceivedEventArgs received)
        {
            if (received.Data is null)
            {
                return;
            }

            lock (gate)
            {
                if (captured.Length < OutputLimit)
                {
                    captured.AppendLine(received.Data);
                }
            }
        }

        process.OutputDataReceived += Capture;
        process.ErrorDataReceived += Capture;

        try
        {
            process.Start();
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or PlatformNotSupportedException)
        {
            // A missing dependency, a blocked binary, a policy refusal. Reported as data:
            // "this machine would not start it" is an outcome of the work, not a defect in
            // this application (§17.2 class 1).
            return new ProcessOutcome(ProcessCompletion.DidNotStart, 0, Captured(captured, gate), ex.Message);
        }

        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        using var bound = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        bound.CancelAfter(timeout);

        try
        {
            await process.WaitForExitAsync(bound.Token).ConfigureAwait(false);

            // The parameterless wait after the asynchronous one is not redundant: it is
            // what blocks until the redirected streams close and the capture handlers have
            // been given everything. Without it the report of a failing step can be missing
            // the very last lines the process wrote, which are the ones that explain it.
            process.WaitForExit();

            return new ProcessOutcome(
                ProcessCompletion.Exited,
                process.ExitCode,
                Captured(captured, gate),
                null);
        }
        catch (OperationCanceledException)
        {
            Stop(process);

            var completion = cancellationToken.IsCancellationRequested
                ? ProcessCompletion.Cancelled
                : ProcessCompletion.TimedOut;

            return new ProcessOutcome(
                completion,
                0,
                Captured(captured, gate),
                completion == ProcessCompletion.TimedOut
                    ? string.Create(CultureInfo.InvariantCulture, $"stopped after {timeout}")
                    : null);
        }
    }

    /// <summary>
    /// Stops a process that ran out of time.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The whole tree, because the process a step starts is frequently a launcher: a
    /// vendor installer that hands off to its own worker, or an initialization tool that
    /// spawns the server it is initializing. Killing only the process this application
    /// holds a handle to would report a stopped step while leaving the work running, and
    /// the restore point would then be taken around a machine that is still changing.
    /// </para>
    /// <para>
    /// Failing to kill is swallowed. The process may have exited in the moment between the
    /// timeout and the kill, and reporting a second, different failure for that race would
    /// replace an accurate timeout report with a confusing one.
    /// </para>
    /// </remarks>
    /// <param name="process">The process to stop.</param>
    private static void Stop(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or NotSupportedException or AggregateException)
        {
            // Already gone, or beyond this application's reach. Either way the timeout is
            // still the truthful report.
        }
    }

    /// <summary>Reads the captured output without racing the capture handlers.</summary>
    /// <param name="captured">The shared buffer.</param>
    /// <param name="gate">The lock the handlers append under.</param>
    /// <returns>Everything captured so far.</returns>
    private static string Captured(StringBuilder captured, object gate)
    {
        lock (gate)
        {
            return captured.ToString();
        }
    }
}
