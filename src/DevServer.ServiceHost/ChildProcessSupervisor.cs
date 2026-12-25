using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace DevServer.ServiceHost;

/// <summary>
/// Runs the declared executable as a child process, watches it, and relays the Service
/// Control Manager's stop request to it. This is the whole of what this image does.
/// </summary>
/// <remarks>
/// <para>
/// <b>It is deliberately possible to construct and drive this class without the SCM.</b>
/// Everything it needs arrives through its constructor, and the two events that matter —
/// a stop request and an unexpected child exit — are a cancelled token and a process that
/// ended. Neither requires a registered service to produce, which is the only reason any
/// of this behaviour can be exercised before it is installed on a real machine.
/// </para>
/// <para>
/// <b>What it deliberately does not do.</b> It does not know whether the child is
/// <i>ready</i>. `17` §3.1's <c>readiness</c> probe — a port, a timeout — belongs to the
/// Service Manager above, which knows what the tool is; a readiness rule inside this image
/// would be a fact about one tool, and CR-34 chose one image so that no such fact could
/// exist here. This host's claim is narrower and honest: the process was started and has
/// not exited.
/// </para>
/// </remarks>
public sealed class ChildProcessSupervisor : BackgroundService
{
    /// <summary>
    /// How long the child is given to end after being asked, before it is terminated.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>This number is the answer to a choice with two bad extremes, and it is worth
    /// stating which one was picked.</b> A host that terminates immediately on a stop
    /// request corrupts a database mid-write — MariaDB flushing InnoDB pages is the exact
    /// case, and the damage is silent until the next start. A host that waits for the
    /// child indefinitely hangs the SCM's stop, leaves the service wedged in "Stopping"
    /// where nothing can start it, stop it or delete it, and is usually only cleared by a
    /// reboot. <b>Chosen: ask, wait a bounded time, then terminate.</b> Data integrity gets
    /// a real window, and the window has an end, so the failure mode is a terminated child
    /// rather than an unusable machine.
    /// </para>
    /// <para>
    /// Fifteen seconds, and it is a constant rather than an argument. A per-tool grace
    /// period is exactly the per-tool variation CR-34 exists to keep out — the first
    /// declaration that sets it to five and the second that sets it to sixty have put "how
    /// this particular tool prefers to shut down" back into the catalog.
    /// </para>
    /// </remarks>
    public static readonly TimeSpan StopGrace = TimeSpan.FromSeconds(15);

    /// <summary>How long termination itself is given before the host gives up and says so.</summary>
    /// <remarks>
    /// Termination can fail — a process stuck in an uninterruptible kernel call is the
    /// usual reason. Waiting forever for a kill is the same wedge as waiting forever for a
    /// graceful stop, so it too is bounded and the failure is reported rather than
    /// absorbed.
    /// </remarks>
    public static readonly TimeSpan TerminationWait = TimeSpan.FromSeconds(5);

    /// <summary>
    /// The host's shutdown budget, and what the SCM is told to wait.
    /// </summary>
    /// <remarks>
    /// <b>Must stay larger than <see cref="StopGrace"/> plus <see cref="TerminationWait"/> plus
    /// twice <see cref="LeftoverWait"/>, and they are written next to each other so that it stays true.</b> If the
    /// budget expired first, the host would return control to the SCM while its child was
    /// still alive — the service would read as Stopped with the tool still holding its
    /// port, which is the lie this image exists to prevent, arriving from the other
    /// direction.
    /// </remarks>
    public static readonly TimeSpan ShutdownTimeout = TimeSpan.FromSeconds(25);

    /// <summary>
    /// How long programs the child started are given to end after it, and then to be gone once they
    /// are terminated.
    /// </summary>
    public static readonly TimeSpan LeftoverWait = TimeSpan.FromSeconds(2);

