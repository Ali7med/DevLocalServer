using System.Windows;
using System.Windows.Controls;

namespace DevServer.App.Presentation;

/// <summary>The rows of the menu: from the top down, and those that belong to the foot at its lower end.</summary>
/// <remarks>
/// One list and not two beside each other. The arrow keys go through all of it, one entry is chosen in it, and the
/// numbers of the keys follow its order.
/// </remarks>
public sealed class RailPanel : Panel
{
    public static readonly DependencyProperty IsAtFootProperty = DependencyProperty.RegisterAttached(
        "IsAtFoot", typeof(bool), typeof(RailPanel), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsParentArrange));

    public static bool GetIsAtFoot(DependencyObject row) => (bool)row.GetValue(IsAtFootProperty);

    public static void SetIsAtFoot(DependencyObject row, bool value) => row.SetValue(IsAtFootProperty, value);

    protected override Size MeasureOverride(Size availableSize)
    {
        var (width, height) = (0d, 0d);

        foreach (UIElement row in InternalChildren)
        {
            row.Measure(new Size(availableSize.Width, double.PositiveInfinity));
            width = Math.Max(width, row.DesiredSize.Width);
            height += row.DesiredSize.Height;
        }

        return new Size(width, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var rows = InternalChildren.Cast<UIElement>().ToArray();
        var top = 0d;

        // In a window too low for all of them there is no room between the two, and the list scrolls.
        var foot = finalSize.Height - rows.Where(GetIsAtFoot).Sum(row => row.DesiredSize.Height);

        foreach (var row in rows.Where(row => !GetIsAtFoot(row)))
        {
            row.Arrange(new Rect(0, top, finalSize.Width, row.DesiredSize.Height));
            top += row.DesiredSize.Height;
        }

        foot = Math.Max(foot, top);

        foreach (var row in rows.Where(GetIsAtFoot))
        {
            row.Arrange(new Rect(0, foot, finalSize.Width, row.DesiredSize.Height));
            foot += row.DesiredSize.Height;
        }

        return finalSize;
    }
}
