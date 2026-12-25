namespace DevServer.App.Services;

/// <summary>
/// Owns the taskbar-button icon and the native notification-area icon, and keeps both in
/// agreement with <see cref="IServiceHealthWatcher"/>.
/// </summary>
/// <remarks>
/// One service rather than two, because task #33 wires both surfaces to the same signal on
/// purpose: a tray icon that disagreed with the window's own taskbar button would be the
/// application contradicting itself about whether something is wrong.
/// </remarks>
public interface ITrayIconService
{
    /// <summary>
    /// Creates the tray icon and starts the health watcher. Called once, after the shell
    /// window exists, which gets the same icon.
    /// </summary>
    void Start();

    /// <summary>Whether the icon is there. A window that goes behind it while it is not could not be brought back.</summary>
    bool IsShown { get; }

    /// <summary>
    /// Shows the present state again, after the shell window was replaced and the language with it.
    /// </summary>
    void Refresh();

    /// <summary>
    /// Removes the tray icon. Must run before the process exits: <c>Shell_NotifyIcon</c>
    /// leaves a ghost entry in the notification area overflow until the next explorer.exe
    /// restart if <c>NIM_DELETE</c> is never sent. On the thread that started it, whose window it takes away.
    /// </summary>
    void Stop();
}
