using System.Windows;
using System.Windows.Controls;

namespace DevServer.App.Presentation;

/// <summary>
/// A main column with a narrow one beside it, or below it where there is no room for both.
/// </summary>
/// <remarks>
/// The narrow column has a width of its own, so in a narrow window the main one paid for it alone
/// and its rows lost their names. The first child is the main column, the second the one beside.
/// </remarks>
public sealed class AsidePanel : Panel
{
    public static readonly DependencyProperty AsideWidthProperty = DependencyProperty.Register(
        nameof(AsideWidth), typeof(double), typeof(AsidePanel),
        new FrameworkPropertyMetadata(300d, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public static readonly DependencyProperty GapProperty = DependencyProperty.Register(
        nameof(Gap), typeof(double), typeof(AsidePanel),
        new FrameworkPropertyMetadata(16d, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public static readonly DependencyProperty LeastMainWidthProperty = DependencyProperty.Register(
        nameof(LeastMainWidth), typeof(double), typeof(AsidePanel),
        new FrameworkPropertyMetadata(420d, FrameworkPropertyMetadataOptions.AffectsMeasure));

    /// <summary>The width of the second column while it stands beside the first.</summary>
    public double AsideWidth
    {
        get => (double)GetValue(AsideWidthProperty);
        set => SetValue(AsideWidthProperty, value);
    }

    public double Gap
    {
        get => (double)GetValue(GapProperty);
        set => SetValue(GapProperty, value);
    }

    /// <summary>What the first column needs. With less left for it, the second goes below.</summary>
    public double LeastMainWidth
    {
        get => (double)GetValue(LeastMainWidthProperty);
        set => SetValue(LeastMainWidthProperty, value);
    }

    private bool IsBeside(double width) => width - AsideWidth - Gap >= LeastMainWidth;

    /// <inheritdoc />
    protected override Size MeasureOverride(Size availableSize)
    {
        if (InternalChildren.Count != 2)
        {
            return default;
        }

        var (main, aside) = (InternalChildren[0], InternalChildren[1]);
        var width = double.IsInfinity(availableSize.Width) ? LeastMainWidth + Gap + AsideWidth : availableSize.Width;
        var beside = IsBeside(width);

        main.Measure(new Size(beside ? width - AsideWidth - Gap : width, double.PositiveInfinity));
        aside.Measure(new Size(beside ? AsideWidth : width, double.PositiveInfinity));

        return new Size(width, beside
            ? Math.Max(main.DesiredSize.Height, aside.DesiredSize.Height)
            : main.DesiredSize.Height + aside.DesiredSize.Height);
    }

    /// <inheritdoc />
    protected override Size ArrangeOverride(Size finalSize)
    {
        if (InternalChildren.Count != 2)
        {
            return finalSize;
        }

        var (main, aside) = (InternalChildren[0], InternalChildren[1]);

        if (IsBeside(finalSize.Width))
        {
            var left = finalSize.Width - AsideWidth - Gap;
            main.Arrange(new Rect(0, 0, left, finalSize.Height));
            aside.Arrange(new Rect(left + Gap, 0, AsideWidth, finalSize.Height));
        }
        else
        {
            main.Arrange(new Rect(0, 0, finalSize.Width, main.DesiredSize.Height));
            aside.Arrange(new Rect(0, main.DesiredSize.Height, finalSize.Width, aside.DesiredSize.Height));
        }

        return finalSize;
    }
}
