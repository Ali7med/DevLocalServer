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
/// <b>Making room takes three steps, and leaving one out is worse than not asking at
/// all.</b> The window has to stop painting its client area (the WPF Background), the
/// composition target under it has to stop painting opaque black, and — the step that is
/// easy to miss because the other two look sufficient — the frame has to be extended across
/// the client area. Without that last one the compositor draws the material only where it
/// already owns pixels, which is the caption: the title bar picks up the wallpaper tint, the
/// client area is left transparent over nothing, and transparent over nothing is black. A
/// window in that state looks like it has a black panel in it rather than like an API that
/// did not work, which is exactly how it was found.
/// </para>
/// <para>
/// <b>Every step can fail, and failing is normal.</b> The attribute is unknown before
/// Windows 11 22H2 and the whole family is unknown on Windows 10. So this reports whether it
/// worked and never throws, and the caller keeps an opaque surface underneath for the answer
/// to be no. Transparency effects switched off is not one of the failures: the compositor
/// accepts the ask and draws a flat themed colour instead of the wallpaper, which is the
/// right answer to that accessibility choice and still an opaque surface.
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

    [DllImport("dwmapi.dll", SetLastError = true)]
    private static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref Margins margins);

    /// <summary>
    /// How far the frame reaches into the client area on each edge.
    /// </summary>
    /// <remarks>
    /// A negative value on every edge is the documented "sheet of glass": rather than a
    /// border of a stated thickness, the frame covers the client area entirely. That is what
    /// is wanted here — the whole window is a surface the compositor may draw the material
    /// on, and what the application paints on top decides how much of it shows.
    /// </remarks>
    [StructLayout(LayoutKind.Sequential)]
    private struct Margins
    {
        public int Left;
        public int Right;
        public int Top;
        public int Bottom;
    }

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

        // The client area, handed to the compositor. Asked for first: if this is refused
        // there is no point asking for a material to draw on a surface that will not exist,
        // and the caller is better off with the opaque rail it already has.
        var sheetOfGlass = new Margins { Left = -1, Right = -1, Top = -1, Bottom = -1 };
        if (DwmExtendFrameIntoClientArea(handle, ref sheetOfGlass) != 0)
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
        // rather than a transparent one.
        if (PresentationSource.FromVisual(window) is HwndSource source && source.CompositionTarget is { } target)
        {
            target.BackgroundColor = Colors.Transparent;
        }

        window.Background = Brushes.Transparent;
        return true;
    }
}
