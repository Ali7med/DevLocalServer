using System.Windows;
using System.Windows.Controls;

namespace DevServer.App.Presentation;

/// <summary>Lets the text of a password field be bound, which the field itself does not offer.</summary>
public static class Secret
{
    /// <summary>Null until it is bound, so that the first value of any kind is noticed.</summary>
    public static readonly DependencyProperty TextProperty = DependencyProperty.RegisterAttached(
        "Text", typeof(string), typeof(Secret),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnChanged));

    public static string? GetText(PasswordBox box)
    {
        ArgumentNullException.ThrowIfNull(box);

        return (string?)box.GetValue(TextProperty);
    }

    public static void SetText(PasswordBox box, string? value)
    {
        ArgumentNullException.ThrowIfNull(box);

        box.SetValue(TextProperty, value);
    }

    private static void OnChanged(DependencyObject target, DependencyPropertyChangedEventArgs e)
    {
        if (target is PasswordBox box)
        {
            box.PasswordChanged -= OnTyped;

            // Only what is another text: writing it again would put the cursor at the start.
            if (box.Password != (string?)e.NewValue)
            {
                box.Password = (string?)e.NewValue ?? string.Empty;
            }

            box.PasswordChanged += OnTyped;
        }
    }

    private static void OnTyped(object sender, RoutedEventArgs e)
    {
        var box = (PasswordBox)sender;
        box.SetCurrentValue(TextProperty, box.Password);
    }
}
