using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DevServer.App.Services.Interop;
using DevServer.App.Views;

namespace DevServer.EndToEnd.Windowed;

/// <summary>
/// Uses the window as a person does: finds what can be seen by the name a screen reader says, presses it, types, and
/// looks. What is hidden, greyed out or behind a question cannot be used.
/// </summary>
internal sealed class Hand(Dispatcher dispatcher, string pictures)
{
    /// <summary>How long something may take to come to the screen before it counts as not coming.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(20);

    private int _pictures;

    // ----- looking -----------------------------------------------------------------------

    /// <summary>Every line that can be read now, of the question or the menu in front when there is one.</summary>
    public Task<IReadOnlyList<string>> ReadAsync() => On(() => (IReadOnlyList<string>)
        [.. Under(Front()).OfType<TextBlock>().Where(IsSeen).Select(Plain).Where(text => text.Length > 0)]);

    /// <summary>What can be read and used, one thing on a line. For whoever looks at a run.</summary>
    public Task<string> DescribeAsync() => On(() =>
    {
        var said = new StringBuilder();

        foreach (var element in Under(Front()).OfType<FrameworkElement>().Where(IsSeen))
        {
            switch (element)
            {
                case TextBlock text when Plain(text) is { Length: > 0 } plain:
                    said.AppendLine($"    {plain}");
                    break;

                case Control control when IsUsable(control):
                    var state = control switch
                    {
                        TextBox field => $" = \"{field.Text}\"",
                        ComboBox list => $" = \"{list.SelectedItem}\"",
                        ToggleButton { IsChecked: true } => " (chosen)",
                        ListBoxItem { IsSelected: true } => " (chosen)",
                        _ => string.Empty,
                    };
                    said.AppendLine($"[{control.GetType().Name}] {NameOf(control)}{state}{(control.IsEnabled ? string.Empty : " (grey)")}{(control.IsKeyboardFocused ? " (focus)" : string.Empty)}");
                    break;
            }
        }

        return said.ToString();
    });

    /// <summary>Waits until a line holds this text.</summary>
    /// <param name="isAll">Whether the line says nothing else.</param>
    public async Task<bool> SeesAsync(string text, TimeSpan? patience = null, bool isAll = false)
    {
        var until = DateTime.UtcNow + (patience ?? Patience);

        while (true)
        {
            if ((await ReadAsync()).Any(line => isAll ? line == text : line.Contains(text, StringComparison.Ordinal)))
            {
                return true;
            }

            if (DateTime.UtcNow > until)
            {
                return false;
            }

            await Task.Delay(100);
        }
    }

    /// <summary>Whether a button or a field of this name is there, and can be used.</summary>
    public Task<bool> CanPressAsync(string name) => On(() => Named(name) is { IsEnabled: true });

