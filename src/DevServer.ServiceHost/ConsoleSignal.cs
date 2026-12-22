using System;
using System.Runtime.InteropServices;

namespace DevServer.ServiceHost;

/// <summary>
/// The only tool-agnostic way to ask a Windows console program to end: a console control
/// event.
/// </summary>
/// <remarks>
/// <para>
/// <b>Why this and not something friendlier.</b> Windows has no general "please stop" for
/// an arbitrary process. <c>CloseMainWindow</c> only reaches a program with a window, and
/// a web server started by a service has none. Every tool-specific alternative —
/// <c>nginx -s quit</c>, <c>mysqladmin shutdown</c>, a PID file, a control port — is a fact
/// about one tool, and CR-34 chose one image precisely so that no such fact could ever
/// enter it. A console control event is what is left, and it is what every console program
/// on Windows already understands, including the ones that do nothing with it but die.
/// </para>
/// <para>
/// <b>Why the host allocates a console.</b> A service has none, and a control event can
/// only be sent to processes attached to the caller's console. So the host attaches one
/// before starting the child, the child inherits it, and the event reaches the child and
/// everything the child spawned — which matters for tools such as <c>php-cgi</c> that run
/// a pool of workers. The console is invisible: a service runs in session 0 with no
/// interactive desktop, so nothing is drawn anywhere.
/// </para>
/// <para>
/// <b>The signal is sent to process group 0</b> — every process on this console, which
/// includes this host. So the host first tells Windows to ignore it here, and leaves that in
/// place: the event arrives on another thread, and this process only has its own exit left.
/// It is never set before the child starts, because a child inherits it and could then not
/// be asked to stop at all.
/// </para>
/// <para>
/// <b>CTRL_C rather than CTRL_BREAK</b>, changed 2026-12-22 after watching both. BREAK looks
/// like the deliberate one and is not: Apache restarts on it, so it never stopped and was
/// killed. CTRL_C ends nginx, Apache, MariaDB and MySQL cleanly; MySQL also needs the two
/// options its declaration carries.
/// </para>
/// <para>
/// <b>One consequence, admitted rather than hidden:</b> group 0 is the console, not the
/// child. Run as a service the console holds nothing but this host and its child, so the
/// distinction is theoretical. Run by hand from a terminal the console is shared with the
/// shell that launched it, and the shell receives it as well. That is a property of
/// running a service host by hand, not something to design around — the fix would be to
/// give the child a console of its own, which is precisely what makes it unreachable.
/// </para>
/// <para>
/// <b>P/Invoke rather than a package.</b> Four kernel32 entry points, declared here and
/// nowhere else. Taking a dependency to avoid them would be the larger cost in an image
/// whose value is having almost none.
/// </para>
/// </remarks>
internal static partial class ConsoleSignal
{
    private const uint CtrlCEvent = 0;
    private const uint AllProcessesOnThisConsole = 0;

    /// <summary>
    /// Makes sure this process has a console, so that a stop event has somewhere to go.
    /// Call before starting the child, so the child inherits it.
    /// </summary>
    /// <returns>
    /// <see langword="true"/> when a console is available. <see langword="false"/> means
    /// the child cannot be asked to stop and will have to be terminated instead — a real
    /// degradation, and the caller says so rather than hiding it.
    /// </returns>
    internal static bool TryEnsureConsole()
    {
        // Whoever started this host may have passed on "ignore CTRL_C", and the child would
        // inherit it from here.
        SetConsoleCtrlHandler(IntPtr.Zero, add: false);

        // Run from a shell there is already one, shared with the shell, and allocating a
        // second fails.
        //
        // Asked with GetConsoleProcessList rather than GetConsoleWindow, which was the
        // first attempt and was wrong in a way only running it revealed: a console opened
        // through a pseudoconsole — every modern terminal, and the way this image is
        // exercised by hand — has no window, so GetConsoleWindow answers "no console" for a
        // process that has one, and the host then reported that it could not ask its child
        // to stop while it perfectly well could. GetConsoleProcessList answers about
        // attachment, which is the thing a control event actually depends on.
        uint firstAttachedProcess = 0;

        if (GetConsoleProcessList(ref firstAttachedProcess, 1) != 0)
        {
            return true;
        }

        return AllocConsole();
    }

    /// <summary>
    /// Asks every process on this console — the child and its descendants — to end.
    /// </summary>
    /// <returns>
    /// <see langword="true"/> when the event was delivered. Delivery is not agreement:
    /// a child is free to ignore it, which is why the caller waits a bounded time and then
    /// terminates.
    /// </returns>
    internal static bool TryRequestStop()
    {
        return SetConsoleCtrlHandler(IntPtr.Zero, add: true)
            && GenerateConsoleCtrlEvent(CtrlCEvent, AllProcessesOnThisConsole);
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AllocConsole();

    /// <summary>
    /// Zero when this process is attached to no console; otherwise the number of processes
    /// that share the one it is attached to.
    /// </summary>
    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial uint GetConsoleProcessList(ref uint processList, uint count);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetConsoleCtrlHandler(
        IntPtr handlerRoutine,
        [MarshalAs(UnmanagedType.Bool)] bool add);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GenerateConsoleCtrlEvent(uint controlEvent, uint processGroupId);
}
