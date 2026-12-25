using System.Runtime.InteropServices;

namespace DevServer.App.Services.Interop;

/// <summary>
/// The Win32 surface <see cref="TrayIconService"/> needs and nothing more.
/// </summary>
/// <remarks>
/// <para>
/// P/Invoke rather than a NuGet package, by the owner's own instruction: a tray icon is a
/// well-documented ~150 lines of interop, and this project's culture in
/// <c>DevServer.Elevation</c> and <c>DevServer.ServiceHost</c> is minimal, justified
/// dependencies. It belongs in this application's own code.
/// </para>
/// <para>
/// <see cref="CreateHIcon"/> exists because Shell_NotifyIcon is a pure Win32 API — its
/// <c>NOTIFYICONDATAW.hIcon</c> field is a native <c>HICON</c>, which nothing in WPF
/// produces. The three status glyphs stay <c>DrawingImage</c> resources for
/// <c>Window.Icon</c> (a WPF <c>ImageSource</c> accepts one directly, no conversion); this
/// is the one seam where a vector resource has to become a native handle, and it happens by
/// rendering to an in-memory <c>RenderTargetBitmap</c> and handing GDI the raw pixels —
/// never by pre-baking per-state icon files, which is the "no rasterization needed for live
/// use" the icon resource dictionary's remarks describe.
/// </para>
/// </remarks>
internal static class TrayIconNativeMethods
{
    public const int NIM_ADD = 0x00000000;
    public const int NIM_MODIFY = 0x00000001;
    public const int NIM_DELETE = 0x00000002;

    public const int NIF_MESSAGE = 0x00000001;
    public const int NIF_ICON = 0x00000002;
    public const int NIF_TIP = 0x00000004;
    public const int NIF_INFO = 0x00000010;

    /// <summary>The sign beside a notification, and that it waits while the user wants none.</summary>
    public const int NIIF_WARNING = 0x00000002;
    public const int NIIF_RESPECT_QUIET_TIME = 0x00000080;

    /// <summary>The message the shell sends for a click on the icon.</summary>
    public const int WM_TRAYICON_CALLBACK = 0x8000 + 1;

    /// <summary>What the callback carries: the mouse message, in the low half of its second value.</summary>
    public const int WM_LBUTTONUP = 0x0202;
    public const int WM_RBUTTONUP = 0x0205;

    /// <summary>The same for a press on the notification itself.</summary>
    public const int NIN_BALLOONUSERCLICK = 0x0405;

    /// <summary>The message Explorer sends every window when its taskbar is made again, without the icons.</summary>
    [DllImport("user32.dll", EntryPoint = "RegisterWindowMessageW", CharSet = CharSet.Unicode)]
    public static extern int RegisterWindowMessage(string name);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetForegroundWindow(IntPtr window);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct NOTIFYICONDATAW
    {
        public int cbSize;
        public IntPtr hWnd;
        public int uID;
        public int uFlags;
        public int uCallbackMessage;
        public IntPtr hIcon;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string szTip;

        public int dwState;
        public int dwStateMask;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string szInfo;

        public int uVersion;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string szInfoTitle;

        public int dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ICONINFO
    {
        public bool fIcon;
        public int xHotspot;
        public int yHotspot;
        public IntPtr hbmMask;
        public IntPtr hbmColor;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern bool Shell_NotifyIconW(int dwMessage, ref NOTIFYICONDATAW data);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateBitmap(int width, int height, uint planes, uint bitCount, byte[] pixels);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr handle);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr CreateIconIndirect(ref ICONINFO icon);

    [DllImport("user32.dll")]
    public static extern bool DestroyIcon(IntPtr handle);

    /// <summary>
    /// Builds a native alpha icon from premultiplied BGRA pixels, top-down, one 4-byte word
    /// per pixel — exactly what a WPF <c>RenderTargetBitmap</c> rendered as
    /// <c>PixelFormats.Pbgra32</c> already produces, so the caller copies pixels straight in
    /// with no channel reordering.
    /// </summary>
    /// <remarks>
    /// The mask bitmap is a fully zeroed 1bpp bitmap (every pixel "opaque"): a 32bpp colour
    /// bitmap with its own alpha channel is the documented way to give <c>CreateIconIndirect</c>
    /// a real alpha-blended icon since Windows XP, and the monochrome mask still has to exist
    /// and be well-formed for the call to succeed — its content stops mattering once the
    /// colour bitmap carries alpha.
    /// </remarks>
    public static IntPtr CreateHIcon(byte[] premultipliedBgra, int width, int height)
    {
        ArgumentNullException.ThrowIfNull(premultipliedBgra);

        if (premultipliedBgra.Length != width * height * 4)
        {
            throw new ArgumentException(
                "Pixel buffer length does not match a 32bpp BGRA image of the given size.",
                nameof(premultipliedBgra));
        }

        var maskStride = ((width + 15) / 16) * 2;
        var mask = new byte[maskStride * height];

        var colorBitmap = CreateBitmap(width, height, 1, 32, premultipliedBgra);
        var maskBitmap = CreateBitmap(width, height, 1, 1, mask);

        try
        {
            var info = new ICONINFO
            {
                fIcon = true,
                xHotspot = 0,
                yHotspot = 0,
                hbmMask = maskBitmap,
                hbmColor = colorBitmap,
            };

            var icon = CreateIconIndirect(ref info);

            return icon == IntPtr.Zero
                ? throw new InvalidOperationException(
                    $"CreateIconIndirect failed (Win32 error {Marshal.GetLastWin32Error()}).")
                : icon;
        }
        finally
        {
            // CreateIconIndirect copies both bitmaps into the icon it returns; the sources
            // are never needed again and leaking them would be two GDI handles per icon
            // rebuild.
            if (colorBitmap != IntPtr.Zero)
            {
                DeleteObject(colorBitmap);
            }

            if (maskBitmap != IntPtr.Zero)
            {
                DeleteObject(maskBitmap);
            }
        }
    }
}