    /// <summary>Saves what is on the screen now, with the menu or the list that is open over it.</summary>
    public async Task<string> PictureAsync(string name)
    {
        await SettleAsync();

        return await On(() =>
        {
            // Behind the icon beside the clock there is no window, and its menu is all there is.
            var content = (FrameworkElement)(Windows().LastOrDefault()?.Content ?? Menus().Last());
            var scale = VisualTreeHelper.GetDpi(content);
            var origin = content.PointToScreen(new Point(content.FlowDirection == FlowDirection.RightToLeft ? content.ActualWidth : 0, 0));
            var ground = new DrawingVisual();

            using (var context = ground.RenderOpen())
            {
                context.DrawRectangle((Brush)Application.Current.Resources["WindowBrush"], null, new Rect(content.RenderSize));
                Draw(context, content, 0, 0);

                foreach (var menu in Menus().OfType<FrameworkElement>().Where(menu => menu != content && menu.ActualWidth > 0))
                {
                    var place = menu.PointToScreen(new Point(0, 0));
                    var isMirrored = menu.PointToScreen(new Point(menu.ActualWidth, 0)).X < place.X;
                    var left = isMirrored ? menu.PointToScreen(new Point(menu.ActualWidth, 0)).X : place.X;
                    Draw(context, menu, Math.Clamp((left - origin.X) / scale.DpiScaleX, 0, Math.Max(0, content.ActualWidth - menu.ActualWidth)),
                        Math.Clamp((place.Y - origin.Y) / scale.DpiScaleY, 0, Math.Max(0, content.ActualHeight - menu.ActualHeight)));
                }
            }

            var picture = new RenderTargetBitmap((int)content.ActualWidth, (int)content.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            picture.Render(ground);
            Directory.CreateDirectory(pictures);
            var path = Path.Combine(pictures, $"{++_pictures:000} {name}.png");
            using var stream = File.Create(path);
            new PngBitmapEncoder { Frames = { BitmapFrame.Create(picture) } }.Save(stream);
            return path;
        });

        static void Draw(DrawingContext context, FrameworkElement what, double left, double top)
        {
            context.PushTransform(new TranslateTransform(left, top));

            // Drawn from the right only when its parent is not: a picture of it alone would be the wrong way round.
            var isTurned = what.FlowDirection == FlowDirection.RightToLeft && what.PointToScreen(new Point(what.ActualWidth, 0)).X < what.PointToScreen(new Point(0, 0)).X;

            if (isTurned)
            {
                context.PushTransform(new ScaleTransform(-1, 1, what.ActualWidth / 2, 0));
            }

            context.DrawRectangle(new VisualBrush(what) { Stretch = Stretch.None }, null, new Rect(what.RenderSize));

            if (isTurned)
            {
                context.Pop();
            }

            context.Pop();
        }
    }

    // ----- doing --------------------------------------------------------------------------

    /// <summary>Presses what has this name, as soon as it is there and not grey. The last word may be its place among several.</summary>
    /// <param name="place">Which of them, counted from one, when there is more than one.</param>
    public async Task PressAsync(string name, int place = 1)
    {
        var until = DateTime.UtcNow + Patience;

        while (!await On(() => Press(name, place)))
        {
            if (DateTime.UtcNow > until)
            {
                throw new InvalidOperationException($"'{name}' cannot be pressed. There is:{Environment.NewLine}{await DescribeAsync()}");
            }

            await Task.Delay(100);
        }

        await SettleAsync();
    }

    public async Task TypeAsync(string field, string text)
    {
        await On(() =>
        {
            var box = Named(field) as TextBox ?? throw new InvalidOperationException($"There is no field '{field}'.");
            box.Focus();
            box.SetCurrentValue(TextBox.TextProperty, text);
            return true;
        });

        // A search begins once nobody has typed for a moment.
        await Task.Delay(300);
        await SettleAsync();
    }

    public async Task ChooseAsync(string list, string line)
    {
        await On(() =>
        {
            var box = Named(list) as ComboBox ?? throw new InvalidOperationException($"There is no list '{list}'.");
            box.IsDropDownOpen = true;
            return true;
        });
        await SettleAsync();
        await On(() =>
        {
            var box = (ComboBox)Named(list)!;
            var wanted = box.Items.Cast<object>().Select(box.ItemContainerGenerator.ContainerFromItem).OfType<ComboBoxItem>()
                .FirstOrDefault(item => Lines(item).Contains(line, StringComparison.Ordinal))
                ?? throw new InvalidOperationException($"'{line}' is not in the list '{list}'.");
            wanted.IsSelected = true;
            box.IsDropDownOpen = false;
            return true;
        });
        await SettleAsync();
    }

    /// <summary>Presses keys, through the window and whatever has the focus, as Windows sends them.</summary>
    public async Task KeysAsync(Key key, bool control = false, bool alt = false)
    {
        await On(() =>
        {
            // Windows gives a program behind others no keys. Here nobody clicks the window to bring it to the front.
            var window = Windows().Last();
            window.Activate();

            if (Keyboard.FocusedElement is null)
            {
                window.Focus();
            }

            return true;
        });
        await SettleAsync();
        await On(() =>
        {
            var source = (HwndSource)PresentationSource.FromVisual(Windows().Last())!;
            var state = new byte[256];

            // Each as either of them, and as the left one, which is what WPF asks for.
            state[0x11] = state[0xA2] = control ? (byte)0x80 : (byte)0;
            state[0x12] = state[0xA4] = alt ? (byte)0x80 : (byte)0;
            SetKeyboardState(state);
            var virtualKey = KeyInterop.VirtualKeyFromKey(key);

            // Bit 24 says that it is one of the extra keys, which the arrows are.
            var where = (IntPtr)(1 | (key is Key.Left or Key.Right or Key.Up or Key.Down ? 1 << 24 : 0) | (alt ? 1 << 29 : 0));
            PostMessageW(source.Handle, alt ? 0x104 : 0x100, virtualKey, where);
            PostMessageW(source.Handle, alt ? 0x105 : 0x101, virtualKey, where);
            return true;
        });
        await SettleAsync();

        // Held until the messages were read, because a program asks which other keys are down only then.
        await On(() => SetKeyboardState(new byte[256]));
        await SettleAsync();
    }

    /// <summary>Lets go of what was dragged here from File Explorer.</summary>
    public async Task DropAsync(params string[] paths)
    {
        await On(() =>
        {
            var window = Windows().Last();
            var target = (UIElement)window.Content;
            var dropped = (DragEventArgs)Activator.CreateInstance(
                typeof(DragEventArgs),
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance,
                null,
                [new DataObject(DataFormats.FileDrop, paths), DragDropKeyStates.None, DragDropEffects.All, target, new Point(400, 300)],
                null)!;
            dropped.RoutedEvent = DragDrop.PreviewDropEvent;
            target.RaiseEvent(dropped);
            return true;
        });
        await SettleAsync();
    }

    public Task CloseWindowAsync() => On(() =>
    {
        // As the cross in its corner does.
        PostMessageW(new WindowInteropHelper(Windows().Last()).Handle, 0x10, IntPtr.Zero, IntPtr.Zero);
        return true;
    });

    public async Task SizeAsync(double width, double height)
    {
        await On(() => (Windows().First().Width, Windows().First().Height) = (width, height));
        await SettleAsync();
    }

    public async Task ScrollAsync(bool toEnd)
    {
        await On(() =>
        {
            foreach (var viewer in Under(Front()).OfType<ScrollViewer>().Where(viewer => viewer is { IsVisible: true, ScrollableHeight: > 0 }).ToArray())
            {
                if (toEnd)
                {
                    viewer.ScrollToEnd();
                }
                else
                {
                    viewer.ScrollToHome();
                }
            }

            return true;
        });
        await SettleAsync();
    }

    /// <summary>Clicks the icon beside the clock, as Windows says it to the window the icon belongs to.</summary>
    public async Task ClickTrayAsync(bool isRight)
    {
        await On(() =>
        {
            var icon = FindWindowW(null, "DevServer tray icon");

            if (icon == IntPtr.Zero)
            {
                throw new InvalidOperationException("There is no tray icon.");
            }

            PostMessageW(icon, TrayIconNativeMethods.WM_TRAYICON_CALLBACK, 1, isRight ? TrayIconNativeMethods.WM_RBUTTONUP : TrayIconNativeMethods.WM_LBUTTONUP);
            return true;
        });

        // The projects are read first, for two seconds at the most.
        for (var look = 0; isRight && look < 30 && !await On(() => Menus().Any()); look++)
        {
            await Task.Delay(100);
        }

        await On(() =>
        {
            // A menu goes when something else is clicked. Here nobody clicks, and Windows closes it when it likes.
            foreach (var menu in Menus().OfType<FrameworkElement>().SelectMany(root => Under(root).OfType<ContextMenu>()))
            {
                menu.StaysOpen = true;
            }

            return true;
        });
        await SettleAsync();
    }

    public Task CloseMenusAsync() => On(() =>
    {
        foreach (var menu in Menus().OfType<FrameworkElement>().SelectMany(root => Under(root).OfType<ContextMenu>()).ToArray())
        {
            menu.IsOpen = false;
        }

        return true;
    });

    /// <summary>The window, whether it is on the screen, and the questions over it.</summary>
    public Task<(bool IsWindowThere, int Questions)> CountAsync() => On(() =>
        (Application.Current.MainWindow is { IsVisible: true }, Windows().Count(window => window is DialogWindow)));

    /// <summary>Until nothing is put off any more: loading, layout and what a page reads when it is shown.</summary>
    public async Task SettleAsync()
    {
        try
        {
            await dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            await Task.Delay(50);
            await dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        }
        catch (TaskCanceledException)
        {
            // What was pressed ended the application.
        }
    }

    public Task<T> On<T>(Func<T> work) => dispatcher.InvokeAsync(work).Task;

    // ----- what is there ------------------------------------------------------------------

    private bool Press(string name, int place)
    {
        if (Matching(name).Skip(place - 1).FirstOrDefault() is not { IsEnabled: true } control)
        {
            return false;
        }

        control.BringIntoView();
        control.UpdateLayout();

        // A button says what it does before it is pressed by the focus going there.
        if (control.Focusable)
        {
            control.Focus();
        }

        var peer = UIElementAutomationPeer.CreatePeerForElement(control);

        if (control is MenuItem)
        {
            // As a click does before anything else, wherever in it the item is.
            foreach (var menu in Menus().SelectMany(Under).OfType<ContextMenu>().ToArray())
            {
                menu.IsOpen = false;
            }
        }

        switch (peer)
        {
            case not null when peer.GetPattern(PatternInterface.Invoke) is IInvokeProvider button:
                button.Invoke();
                return true;

            case not null when peer.GetPattern(PatternInterface.Toggle) is IToggleProvider box:
                box.Toggle();
                return true;

            case not null when control is RadioButton && peer.GetPattern(PatternInterface.SelectionItem) is ISelectionItemProvider option:
                option.Select();
                return true;

            case not null when peer.GetPattern(PatternInterface.ExpandCollapse) is IExpandCollapseProvider folded:
                if (folded.ExpandCollapseState == System.Windows.Automation.ExpandCollapseState.Collapsed)
                {
                    folded.Expand();
                }
                else
                {
                    folded.Collapse();
                }

                return true;

            default:
                if (control is ListBoxItem line)
                {
                    line.IsSelected = true;
                    return true;
                }

                throw new InvalidOperationException($"'{name}' is a {control.GetType().Name}, which this program cannot press.");
        }
    }

    private Control? Named(string name) => Matching(name).FirstOrDefault();

    private IEnumerable<Control> Matching(string name)
    {
        var there = Under(Front()).OfType<Control>().Where(control => IsUsable(control) && IsSeen(control)).ToArray();
        var exact = there.Where(control => NameOf(control) == name).ToArray();
        return exact.Length > 0 ? exact : [.. there.Where(control => NameOf(control).Contains(name, StringComparison.Ordinal))];
    }

    private static bool IsUsable(Control control) => control
        is Button or RadioButton or CheckBox or TextBox or PasswordBox or ComboBox or ListBoxItem or MenuItem or Expander ||
        (control is ToggleButton toggle && toggle.TemplatedParent is not (Expander or ComboBox));

    private static string NameOf(Control control)
    {
        var name = UIElementAutomationPeer.CreatePeerForElement(control)?.GetName();
        return string.IsNullOrWhiteSpace(name) ? Lines(control) : name;
    }

    private static string Lines(DependencyObject element) => string.Join(' ', Under(element).OfType<TextBlock>().Where(text => text.IsVisible).Select(Plain).Where(text => text.Length > 0));

    private static string Plain(TextBlock text) =>
        new System.Windows.Documents.TextRange(text.ContentStart, text.ContentEnd).Text.Replace("\u200E", string.Empty).Trim();

    private static bool IsSeen(FrameworkElement element) => element is { IsVisible: true, ActualWidth: > 0, ActualHeight: > 0 } && element.Opacity > 0;

    /// <summary>What takes what is pressed now: an open menu, then a question, then the window.</summary>
    private static DependencyObject Front() => Menus().LastOrDefault() as DependencyObject ?? (Windows().LastOrDefault() is { } window
        ? window
        : throw new InvalidOperationException("No window is open."));

    private static IEnumerable<Window> Windows() => Application.Current.Windows.OfType<Window>()
        .Where(window => window.IsVisible && window.Content is not null)
        .OrderBy(window => window is DialogWindow);

    /// <summary>Menus and lists that are open. Tips are not something to use.</summary>
    private static IEnumerable<Visual> Menus() => PresentationSource.CurrentSources.OfType<HwndSource>()
        .Select(source => source.RootVisual)
        .Where(root => root is not null and not Window && Under(root).Any(part => part is ContextMenu { IsOpen: true } or ComboBoxItem || (part is MenuItem && part is not null)));

    internal static IEnumerable<DependencyObject> Under(DependencyObject element)
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(element); index++)
        {
            var child = VisualTreeHelper.GetChild(element, index);
            yield return child;

            foreach (var further in Under(child))
            {
                yield return further;
            }
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetKeyboardState(byte[] state);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostMessageW(IntPtr window, int message, IntPtr word, IntPtr number);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowW(string? kind, string title);
}