    /// <summary>
    /// How long the console the stop relay needs is given to be obtained before the host
    /// stops waiting on it and starts the child without one.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>CR-47 — renumbered from CR-43 on 2026-08-13, because two requests were raised under
    /// that number and the register held the other one (`14` §21).
    /// <see cref="ConsoleSignal.TryEnsureConsole"/> is not itself bounded, and on
    /// one real machine it did not need to be — until the first real service start, run in
    /// Session 0, where every Windows service runs and where there is no interactive window
    /// station. <c>AllocConsole</c> called with none can block indefinitely rather than fail,
    /// and the generic host does not report <c>SERVICE_RUNNING</c> until every hosted
    /// service's <c>StartAsync</c> returns — so a blocked call here was a blocked service
    /// start, caught only by the Service Control Manager's own thirty-second timeout, which
    /// then killed the process. Nothing was ever running for any tool this image could wrap.</b>
    /// </para>
    /// <para>
    /// The call is attempted on a pooled thread and given this long to finish; if it has not
    /// by then, the host stops waiting on it and starts the child without a console, so the
    /// stop relay degrades to the Job Object's hard kill (see <see cref="Terminate"/>) instead
    /// of a graceful request. On a real desktop the call already returns in a few
    /// milliseconds — every by-hand run of this host has one already, or allocates one
    /// instantly — so this bound is never felt there; three seconds is generous for that case
    /// and short enough that Session 0 is never again the reason the SCM's own, much longer,
    /// timeout is what ends this process.
    /// </para>
    /// <para>
    /// The attempt itself is not cancelled when the bound is reached — <c>AllocConsole</c>
    /// offers nothing to cancel it with — so a thread-pool thread is left occupied by it for
    /// as long as it stays blocked, which in the Session 0 case is the life of the process.
    /// That is an accepted cost, not a leak past the process: the OS reclaims the thread when
    /// the process exits, exactly as it would any other thread of a service that stops rather
    /// than being killed.
    /// </para>
    /// </remarks>
    public static readonly TimeSpan ConsoleAllocationTimeout = TimeSpan.FromSeconds(3);

    /// <summary>
    /// How long a freshly started child is given to prove it is more than a launch.
    /// </summary>
    /// <remarks>
    /// A quarter of a second is arbitrary and is admitted to be. What is not arbitrary is
    /// the distinction it buys: a child that dies this fast — a bad configuration file, a
    /// missing DLL, a port already held — never ran, and reporting that as a failed
    /// <i>start</i> puts the reason in front of whoever pressed start. Reporting it as a
    /// start followed by a stop hides it in an event log two entries later. A child that
    /// dies at three hundred milliseconds is reported the second way; that is the cost of
    /// drawing the line anywhere.
    /// </remarks>
    private static readonly TimeSpan StartSettle = TimeSpan.FromMilliseconds(250);

    /// <summary>
    /// How many lines of the child's error output are kept for the post-mortem.
    /// </summary>
    /// <remarks>
    /// Bounded on purpose. The point is to answer "why did it die" with the sentence the
    /// tool itself wrote, not to become a log pipeline: an unbounded buffer in a process
    /// that runs for weeks is a memory leak with a good excuse.
    /// </remarks>
    private const int KeptErrorLines = 10;

    private readonly ServiceHostArguments _arguments;
    private readonly IHostApplicationLifetime _lifetime;
    private readonly ILogger<ChildProcessSupervisor> _logger;
    private readonly FileLoggerProvider? _file;
    private readonly Queue<string> _recentErrors = new(KeptErrorLines);
    private readonly Lock _recentErrorsGate = new();

    /// <summary>How long a child that has already ended may take to deliver its last words.</summary>
    /// <remarks>Bounded, because a worker it left behind can hold the pipe open for good.</remarks>
    private static readonly TimeSpan ErrorDrain = TimeSpan.FromSeconds(2);

    /// <summary>
    /// How long a command has to have worked before it is started again (CR-78). One that ends sooner
    /// would only fail again, and the user is told instead.
    /// </summary>
    public static readonly TimeSpan WorkedFor = TimeSpan.FromSeconds(10);

    /// <summary>A command holds no data that has to be written, and people wait for it to stop.</summary>
    public static readonly TimeSpan CommandGrace = TimeSpan.FromSeconds(6);

    private TimeSpan Grace => _arguments.IsCommand ? CommandGrace : StopGrace;

    private Process? _child;
    private bool _stopCanBeRequested;

    /// <summary>
    /// The job the child is assigned to, so a killed host takes the child down with it (CR-37).
    /// </summary>
    /// <remarks>
    /// Held for the supervisor's whole life, because closing its handle is what triggers the
    /// kill and the child must outlive nothing but the host. Null when the platform would not
    /// give one, which is a degradation the caller is warned about rather than a failure.
    /// </remarks>
    private JobObject? _job;

    /// <summary>Whether this process is in the job too, and every child it starts with it.</summary>
    private bool _hostIsInJob;

