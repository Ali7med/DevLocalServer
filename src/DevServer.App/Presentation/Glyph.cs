using System.Windows;
using System.Windows.Media;

namespace DevServer.App.Presentation;

/// <summary>
/// The picture a control shows beside its label.
/// </summary>
/// <remarks>
/// <para>
/// An attached property rather than markup inside the control's Content. A button whose
/// Content is a StackPanel holding a Path and a TextBlock has taken four design decisions
/// into the view — the icon's size, its gap from the word, its colour, and their alignment —
/// and it takes them again, slightly differently, at the next button. Every one of those
/// belongs to the control template, and the template can only own them if the view hands it
/// the geometry alone.
/// </para>
/// <para>
/// It also keeps the label a string. <c>Content</c> stays the localized text, so
/// <c>AutomationProperties</c> falls back to it, access keys still work, and a screen reader
/// reads the button rather than announcing a panel.
/// </para>
/// <para>
/// The geometry is a <see cref="Geometry"/> from a resource dictionary, never a path string
/// written at the call site: the set of pictures this application draws is closed, and it
/// lives in Icons.xaml.
/// </para>
/// </remarks>
public static class Glyph
{
    /// <summary>The geometry to draw, or <see langword="null"/> for a control with no picture.</summary>
    /// <remarks>
    /// Inherited is deliberately off. A glyph set on a container would otherwise appear on
    /// every button inside it, which is the opposite of what naming one button's picture
    /// means.
    /// </remarks>
    public static readonly DependencyProperty DataProperty =
        DependencyProperty.RegisterAttached(
            "Data",
            typeof(Geometry),
            typeof(Glyph),
            new FrameworkPropertyMetadata(null));

    public static void SetData(DependencyObject element, Geometry? value)
    {
        ArgumentNullException.ThrowIfNull(element);
        element.SetValue(DataProperty, value);
    }

    public static Geometry? GetData(DependencyObject element)
    {
        ArgumentNullException.ThrowIfNull(element);
        return (Geometry?)element.GetValue(DataProperty);
    }
}
