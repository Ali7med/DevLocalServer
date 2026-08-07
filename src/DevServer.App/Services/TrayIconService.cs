using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DevServer.App.Resources;
using DevServer.App.Services.Interop;
using Microsoft.Extensions.Logging;

namespace DevServer.App.Services;

/// <summary>The realization of <see cref="ITrayIconService"/>.</summary>
/// <remarks>
/// <para>
/// <b>Marshalling follows <c>App.OnSettingsChanged</c>'s pattern exactly</b> — the same
/// <c>if (!Dispatcher.CheckAccess()) { Dispatcher.Invoke(...); return; }</c> shape, for the
/// same reason: <see cref="IServiceHealthWatcher.HealthChanged"/> is raised from a
/// background poll (`13`/App.xaml.cs's remarks record the exact defect this app already had
/// once from an off-thread settings handler touching the shell). <see cref="Dispatcher"/>
/// is resolved from the container rather than <c>Application.Current.Dispatcher</c> read
/// fresh each time, because it is already registered as a singleton instance for exactly
/// this purpose (<c>PresentationServiceRegistration</c>).
/// </para>
/// <para>
/// Both native icon handles are built once, at <see cref="Start"/>, from the vector
/// <c>Icon.Ok</c> / <c>Icon.Problem</c> resources — not rebuilt on every health change. A
/// health flip is common (a service restarting, a dependency coming up) and rebuilding a
/// GDI icon on every tick would be needless work for two images that never change shape.
/// </para>
/// </remarks>
internal sealed class TrayIconService : ITrayIconService
{
    /// <summary>
    /// Standard small-icon size. Large enough to keep the checkmark/exclamation legible at
    /// typical notification-area scaling, small enough that Windows never has to downscale
    /// it further than it would anyway.
    /// </summary>
    private const int IconPixelSize = 32;

    private const int TrayIconId = 1;

    private readonly IServiceHealthWatcher _health;
    private readonly Dispatcher _dispatcher;
    private readonly ILogger<TrayIconService> _log;

    private IntPtr _hwnd;
    private IntPtr _okIcon;
    private IntPtr _problemIcon;
    private bool _added;

    public TrayIconService(IServiceHealthWatcher health, Dispatcher dispatcher, ILogger<TrayIconService> log)
    {
        _health = health;
        _dispatcher = dispatcher;
        _log = log;
    }

    public void Start()
    {
        if (_added)
        {
            return;
        }

        var window = Application.Current?.MainWindow;

        if (window is null)
        {
            // No shell window: nothing to attach the tray entry's owning handle to, and
            // nowhere to set a taskbar icon. Happens only outside a running application
            // (a test host), never on the path App.xaml.cs actually calls this from.
            _log.LogWarning("Tray icon was not started: no main window was available");
            return;
        }

        _hwnd = new WindowInteropHelper(window).EnsureHandle();

        _okIcon = TrayIconNativeMethods.CreateHIcon(RasterizePremultipliedBgra("Icon.Ok"), IconPixelSize, IconPixelSize);
        _problemIcon = TrayIconNativeMethods.CreateHIcon(RasterizePremultipliedBgra("Icon.Problem"), IconPixelSize, IconPixelSize);

        var data = new TrayIconNativeMethods.NOTIFYICONDATAW
        {
            cbSize = System.Runtime.InteropServices.Marshal.SizeOf<TrayIconNativeMethods.NOTIFYICONDATAW>(),
            hWnd = _hwnd,
            uID = TrayIconId,
            uFlags = TrayIconNativeMethods.NIF_ICON | TrayIconNativeMethods.NIF_TIP | TrayIconNativeMethods.NIF_MESSAGE,
            uCallbackMessage = TrayIconNativeMethods.WM_TRAYICON_CALLBACK,
            hIcon = _okIcon,
            szTip = Strings.Tray_Tooltip_Ok,
        };

        _added = TrayIconNativeMethods.Shell_NotifyIconW(TrayIconNativeMethods.NIM_ADD, ref data);

        if (!_added)
        {
            _log.LogWarning("The tray icon could not be created (Shell_NotifyIcon NIM_ADD failed)");
        }
        else
        {
            _log.LogInformation("Tray icon created");
        }

        window.Icon = (ImageSource)Application.Current!.Resources["Icon.Ok"];

        _health.HealthChanged += OnHealthChanged;
        _health.Start();
    }

