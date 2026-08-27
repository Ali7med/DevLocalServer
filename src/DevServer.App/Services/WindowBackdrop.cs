using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace DevServer.App.Services;

/// <summary>
/// Asks the desktop window manager to draw the Windows 11 material behind a window.
/// </summary>
/// <remarks>
/// <para>
/// Mica is not a colour and not an opacity. It is a backdrop the compositor draws from the
/// desktop wallpaper — blurred almost to abstraction, tinted heavily toward the system
/// theme, and barely moving when the window does. An application cannot paint it, which is
/// why this is a P/Invoke and not a brush: the only thing this side can do is make room for
/// it and ask.
/// </para>
/// <para>
/// <b>Making room is the hard half.</b> A WPF window paints its own client area, and the
/// composition target under it paints opaque black by default — so a window that asks for a
/// backdrop without clearing both gets the backdrop drawn perfectly and then covered up.
/// Both are cleared here, together, and only when the ask succeeds.
/// </para>
/// <para>
/// <b>Every step can fail, and failing is normal.</b> The attribute is unknown before
/// Windows 11 22H2, the whole family is unknown on Windows 10, and a machine with
/// transparency effects switched off refuses it by policy — which is a user's accessibility
/// choice and not an error. So this reports whether it worked and never throws, and the
/// caller keeps an opaque surface underneath for the answer to be no.
/// </para>
/// </remarks>
internal static class WindowBackdrop
{
    /// <summary>Selects the system backdrop; Windows 11 22H2 (build 22621) and later.</summary>
    private const int SystemBackdropType = 38;

    /// <summary>The main-window material — Mica.</summary>
    private const int MainWindowBackdrop = 2;

    private static readonly Version FirstBuildWithBackdropType = new(10, 0, 22621);

    [DllImport("dwmapi.dll", SetLastError = true)]
    private static extern int DwmSetWindowAttribute(
        IntPtr hwnd, int attribute, ref int value, int size);

    /// <summary>
    /// Tries to put the system material behind <paramref name="window"/>, returning whether
    /// it took effect.
    /// </summary>
    /// <remarks>
    /// Must be called once the window has a handle. A caller that has not shown the window
    /// yet should wait for <see cref="Window.SourceInitialized"/> — there is nothing to ask
    /// about before then, and asking early fails silently rather than loudly.
    /// </remarks>
    public static bool TryApply(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);

        if (Environment.OSVersion.Version < FirstBuildWithBackdropType)
        {
            return false;
        }

        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero)
        {
            return false;
        }

        // The caption is deliberately not set here. WindowTitleBar owns that attribute, is
        // subscribed to SourceInitialized before this is, and is the thing ThemeService
        // re-runs when the theme changes — so setting it here too would be a second owner
        // of one piece of state, agreeing by luck until the day the two disagree. The
        // backdrop asks only for the backdrop.
        var backdrop = MainWindowBackdrop;
        if (DwmSetWindowAttribute(handle, SystemBackdropType, ref backdrop, sizeof(int)) != 0)
        {
            return false;
        }

        // The window's own painting, out of the way. WPF's composition target is opaque
        // black unless told otherwise, and it sits between the backdrop and everything this
        // application draws — so clearing the Background alone produces a black window
        // rather than a transparent one, which is the failure that makes this look like the
        // API did not work.
        if (PresentationSource.FromVisual(window) is HwndSource source && source.CompositionTarget is { } target)
        {
            target.BackgroundColor = Colors.Transparent;
        }

        window.Background = Brushes.Transparent;
        return true;
    }
}
