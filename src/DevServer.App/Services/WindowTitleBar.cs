using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using DevServer.Core.Configuration;

namespace DevServer.App.Services;

/// <summary>
/// Puts a window's title bar into the same theme as the window beneath it.
/// </summary>
/// <remarks>
/// <para>
/// The title bar is not WPF's to draw. It belongs to the desktop window manager, so a
/// resource dictionary cannot reach it: an application can theme every pixel it renders and
/// still open a bright caption bar above a dark window. It is the single most visible way a
/// WPF application announces that it is not a Windows 11 application, and there is no
/// managed API for it — only the DWM attribute below.
/// </para>
/// <para>
/// Best-effort by design. The attribute is unsupported before Windows 10 1809, changed
/// number in 20H1, and is simply ignored by any build that does not know it — so a failure
/// here means the caption bar keeps the system's own colour, which is exactly what happened
/// before this existed. Nothing the user asked for fails, so nothing is thrown; a machine
/// old enough to refuse it would otherwise raise on every theme change.
/// </para>
/// </remarks>
internal static class WindowTitleBar
{
    /// <summary>The 20H1-and-later attribute number.</summary>
    private const int UseImmersiveDarkMode = 20;

    /// <summary>The number the same attribute carried in Windows 10 1809 through 1909.</summary>
    private const int UseImmersiveDarkModeBefore20H1 = 19;

    [DllImport("dwmapi.dll", SetLastError = true)]
    private static extern int DwmSetWindowAttribute(
        IntPtr hwnd, int attribute, ref int value, int size);

    /// <summary>
    /// Applies <paramref name="theme"/> to <paramref name="window"/>'s caption bar, now if
    /// the window already has a handle and at the moment it gets one if it does not.
    /// </summary>
    /// <remarks>
    /// A window constructed but not yet shown has no HWND, and a window is themed in its
    /// constructor — before it is shown — so the deferred path is the normal one rather than
    /// the edge case. Subscribed once and released on the first call, because
    /// <see cref="Window.SourceInitialized"/> fires once per window and a handler left on it
    /// would keep this alive for the window's lifetime for nothing.
    /// </remarks>
    public static void Apply(Window window, AppTheme theme)
    {
        ArgumentNullException.ThrowIfNull(window);

        var handle = new WindowInteropHelper(window).Handle;

        if (handle != IntPtr.Zero)
        {
            Set(handle, theme);
            return;
        }

        window.SourceInitialized += OnSourceInitialized;

        void OnSourceInitialized(object? sender, EventArgs e)
        {
            window.SourceInitialized -= OnSourceInitialized;
            Set(new WindowInteropHelper(window).Handle, theme);
        }
    }

    private static void Set(IntPtr handle, AppTheme theme)
    {
        if (handle == IntPtr.Zero)
        {
            return;
        }

        var dark = theme == AppTheme.Dark ? 1 : 0;

        if (DwmSetWindowAttribute(handle, UseImmersiveDarkMode, ref dark, sizeof(int)) != 0)
        {
            DwmSetWindowAttribute(handle, UseImmersiveDarkModeBefore20H1, ref dark, sizeof(int));
        }
    }
}
