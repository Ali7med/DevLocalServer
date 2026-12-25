using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace DevServer.App.Presentation;

/// <summary>What can be done from the keyboard wherever the user is.</summary>
public enum ShortcutAction
{
    None = 0,

    NewProject,

    OpenFolder,

    /// <summary>To the search field of the page.</summary>
    Find,

    /// <summary>Reads again what the page shows.</summary>
    Refresh,

    /// <summary>To the page of the Project the focus is on.</summary>
    OpenProject,

    /// <summary>The site of the Project the focus is on, or that the page is about.</summary>
    OpenSite,
}

/// <summary>
/// The keys of the application, and which control of a page each of them stands for.
/// </summary>
/// <remarks>
/// A control says what it is with <c>pres:Shortcut.Action</c>. That writes the keys into its tooltip and tells
/// them to a screen reader, and it is how the shell finds the control when they are pressed: a page that marks
/// its refresh button has F5, and no list of pages has to know about it.
/// </remarks>
public static class Shortcut
{
    public static readonly DependencyProperty ActionProperty = DependencyProperty.RegisterAttached(
        "Action", typeof(ShortcutAction), typeof(Shortcut), new PropertyMetadata(ShortcutAction.None, OnActionChanged));

    /// <summary>Whether the control had no tooltip before the keys were written into one.</summary>
    private static readonly DependencyProperty HasOnlyOursProperty = DependencyProperty.RegisterAttached(
        "HasOnlyOurs", typeof(bool), typeof(Shortcut), new PropertyMetadata(false));

    public static void SetAction(DependencyObject element, ShortcutAction value)
    {
        ArgumentNullException.ThrowIfNull(element);
        element.SetValue(ActionProperty, value);
    }

    public static ShortcutAction GetAction(DependencyObject element)
    {
        ArgumentNullException.ThrowIfNull(element);
        return (ShortcutAction)element.GetValue(ActionProperty);
    }

    /// <summary>As they are written on the keys, which is the same in both languages.</summary>
    internal static string KeysOf(ShortcutAction action) => action switch
    {
        ShortcutAction.NewProject => "Ctrl+N",
        ShortcutAction.OpenFolder => "Ctrl+O",
        ShortcutAction.Find => "Ctrl+F",
        ShortcutAction.Refresh => "F5",
        ShortcutAction.OpenProject => "Enter",
        ShortcutAction.OpenSite => "Ctrl+Enter",
        _ => string.Empty,
    };

    /// <summary>For the entry at this place of the menu, counted from one. Null after the ninth.</summary>
    internal static string? KeysOfPlace(int place) =>
        place is >= 1 and <= 9 ? string.Create(CultureInfo.InvariantCulture, $"Ctrl+{place}") : null;

    /// <remarks>
    /// Exactly these keys: AltGr is Ctrl and Alt to Windows, and writes letters on many keyboards. Enter alone is
    /// left to the control that has the focus, which opens a Project when it is one.
    /// </remarks>
    internal static ShortcutAction ActionOf(Key key, ModifierKeys modifiers) => (modifiers, key) switch
    {
        (ModifierKeys.Control, Key.N) => ShortcutAction.NewProject,
        (ModifierKeys.Control, Key.O) => ShortcutAction.OpenFolder,
        (ModifierKeys.Control, Key.F) => ShortcutAction.Find,
        (ModifierKeys.Control, Key.Enter) => ShortcutAction.OpenSite,
        (ModifierKeys.None, Key.F5) => ShortcutAction.Refresh,
        _ => ShortcutAction.None,
    };

    /// <summary>The place in the menu these keys lead to, or null.</summary>
    internal static int? PlaceOf(Key key, ModifierKeys modifiers) => modifiers != ModifierKeys.Control ? null : key switch
    {
        >= Key.D1 and <= Key.D9 => key - Key.D0,
        >= Key.NumPad1 and <= Key.NumPad9 => key - Key.NumPad0,
        _ => null,
    };

    /// <summary>
    /// Whether text can be typed where the focus is. Then no key is taken: what was meant for the field would
    /// otherwise leave the page, with everything typed into it.
    /// </summary>
    internal static bool IsTyping(object? focused) => focused
        is TextBoxBase { IsReadOnly: false } or PasswordBox or ComboBox { IsEditable: true };

    private static void OnActionChanged(DependencyObject element, DependencyPropertyChangedEventArgs e)
    {
        if (element is not FrameworkElement control)
        {
            return;
        }

        control.Loaded -= OnLoaded;
        control.ToolTipOpening -= OnToolTipOpening;

        if ((ShortcutAction)e.NewValue == ShortcutAction.None)
        {
            // A refresh button that cancels while it works: the keys do not do that.
            if ((bool)control.GetValue(HasOnlyOursProperty))
            {
                control.ClearValue(FrameworkElement.ToolTipProperty);
            }

            control.ClearValue(AutomationProperties.AcceleratorKeyProperty);
            return;
        }

        AutomationProperties.SetAcceleratorKey(control, KeysOf((ShortcutAction)e.NewValue));
        control.Loaded += OnLoaded;

        // Again when it is shown, because one that is bound may say something else by now.
        control.ToolTipOpening += OnToolTipOpening;

        if (control.IsLoaded)
        {
            Describe(control);
        }
    }

    private static void OnLoaded(object sender, RoutedEventArgs e) => Describe((FrameworkElement)sender);

    private static void OnToolTipOpening(object sender, ToolTipEventArgs e) => Describe((FrameworkElement)sender);

    /// <summary>Adds the keys to what the tooltip says, or to the name of a control that has none.</summary>
    private static void Describe(FrameworkElement control)
    {
        // A mark on each side, or an Arabic sentence would turn the brackets and the plus around.
        var keys = $"\u200E({KeysOf(GetAction(control))})\u200E";
        var text = control.ToolTip as string is { Length: > 0 } said ? said
            : AutomationProperties.GetName(control) is { Length: > 0 } name ? name
            : (control as ContentControl)?.Content as string;

        if (control.ToolTip is null)
        {
            control.SetValue(HasOnlyOursProperty, true);
        }

        if (text?.EndsWith(keys, StringComparison.Ordinal) != true)
        {
            control.SetCurrentValue(FrameworkElement.ToolTipProperty, string.IsNullOrEmpty(text) ? keys : $"{text} {keys}");
        }
    }
}