    /// <summary>Creates a supervisor for one child process.</summary>
    /// <param name="arguments">What to run, with what, and where.</param>
    /// <param name="lifetime">Used to stop the service when the child dies unasked.</param>
    /// <param name="logger">Where the account of what happened is written.</param>
    /// <param name="file">Where the child's own error output is kept, when there is a file for it.</param>
    public ChildProcessSupervisor(
        ServiceHostArguments arguments,
        IHostApplicationLifetime lifetime,
        ILogger<ChildProcessSupervisor> logger,
        FileLoggerProvider? file = null)
    {
        _file = file;
        _arguments = arguments;
        _lifetime = lifetime;
        _logger = logger;
    }

    /// <summary>Starts the child, and fails the service start if it cannot be started.</summary>
    /// <param name="cancellationToken">Cancelled if the start is abandoned.</param>
    /// <remarks>
    /// <para>
    /// <b>The child is started here and not in <see cref="ExecuteAsync"/>, and that is the
    /// answer to "report started only once the child is running".</b> The host awaits this
    /// method for every hosted service before the application is announced as started, and
    /// the Windows service lifetime reports Running only after that — so a child that
    /// cannot be started fails the service start, which is what the SCM needs to be told.
    /// </para>
    /// <para>
    /// The obvious placement — starting at the top of <see cref="ExecuteAsync"/>, before its
    /// first <c>await</c> — was tried first and is wrong, and only running it showed why:
    /// the host does not surface a background service's failure through the start. It logs
    /// "BackgroundService failed" and stops the application <i>after</i> reporting a
    /// successful start, so a service whose child never ran would have been reported to the
    /// SCM as started and then stopped. That is precisely the screen-that-lies failure this
    /// image exists to prevent, so the start is stated explicitly here rather than left to
    /// depend on the internal ordering of a base class.
    /// </para>
    /// </remarks>
    public override Task StartAsync(CancellationToken cancellationToken)
    {
        _child = Start();

        return base.StartAsync(cancellationToken);
    }

    /// <summary>
    /// Waits for either a stop request or the child's own exit, and handles whichever
    /// arrives.
    /// </summary>
    /// <param name="stoppingToken">Cancelled when the service is asked to stop.</param>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var child = _child!;

        while (true)
        {
            var since = System.Diagnostics.Stopwatch.StartNew();

            try
            {
                await child.WaitForExitAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                RelayStop(child);
                return;
            }

            if (!_arguments.IsCommand || since.Elapsed < WorkedFor ||
                _lifetime.ApplicationStopping.IsCancellationRequested || stoppingToken.IsCancellationRequested)
            {
                break;
            }

            // A worker ends by itself to take up new code, and a tool crashes. Neither is the end of it.
            _logger.LogWarning("The command ended with code {ExitCode} and is started again.", child.ExitCode);

            try
            {
                child.Dispose();
                _child = child = Launch();
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                _logger.LogError(ex, "The command could not be started again.");
                Environment.ExitCode = ServiceHostExitCode.ChildExited;
                _lifetime.StopApplication();
                return;
            }
        }

        if (_lifetime.ApplicationStopping.IsCancellationRequested || stoppingToken.IsCancellationRequested)
        {
            // The child exited in the window between a stop beginning and this wait
            // observing it. That is a stop, not a failure, and the difference matters:
            // reporting it as an unexpected exit would hand the SCM a non-zero exit code —
            // and therefore run whatever recovery action is configured — for a stop the
            // user asked for. ApplicationStopping is asked rather than only the token
            // because the token is cancelled several steps later in a shutdown, and the
            // window between the two is exactly where a well-behaved child exits.
            RelayStop(child);
            return;
        }

