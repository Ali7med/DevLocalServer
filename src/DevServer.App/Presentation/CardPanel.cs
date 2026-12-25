using System.Windows;
using System.Windows.Controls;

namespace DevServer.App.Presentation;

/// <summary>Cards beside each other in columns of one width, as many as have room, each row as high as its highest.</summary>
public sealed class CardPanel : Panel
{
    public static readonly DependencyProperty LeastWidthProperty = DependencyProperty.Register(
        nameof(LeastWidth), typeof(double), typeof(CardPanel), new FrameworkPropertyMetadata(320d, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public static readonly DependencyProperty GapProperty = DependencyProperty.Register(
        nameof(Gap), typeof(double), typeof(CardPanel), new FrameworkPropertyMetadata(12d, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public static readonly DependencyProperty MostColumnsProperty = DependencyProperty.Register(
        nameof(MostColumns), typeof(int), typeof(CardPanel), new FrameworkPropertyMetadata(2, FrameworkPropertyMetadataOptions.AffectsMeasure));

    /// <summary>What a card needs before another one may stand beside it.</summary>
    public double LeastWidth
    {
        get => (double)GetValue(LeastWidthProperty);
        set => SetValue(LeastWidthProperty, value);
    }

    public double Gap
    {
        get => (double)GetValue(GapProperty);
        set => SetValue(GapProperty, value);
    }

    public int MostColumns
    {
        get => (int)GetValue(MostColumnsProperty);
        set => SetValue(MostColumnsProperty, value);
    }

    private (int Columns, double Width) Fit(double width)
    {
        var most = Math.Min(MostColumns, Math.Max(1, InternalChildren.Count));
        var columns = double.IsInfinity(width) ? most : Math.Clamp((int)((width + Gap) / (LeastWidth + Gap)), 1, most);

        return (columns, double.IsInfinity(width) ? LeastWidth : Math.Max(0, (width - ((columns - 1) * Gap)) / columns));
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var (columns, width) = Fit(availableSize.Width);
        var cards = InternalChildren.Cast<UIElement>().ToArray();

        foreach (var card in cards)
        {
            card.Measure(new Size(width, double.PositiveInfinity));
        }

        var rows = cards.Chunk(columns).Select(row => row.Max(card => card.DesiredSize.Height)).ToArray();

        return new Size((columns * width) + ((columns - 1) * Gap), rows.Sum() + (Math.Max(0, rows.Length - 1) * Gap));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var (columns, width) = Fit(finalSize.Width);
        var top = 0d;

        foreach (var row in InternalChildren.Cast<UIElement>().Chunk(columns))
        {
            var height = row.Max(card => card.DesiredSize.Height);

            for (var column = 0; column < row.Length; column++)
            {
                row[column].Arrange(new Rect(column * (width + Gap), top, width, height));
            }

            top += height + Gap;
        }

        return finalSize;
    }
}
