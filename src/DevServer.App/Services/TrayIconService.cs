using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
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
/// <para>
/// <b>The icon belongs to a window of its own that is never shown.</b> Windows sends the clicks to the window an icon
/// was added with, and takes the icon away with it. The window the user sees is replaced when the language changes.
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
    private int _taskbarCreated;
    private HwndSource? _source;

    /// <summary>What it shows now, to be shown again when Explorer comes back without it.</summary>
    private IntPtr _shownIcon;
    private string _shownTooltip = string.Empty;

    public TrayIconService(IServiceHealthWatcher health, Dispatcher dispatcher, ILogger<TrayIconService> log)
    {
        _health = health;
        _dispatcher = dispatcher;
        _log = log;
    }

    /// <summary>The window the user sees at this moment. Asked at each click, because it is replaced now and then.</summary>
    internal Func<Window?> Shown { get; init; } = () => Application.Current?.MainWindow;

    /// <summary>How that window is brought forward.</summary>
    internal Action<Window> Show { get; init; } = ShowWindow;

    public void Start()
    {
        if (_added)
        {
            return;
        }

        if (Application.Current is null)
        {
            // No resources to draw the icon from. Happens only outside a running application
            // (a test host), never on the path App.xaml.cs actually calls this from.
            _log.LogWarning("Tray icon was not started: no application was available");
            return;
        }

        Listen();

        _okIcon = TrayIconNativeMethods.CreateHIcon(RasterizePremultipliedBgra("Icon.Ok"), IconPixelSize, IconPixelSize);
        _problemIcon = TrayIconNativeMethods.CreateHIcon(RasterizePremultipliedBgra("Icon.Problem"), IconPixelSize, IconPixelSize);

        Add(_okIcon, Strings.Tray_Tooltip_Ok);
        SetWindowIcon("Icon.Ok");

        _health.HealthChanged += OnHealthChanged;
        _health.Start();
    }

    public void Refresh()
    {
        if (_source is not null)
        {
            Apply(_health.Current);
        }
    }

    /// <summary>Makes the window that the clicks are sent to.</summary>
    /// <remarks>
    /// Not one of the kind that only gets messages: Explorer tells every window at the top that the taskbar was made
    /// again, and those are left out.
    /// </remarks>
    internal IntPtr Listen()
    {
        _taskbarCreated = TrayIconNativeMethods.RegisterWindowMessage("TaskbarCreated");
        _source = new HwndSource(new HwndSourceParameters("DevServer tray icon", 0, 0) { WindowStyle = 0 });
        _source.AddHook(OnMessage);
        _hwnd = _source.Handle;

        return _hwnd;
    }

    public void Stop()
    {
        _health.HealthChanged -= OnHealthChanged;

        if (_added && !Remove())
        {
            _log.LogWarning("The tray icon could not be removed cleanly (Shell_NotifyIcon NIM_DELETE failed)");
        }

        _added = false;

        // After the icon: Windows would take it away with the window, and Explorer would show it until the next look.
        _source?.Dispose();
        _source = null;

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

    /// <summary>What a message to the icon asks for.</summary>
    internal enum TrayRequest
    {
        None,
        Open,
        Menu,
    }

    /// <summary>A click opens the window, and the right button opens the menu, as with every icon there.</summary>
    internal static TrayRequest Read(int mouseMessage) => (mouseMessage & 0xFFFF) switch
    {
        TrayIconNativeMethods.WM_LBUTTONUP => TrayRequest.Open,
        TrayIconNativeMethods.WM_RBUTTONUP => TrayRequest.Menu,
        _ => TrayRequest.None,
    };

    /// <summary>Restored before it is brought forward: a minimized window ignores the second alone.</summary>
    internal static void ShowWindow(Window window)
    {
        if (window.WindowState == WindowState.Minimized)
        {
            // To what it was, which may be the whole screen.
            SystemCommands.RestoreWindow(window);
        }

        window.Activate();
    }

    private IntPtr OnMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message == TrayIconNativeMethods.WM_TRAYICON_CALLBACK)
        {
            handled = true;

            switch (Read(unchecked((int)lParam.ToInt64())))
            {
                case TrayRequest.Open:
                    Open();
                    break;

                case TrayRequest.Menu:
                    OpenMenu();
                    break;
            }
        }
        else if (message == _taskbarCreated && _taskbarCreated != 0)
        {
            // Explorer was started again and has forgotten every icon. It says the same when only the scale of
            // the screen changed, and then the icon is still there and could not be added a second time.
            Remove();
            Add(_shownIcon, _shownTooltip);
        }

        return IntPtr.Zero;
    }

    private void Open()
    {
        if (Shown() is { } window)
        {
            Show(window);
        }
    }

    private void OpenMenu()
    {
        // Or a click anywhere else would not close it.
        TrayIconNativeMethods.SetForegroundWindow(_hwnd);
        Menu().IsOpen = true;
    }

    /// <summary>Made each time it is opened, so that it is in the language of that moment.</summary>
    internal ContextMenu Menu()
    {
        var open = new MenuItem { Header = Strings.Tray_Open, FontWeight = FontWeights.SemiBold };
        open.Click += (_, _) => Open();

        // As the cross of the window does it: the servers go on, and work in progress is asked about.
        var quit = new MenuItem { Header = Strings.Tray_Quit };
        quit.Click += (_, _) => Shown()?.Close();

        return new ContextMenu
        {
            Placement = PlacementMode.MousePoint,
            FlowDirection = Strings.Display.TextInfo.IsRightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight,
            Items = { open, new Separator(), quit },
        };
    }

    private void SetWindowIcon(string resourceKey)
    {
        if (Shown() is { } window && Application.Current?.Resources[resourceKey] is ImageSource source)
        {
            window.Icon = source;
        }
    }

    private bool Remove()
    {
        var data = new TrayIconNativeMethods.NOTIFYICONDATAW
        {
            cbSize = System.Runtime.InteropServices.Marshal.SizeOf<TrayIconNativeMethods.NOTIFYICONDATAW>(),
            hWnd = _hwnd,
            uID = TrayIconId,
        };

        return TrayIconNativeMethods.Shell_NotifyIconW(TrayIconNativeMethods.NIM_DELETE, ref data);
    }

    private void Add(IntPtr icon, string tooltip)
    {
        (_shownIcon, _shownTooltip) = (icon, tooltip);

        var data = new TrayIconNativeMethods.NOTIFYICONDATAW
        {
            cbSize = System.Runtime.InteropServices.Marshal.SizeOf<TrayIconNativeMethods.NOTIFYICONDATAW>(),
            hWnd = _hwnd,
            uID = TrayIconId,
            uFlags = TrayIconNativeMethods.NIF_ICON | TrayIconNativeMethods.NIF_TIP | TrayIconNativeMethods.NIF_MESSAGE,
            uCallbackMessage = TrayIconNativeMethods.WM_TRAYICON_CALLBACK,
            hIcon = icon,
            szTip = tooltip,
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
        (_shownIcon, _shownTooltip) = (icon, tooltip);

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

        SetWindowIcon(resourceKey);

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