        ReportUnexpectedExit(child);
    }

    /// <summary>Releases the child process handle and the job that held it.</summary>
    /// <remarks>
    /// The job is left to the kernel when this process is in it, because closing its last handle
    /// ends every member: this process would be killed in the middle of its own shutdown, and
    /// report that instead of its exit code. Otherwise it is closed here, after the stop relay
    /// has already ended the child (CR-37).
    /// </remarks>
    public override void Dispose()
    {
        _child?.Dispose();

        if (!_hostIsInJob)
        {
            _job?.Dispose();
        }

        base.Dispose();
    }

    /// <inheritdoc />
    /// <remarks>
    /// The child has ended when the base returns, asked or not. The programs it started may not
    /// have: a worker holds the port its parent opened, and Windows ends it only some time after this
    /// host. Stop was then answered while the port was still taken, and the next start found it so.
    /// </remarks>
    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        // Held by handle from here on: one that is just ending has already left the job's list.
        var descendants = new Dictionary<int, Process>();
        Collect(descendants);

        try
        {
            await base.StopAsync(cancellationToken).ConfigureAwait(false);
            EndDescendants(descendants);
        }
        finally
        {
            foreach (var process in descendants.Values)
            {
                process.Dispose();
            }
        }
    }

    private void EndDescendants(Dictionary<int, Process> descendants)
    {
        var waited = Stopwatch.StartNew();
        var isTerminating = false;

        while (true)
        {
            Collect(descendants);

            var left = descendants.Values.Where(process => !process.HasExited).ToArray();

            if (left.Length == 0)
            {
                return;
            }

            if (waited.Elapsed > LeftoverWait)
            {
                if (isTerminating)
                {
                    _logger.LogError(
                        "{Count} program(s) that '{Executable}' started could not be ended and may still hold its port.",
                        left.Length,
                        _arguments.ChildExecutablePath);
                    return;
                }

                _logger.LogInformation(
                    "'{Executable}' has ended and left {Count} program(s) running; terminating them.",
                    _arguments.ChildExecutablePath,
                    left.Length);
                isTerminating = true;
                waited.Restart();
            }

            if (isTerminating)
            {
                foreach (var process in left)
                {
                    try
                    {
                        process.Kill();
                    }
                    catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
                    {
                        // It ended in between, or Windows refuses. The next look tells which.
                    }
                }
            }

            left[0].WaitForExit(50);
        }
    }

    /// <summary>Adds what is in the job now, except this host.</summary>
    private void Collect(Dictionary<int, Process> descendants)
    {
        foreach (var id in _job?.ProcessIds() ?? [])
        {
            if (id == Environment.ProcessId || descendants.ContainsKey(id))
            {
                continue;
            }

            Process? process = null;

            try
            {
                process = Process.GetProcessById(id);

                if (_job!.Contains(process.Handle))
                {
                    descendants.Add(id, process);
                    continue;
                }
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                // Gone since the list was made.
            }

            process?.Dispose();
        }
    }

    private Process Start()
    {
        // Before the child, never after: the child inherits this console, and inheriting it
        // is what makes the stop event deliverable. See ConsoleSignal. Bounded rather than
        // awaited outright — see ConsoleAllocationTimeout — because CR-47 is exactly this
        // call blocking the service start it sits on.
        _stopCanBeRequested = TryEnsureConsoleWithinTimeout();

        if (!_stopCanBeRequested)
        {
            _logger.LogWarning(
                "No console could be attached to this process, so {Executable} cannot be asked to end and will be terminated outright when this service stops.",
                _arguments.ChildExecutablePath);
        }

        // A host that is killed rather than stopped runs none of the stop relay above; this is
        // what ends the child anyway, by the kernel closing the job's handle when the host dies
        // (CR-37). The host joins the job itself, before the child exists, because a child is
        // born into its parent's job. Assigning the child after starting it left a moment in
        // which a killed host orphaned it: 10 times in 40 when that moment was aimed at.
        _job = JobObject.TryCreate();

        using (var host = Process.GetCurrentProcess())
        {
            _hostIsInJob = _job?.TryAssign(host.Handle) ?? false;
        }

        if (_job is null)
        {
            _logger.LogWarning(
                "No Job Object could be created, so if this host is killed rather than stopped, {Executable} will be left running and holding its port.",
                _arguments.ChildExecutablePath);
        }

        return Launch();
    }

    private Process Launch()
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = _arguments.ChildExecutablePath,
            WorkingDirectory = _arguments.WorkingDirectory,
            UseShellExecute = false,

            // Deliberately false. CreateNoWindow means CREATE_NO_WINDOW, which gives the
            // child a console of its own — and a console of its own is a console this host
            // cannot send a stop event to. There is no window to suppress in a service in
            // any case; session 0 has no desktop to draw one on.
            CreateNoWindow = false,

            // Error output only. A server's standard output is a log stream, and forwarding
            // it would make this host a logging product; its error output is where the
            // sentence explaining a fatal failure is written, and that sentence is the
            // difference between an event log entry that says "exit code 1" and one that
            // says why.
            RedirectStandardError = true,

            // A command has no log of its own, so all it says is kept. Its input stays open and silent:
            // some tools take the end of it for a request to end.
            RedirectStandardOutput = _arguments.IsCommand,
            RedirectStandardInput = _arguments.IsCommand,
        };

        if (_arguments.IsCommand)
        {
            startInfo.StandardOutputEncoding = startInfo.StandardErrorEncoding = System.Text.Encoding.UTF8;
        }

        // The declared environment (CR-42), applied before the child starts and taken only
        // from the image path the registration wrote. ProcessStartInfo.Environment begins as a
        // copy of this host's own block, so the child inherits what a service normally would
        // and these override or add to it — which is the whole point for php-cgi, whose
        // request-recycle count is an environment variable and nothing else. Nothing here reads
        // an ambient variable to decide what to set; the map is the registration's alone.
        foreach (var (name, value) in _arguments.Environment)
        {
            startInfo.Environment[name] = value;
        }

        if (_arguments.IsCommand)
        {
            // As it was typed. The command prompt has rules of its own for quotes, and separate
            // arguments would be quoted by others.
            startInfo.Arguments = string.Join(' ', _arguments.ChildArguments);
        }
        else
        {
            foreach (var argument in _arguments.ChildArguments)
            {
                startInfo.ArgumentList.Add(argument);
            }
        }

        var child = new Process { StartInfo = startInfo, EnableRaisingEvents = true };
        child.ErrorDataReceived += RememberError;

        child.Start();

        // Only when the host could not join: assigned as soon as possible, before the child
        // spawns workers the job would not own. Failure is reported, not fatal: the child is
        // running, and what is lost is only the guarantee that a killed host would take it down.
        if (_job is not null && !_hostIsInJob && !_job.TryAssign(child.Handle))
        {
            _logger.LogWarning(
                "{Executable} could not be assigned to the Job Object, so if this host is killed rather than stopped it will be left running and holding its port.",
                _arguments.ChildExecutablePath);
        }

        child.BeginErrorReadLine();

        if (_arguments.IsCommand)
        {
            child.OutputDataReceived += RememberError;
            child.BeginOutputReadLine();
        }

        if (child.WaitForExit((int)StartSettle.TotalMilliseconds))
        {
            // The wait above ends with the process and not with its error output, which
            // arrives on another thread. This one ends with both.
            child.WaitForExitAsync().Wait(ErrorDrain);

            // Thrown, not reported: this runs inside the service's start, and an exception
            // here is what turns it into a failed start rather than a start the SCM
            // believes in. The message is the whole diagnosis, so the child's own words go
            // in it.
            throw new InvalidOperationException(
                $"'{_arguments.ChildExecutablePath}' exited with code {child.ExitCode} within " +
                $"{StartSettle.TotalMilliseconds:F0} ms of being started, so it never ran. " +
                $"Its last error output was: {ErrorTail()}");
        }

        _logger.LogInformation(
            "Started '{Executable}' as process {ProcessId} in '{WorkingDirectory}'.",
            _arguments.ChildExecutablePath,
            child.Id,
            _arguments.WorkingDirectory);

        return child;
    }

    /// <summary>
    /// Attempts <see cref="ConsoleSignal.TryEnsureConsole"/> without letting it block the
    /// service start it runs inside (CR-47).
    /// </summary>
    /// <remarks>
    /// The attempt runs on a pooled thread so that a call which never returns — the Session 0
    /// case — never prevents this method from returning. A wait with no bound would defeat the
    /// point; a plain timed wait on the calling thread would not, either, since the thing being
    /// waited on is the same call that can hang, so it has to be the task's completion, not the
    /// call itself, that is bounded here.
    /// </remarks>
    private bool TryEnsureConsoleWithinTimeout()
    {
        var attempt = Task.Run(ConsoleSignal.TryEnsureConsole);

        if (attempt.Wait(ConsoleAllocationTimeout))
        {
            return attempt.Result;
        }

        _logger.LogWarning(
            "No console was obtained within {Timeout}, so this service is starting {Executable} without waiting " +
            "any further for one. This is expected where nobody is signed in — Session 0 has no " +
            "interactive window station for a console to attach to — and is not a fault in the tool itself.",
            ConsoleAllocationTimeout,
            _arguments.ChildExecutablePath);

        return false;
    }

    /// <summary>
    /// The stop relay: ask, wait a bounded time, then terminate. See
    /// <see cref="StopGrace"/> for why both halves are necessary.
    /// </summary>
    private void RelayStop(Process child)
    {
        if (child.HasExited)
        {
            _logger.LogInformation("Stop requested; '{Executable}' had already exited.", _arguments.ChildExecutablePath);
            return;
        }

        _logger.LogInformation(
            "Stop requested; asking '{Executable}' (process {ProcessId}) to end, and waiting up to {Grace}.",
            _arguments.ChildExecutablePath,
            child.Id,
            Grace);

        if (_arguments.IsCommand)
        {
            // The command prompt asks whether to end a batch file, such as npm, and waits for an answer.
            // The end of its input is one.
            try
            {
                child.StandardInput.Close();
            }
            catch (System.IO.IOException)
            {
            }
        }

        var asked = _stopCanBeRequested && ConsoleSignal.TryRequestStop();

        if (!asked)
        {
            _logger.LogWarning(
                "A stop event could not be delivered to '{Executable}'; it will be terminated instead.",
                _arguments.ChildExecutablePath);
        }
        else if (child.WaitForExit((int)Grace.TotalMilliseconds))
        {
            _logger.LogInformation(
                "'{Executable}' ended on request with code {ExitCode}.",
                _arguments.ChildExecutablePath,
                child.ExitCode);
            return;
        }
        else
        {
            _logger.LogWarning(
                "'{Executable}' did not end within {Grace}; terminating it and its descendants. Data it had not yet written is lost, and that is the deliberate trade against leaving this service stuck in Stopping.",
                _arguments.ChildExecutablePath,
                Grace);
        }

        Terminate(child);
    }

    private void Terminate(Process child)
    {
        try
        {
            // The whole tree. A tool that spawned workers — php-cgi does — leaves them
            // holding the port when only the parent is killed, and the next start then
            // fails for a reason that has nothing to do with the next start.
            child.Kill(entireProcessTree: true);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or AggregateException)
        {
            _logger.LogError(
                ex,
                "'{Executable}' could not be terminated. It may still be running after this service reports itself stopped.",
                _arguments.ChildExecutablePath);
            return;
        }

        if (child.WaitForExit((int)TerminationWait.TotalMilliseconds))
        {
            _logger.LogInformation("'{Executable}' was terminated.", _arguments.ChildExecutablePath);
        }
        else
        {
            _logger.LogError(
                "'{Executable}' was not confirmed dead within {Wait} of being terminated. It may still be running after this service reports itself stopped.",
                _arguments.ChildExecutablePath,
                TerminationWait);
        }
    }

    /// <summary>
    /// The child died without being asked to. The service stops itself.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Chosen: stop the service. Not: restart the child.</b> Two reasons, and the first
    /// is the one CR-34 point 4 states — a host that quietly restarts a crashing child
    /// keeps the service in Running while the tool crash-loops, so the Service Manager
    /// screen says "running" and the screen is lying. A service that died silently while
    /// the screen claims it is up is worse than one that never started, because the user
    /// spends their afternoon debugging their own project instead.
    /// </para>
    /// <para>
    /// The second reason is that Windows already has a restart policy, and it is better
    /// than one written here: the SCM's recovery actions, set on the service entry at
    /// registration time, visible in <c>services.msc</c>, with back-off, and the user's to
    /// change. A restart loop inside this host would be a second policy competing with
    /// that one, invisible to it, and it would render the SCM's own recovery configuration
    /// dead — it can only react to a host that fails, and this host would never fail.
    /// Stopping is what makes the SCM's policy work.
    /// </para>
    /// <para>
    /// <b>Left for whoever writes the registration verb:</b> those recovery actions are
    /// not configured by this image and cannot be. If a service should come back after a
    /// crash, that is a decision recorded in the service entry (CR-3), which is exactly
    /// where a user can see and undo it.
    /// </para>
    /// </remarks>
    private void ReportUnexpectedExit(Process child)
    {
        _logger.LogError(
            "'{Executable}' (process {ProcessId}) exited with code {ExitCode} without being asked to. This service is stopping so that the failure is visible rather than hidden behind a host that is still running. Its last error output was: {ErrorTail}",
            _arguments.ChildExecutablePath,
            child.Id,
            child.ExitCode,
            ErrorTail());

        // Read back by the entry point and returned as the process exit code, so the
        // failure survives the process that had it.
        Environment.ExitCode = ServiceHostExitCode.ChildExited;

        _lifetime.StopApplication();
    }

    private void RememberError(object sender, DataReceivedEventArgs e)
    {
        if (e.Data is null)
        {
            return;
        }

        _file?.WriteOutput(e.Data);

        lock (_recentErrorsGate)
        {
            if (_recentErrors.Count == KeptErrorLines)
            {
                _recentErrors.Dequeue();
            }

            _recentErrors.Enqueue(e.Data);
        }
    }

    private string ErrorTail()
    {
        lock (_recentErrorsGate)
        {
            return _recentErrors.Count == 0
                ? "(it wrote nothing to its error output)"
                : string.Join(" / ", _recentErrors);
        }
    }
}
