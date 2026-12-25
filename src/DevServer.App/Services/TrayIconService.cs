using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DevServer.App.Resources;
using DevServer.App.Services.Interop;
using DevServer.App.ViewModels;
using DevServer.Core.Domain;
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

    private readonly Leaving? _leaving;
    private readonly TrayProjects? _projects;
    private readonly ProjectEditor? _editor;
    private readonly IDialogService? _dialogs;

    public TrayIconService(
        IServiceHealthWatcher health,
        Dispatcher dispatcher,
        ILogger<TrayIconService> log,
        Leaving? leaving = null,
        TrayProjects? projects = null,
        ProjectEditor? editor = null,
        IDialogService? dialogs = null)
    {
        _health = health;
        _dispatcher = dispatcher;
        _log = log;
        _leaving = leaving;
        _projects = projects;
        _editor = editor;
        _dialogs = dialogs;
    }

    /// <summary>
    /// How long the menu waits for what the projects are doing. It is read in a fraction of this; when something hangs,
    /// the rest of the menu is what the user needs.
    /// </summary>
    private static readonly TimeSpan MenuLimit = TimeSpan.FromSeconds(2);

    public bool IsShown => _added;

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
        _health.Ended += OnEnded;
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
        _health.Ended -= OnEnded;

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

        /// <summary>To the server the notification was about.</summary>
        Servers,
    }

    /// <summary>A click opens the window, and the right button opens the menu, as with every icon there.</summary>
    internal static TrayRequest Read(int mouseMessage) => (mouseMessage & 0xFFFF) switch
    {
        TrayIconNativeMethods.WM_LBUTTONUP => TrayRequest.Open,
        TrayIconNativeMethods.WM_RBUTTONUP => TrayRequest.Menu,
        TrayIconNativeMethods.NIN_BALLOONUSERCLICK => TrayRequest.Servers,
        _ => TrayRequest.None,
    };

    /// <summary>Restored before it is brought forward: a minimized window ignores the second alone.</summary>
    internal static void ShowWindow(Window window)
    {
        // It went behind the icon when it was closed.
        if (!window.IsVisible)
        {
            window.Show();
        }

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
                    _ = OpenMenuAsync();
                    break;

                case TrayRequest.Servers:
                    Open();
                    Shell?.ShowServers();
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

    /// <summary>What the window that is there now shows.</summary>
    private ShellViewModel? Shell => Shown()?.DataContext as ShellViewModel;

    private bool _isOpening;

    private async Task OpenMenuAsync()
    {
        if (_isOpening)
        {
            return;
        }

        _isOpening = true;

        try
        {
            var projects = await ProjectsAsync().ConfigureAwait(true);

            // Or a click anywhere else would not close it.
            TrayIconNativeMethods.SetForegroundWindow(_hwnd);
            Menu(projects).IsOpen = true;
        }
        catch (Exception ex)
        {
            // Nobody waits for this, so nobody else would hear of it.
            _log.LogError(ex, "The menu of the tray icon could not be opened");
        }
        finally
        {
            _isOpening = false;
        }
    }

    private async Task<IReadOnlyList<TrayProject>> ProjectsAsync()
    {
        if (_projects is null)
        {
            return [];
        }

        using var limit = new CancellationTokenSource(MenuLimit);
        var reading = Task.Run(async () =>
        {
            if (_editor is { Found.Count: 0 })
            {
                await _editor.LookAsync(limit.Token).ConfigureAwait(false);
            }

            return await _projects.ReadAsync(limit.Token).ConfigureAwait(false);
        });

        // Something that does not listen to being cancelled must not keep the menu away either.
        return await Task.WhenAny(reading, Task.Delay(MenuLimit)).ConfigureAwait(true) == reading && reading.IsCompletedSuccessfully
            ? await reading.ConfigureAwait(true)
            : [];
    }

    /// <summary>Made each time it is opened, so that it is in the language of that moment.</summary>
    internal ContextMenu Menu(IReadOnlyList<TrayProject>? projects = null)
    {
        var menu = new ContextMenu
        {
            Placement = PlacementMode.MousePoint,
            FlowDirection = Strings.Display.TextInfo.IsRightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight,
        };

        var open = Item(Strings.Tray_Open, Open);
        open.FontWeight = FontWeights.SemiBold;
        menu.Items.Add(open);
        menu.Items.Add(new Separator());

        foreach (var project in projects ?? [])
        {
            menu.Items.Add(Of(project));
        }

        if (projects is { Count: > 0 })
        {
            menu.Items.Add(new Separator());
        }

        menu.Items.Add(Item(Strings.Tray_Quit, Quit));

        return menu;
    }

    private static MenuItem Item(string text, Action action, bool isEnabled = true)
    {
        // An underscore would be taken for the mark of an access key, and is part of many a project's name.
        var item = new MenuItem { Header = text.Replace("_", "__", StringComparison.Ordinal), IsEnabled = isEnabled };
        item.Click += (_, _) => action();

        return item;
    }

    /// <summary>One project, with what is done with it all day.</summary>
    private MenuItem Of(TrayProject project)
    {
        var (id, name) = (project.Project.Id, project.Project.Name);
        var item = Item(project.IsRunning ? Strings.Format(nameof(Strings.Tray_Project_Running), name) : name, () => { });

        if (project is { IsRunning: true, Address: { } address })
        {
            item.Items.Add(Item(Strings.Projects_OpenSite, () =>
            {
                _projects?.Used(id);
                _dialogs?.OpenPage(address);
            }));
        }

        item.Items.Add(project.IsRunning
            ? Item(Strings.Projects_Stop, () => _ = StopAsync(id), !project.IsAtWork)
            : Item(Strings.Projects_Start, () => _ = StartAsync(id), !project.IsAtWork));

        if (_editor?.Current is not null)
        {
            item.Items.Add(Item(Strings.Projects_OpenEditor, () =>
            {
                _projects?.Used(id);

                if (!_editor.Open(project.Project.Location))
                {
                    // Its folder is gone, or the program is. Its page says where the folder was.
                    ShowProject(id, start: false);
                }
            }));
        }

        return item;
    }

    private void ShowProject(ProjectId project, bool start)
    {
        Open();
        Shell?.OpenProject(project, start);
    }

    private async Task StartAsync(ProjectId project)
    {
        switch (await Task.Run(() => _projects!.StartAsync(project)).ConfigureAwait(true))
        {
            case TrayStart.NotReady:
                ShowProject(project, start: false);
                break;

            // Once more, where the reason and what can be done about it are shown.
            case TrayStart.Failed:
                ShowProject(project, start: true);
                break;
        }
    }

    private async Task StopAsync(ProjectId project)
    {
        if (!await Task.Run(() => _projects!.StopAsync(project)).ConfigureAwait(true))
        {
            ShowProject(project, start: false);
        }
    }

    /// <summary>
    /// Really ends DevServer, also when closing its window does not. The servers go on, and work in progress is asked
    /// about, in front of the window it is about.
    /// </summary>
    private void Quit()
    {
        if (_leaving is not { } leaving)
        {
            Shown()?.Close();
            return;
        }

        if (leaving.Holds(isReplaced: false))
        {
            Open();
        }

        leaving.Ask();
    }

    private void OnEnded(object? sender, IReadOnlyList<string> servers) => _dispatcher.InvokeAsync(() =>
    {
        if (!_added)
        {
            return;
        }

        var (title, text) = Describe(servers);
        var data = new TrayIconNativeMethods.NOTIFYICONDATAW
        {
            cbSize = System.Runtime.InteropServices.Marshal.SizeOf<TrayIconNativeMethods.NOTIFYICONDATAW>(),
            hWnd = _hwnd,
            uID = TrayIconId,
            uFlags = TrayIconNativeMethods.NIF_INFO,
            szInfoTitle = title,
            szInfo = text,
            dwInfoFlags = TrayIconNativeMethods.NIIF_WARNING | TrayIconNativeMethods.NIIF_RESPECT_QUIET_TIME,
        };

        if (!TrayIconNativeMethods.Shell_NotifyIconW(TrayIconNativeMethods.NIM_MODIFY, ref data))
        {
            _log.LogWarning("The notification about {Servers} could not be shown", string.Join(", ", servers));
        }
    });

    /// <summary>One notification, for however many ended. Cut to what Windows has room for.</summary>
    internal static (string Title, string Text) Describe(IReadOnlyList<string> servers)
    {
        var title = servers is [var only] ? Strings.Format(nameof(Strings.Tray_Ended_One), only) : Strings.Tray_Ended_Several;
        var text = servers.Count == 1 ? Strings.Tray_Ended_Text
            : $"{string.Join(Strings.Install_Comma, servers)}{Environment.NewLine}{Strings.Tray_Ended_Text}";

        return (title.Length > 63 ? title[..63] : title, text.Length > 255 ? text[..255] : text);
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

        var tooltip = Strings.Format("Tray_Tooltip_Problem", snapshot.ServiceDisplayName, Reason(snapshot.Problem));

        // NOTIFYICONDATAW.szTip is a fixed 128-char (including terminator) buffer; trimmed
        // here rather than left for the marshaller to reject or the shell to truncate mid
        // word.
        return tooltip.Length > 127 ? tooltip[..127] : tooltip;
    }

    /// <summary>What is wrong with a server, to follow its name.</summary>
    internal static string Reason(ServiceHealthProblemKind problem) =>
        problem == ServiceHealthProblemKind.Terminated ? Strings.Tray_Reason_Terminated : Strings.Tray_Reason_Impaired;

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