    public void Stop()
    {
        _health.HealthChanged -= OnHealthChanged;

        if (_added)
        {
            var data = new TrayIconNativeMethods.NOTIFYICONDATAW
            {
                cbSize = System.Runtime.InteropServices.Marshal.SizeOf<TrayIconNativeMethods.NOTIFYICONDATAW>(),
                hWnd = _hwnd,
                uID = TrayIconId,
            };

            if (!TrayIconNativeMethods.Shell_NotifyIconW(TrayIconNativeMethods.NIM_DELETE, ref data))
            {
                _log.LogWarning("The tray icon could not be removed cleanly (Shell_NotifyIcon NIM_DELETE failed)");
            }

            _added = false;
        }

        if (_okIcon != IntPtr.Zero)
        {
            TrayIconNativeMethods.DestroyIcon(_okIcon);
            _okIcon = IntPtr.Zero;
        }

        if (_problemIcon != IntPtr.Zero)
        {
            TrayIconNativeMethods.DestroyIcon(_problemIcon);
            _problemIcon = IntPtr.Zero;
        }
    }

    private void OnHealthChanged(object? sender, ServiceHealthSnapshot snapshot)
    {
        if (!_dispatcher.CheckAccess())
        {
            _dispatcher.Invoke(() => OnHealthChanged(sender, snapshot));
            return;
        }

        Apply(snapshot);
    }

    private void Apply(ServiceHealthSnapshot snapshot)
    {
        var icon = snapshot.IsHealthy ? _okIcon : _problemIcon;
        var resourceKey = snapshot.IsHealthy ? "Icon.Ok" : "Icon.Problem";
        var tooltip = BuildTooltip(snapshot);

        if (_added)
        {
            var data = new TrayIconNativeMethods.NOTIFYICONDATAW
            {
                cbSize = System.Runtime.InteropServices.Marshal.SizeOf<TrayIconNativeMethods.NOTIFYICONDATAW>(),
                hWnd = _hwnd,
                uID = TrayIconId,
                uFlags = TrayIconNativeMethods.NIF_ICON | TrayIconNativeMethods.NIF_TIP,
                hIcon = icon,
                szTip = tooltip,
            };

            if (!TrayIconNativeMethods.Shell_NotifyIconW(TrayIconNativeMethods.NIM_MODIFY, ref data))
            {
                _log.LogWarning("The tray icon could not be updated (Shell_NotifyIcon NIM_MODIFY failed)");
            }
        }

        if (Application.Current?.MainWindow is { } window && Application.Current.Resources[resourceKey] is ImageSource source)
        {
            window.Icon = source;
        }

        _log.LogInformation(
            "Tray icon set to {State} ({Tooltip})",
            snapshot.IsHealthy ? "OK" : "Problem",
            tooltip);
    }

    /// <summary>Internal rather than private so <c>ServiceHealthWatcherTests</c>'s sibling
    /// tray-tooltip tests can assert the exact sentence without a live Shell_NotifyIcon
    /// call behind it.</summary>
    internal static string BuildTooltip(ServiceHealthSnapshot snapshot)
    {
        if (snapshot.IsHealthy)
        {
            return Strings.Tray_Tooltip_Ok;
        }

        var reason = snapshot.Problem switch
        {
            ServiceHealthProblemKind.Terminated => Strings.Tray_Reason_Terminated,
            ServiceHealthProblemKind.Impaired => Strings.Tray_Reason_Impaired,
            _ => Strings.Tray_Reason_Impaired,
        };

        var tooltip = Strings.Format("Tray_Tooltip_Problem", snapshot.ServiceDisplayName, reason);

        // NOTIFYICONDATAW.szTip is a fixed 128-char (including terminator) buffer; trimmed
        // here rather than left for the marshaller to reject or the shell to truncate mid
        // word.
        return tooltip.Length > 127 ? tooltip[..127] : tooltip;
    }

    /// <summary>
    /// Renders a vector status icon to premultiplied BGRA pixels
    /// <see cref="TrayIconNativeMethods.CreateHIcon"/> can hand straight to GDI.
    /// </summary>
    private static byte[] RasterizePremultipliedBgra(string resourceKey)
    {
        var drawing = (ImageSource)Application.Current!.Resources[resourceKey];

        var visual = new DrawingVisual();
        using (var context = visual.RenderOpen())
        {
            context.DrawImage(drawing, new Rect(0, 0, IconPixelSize, IconPixelSize));
        }

        var bitmap = new RenderTargetBitmap(IconPixelSize, IconPixelSize, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);

        var stride = IconPixelSize * 4;
        var pixels = new byte[stride * IconPixelSize];
        bitmap.CopyPixels(pixels, stride, 0);

        return pixels;
    }
}
