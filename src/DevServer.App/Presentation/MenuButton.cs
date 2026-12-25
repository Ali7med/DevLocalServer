using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace DevServer.App.Presentation;

/// <summary>Lets a button open its own context menu when it is pressed, and not only with the right mouse button.</summary>
public static class MenuButton
{
    public static readonly DependencyProperty OpensMenuProperty = DependencyProperty.RegisterAttached(
        "OpensMenu", typeof(bool), typeof(MenuButton), new PropertyMetadata(false, OnChanged));

    public static bool GetOpensMenu(Button button)
    {
        ArgumentNullException.ThrowIfNull(button);

        return (bool)button.GetValue(OpensMenuProperty);
    }

    public static void SetOpensMenu(Button button, bool value)
    {
        ArgumentNullException.ThrowIfNull(button);

        button.SetValue(OpensMenuProperty, value);
    }

    private static void OnChanged(DependencyObject target, DependencyPropertyChangedEventArgs e)
    {
        if (target is Button button)
        {
            button.Click -= OnClick;

            if ((bool)e.NewValue)
            {
                button.Click += OnClick;
            }
        }
    }

    private static void OnClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { ContextMenu: { } menu } button)
        {
            menu.PlacementTarget = button;
            menu.Placement = PlacementMode.Bottom;
            menu.IsOpen = true;
        }
    }
}
