using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using DevServer.App.Resources;

namespace DevServer.App.Presentation;

/// <summary>
/// The speed of one download over the last seconds, newest at the right (CR-85). One line and nothing to
/// tell apart, so it needs no legend; pointing at it says how fast it was then.
/// </summary>
/// <remarks>Time runs from left to right in every language, so the view keeps it left-to-right.</remarks>
public sealed class RateChart : FrameworkElement
{
    /// <summary>The least time across, so that the first seconds do not fill the whole width.</summary>
    internal const int LeastSeconds = 60;

    private const double LabelGap = 4;
    private const double Dot = 4;

    public static readonly DependencyProperty RatesProperty = Register<IReadOnlyList<long>>(nameof(Rates), []);
    public static readonly DependencyProperty LineBrushProperty = Register<Brush>(nameof(LineBrush), Brushes.Black);
    public static readonly DependencyProperty GridBrushProperty = Register<Brush>(nameof(GridBrush), Brushes.LightGray);
    public static readonly DependencyProperty TextBrushProperty = Register<Brush>(nameof(TextBrush), Brushes.Gray);
    public static readonly DependencyProperty SurfaceBrushProperty = Register<Brush>(nameof(SurfaceBrush), Brushes.White);

    private Point? _pointer;

    public IReadOnlyList<long> Rates
    {
        get => (IReadOnlyList<long>)GetValue(RatesProperty);
        set => SetValue(RatesProperty, value);
    }

    public Brush LineBrush
    {
        get => (Brush)GetValue(LineBrushProperty);
        set => SetValue(LineBrushProperty, value);
    }

    public Brush GridBrush
    {
        get => (Brush)GetValue(GridBrushProperty);
        set => SetValue(GridBrushProperty, value);
    }

    public Brush TextBrush
    {
        get => (Brush)GetValue(TextBrushProperty);
        set => SetValue(TextBrushProperty, value);
    }

    /// <summary>What it is drawn on, for the ring around the point and behind what it says.</summary>
    public Brush SurfaceBrush
    {
        get => (Brush)GetValue(SurfaceBrushProperty);
        set => SetValue(SurfaceBrushProperty, value);
    }

    /// <summary>The top of the scale: the next 1, 2 or 5 of its unit above the fastest second.</summary>
    internal static long Top(long fastest)
    {
        const long Least = 1024;
        long unit = Least;

        while (fastest >= unit * 1024)
        {
            unit *= 1024;
        }

        foreach (var part in new[] { 1, 2, 5, 10, 20, 50, 100, 200, 500 })
        {
            if (fastest <= unit * part)
            {
                return unit * part;
            }
        }

        return unit * 1024;
    }

    protected override void OnRender(DrawingContext drawing)
    {
        // Filled with nothing, so that the pointer is felt between the line and the grid.
        drawing.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));

        var rates = Rates ?? [];
        var top = Top(rates.Count == 0 ? 0 : rates.Max());
        var marks = new[] { 0d, 0.5, 1d }.Select(part => (Part: part, Text: Text(part > 0 ? PerSecond((long)(top * part)) : "0"))).ToArray();

        // The numbers have a column of their own, so that the line never runs through them.
        var left = marks.Max(mark => mark.Text.Width) + LabelGap;
        var rowHeight = marks[0].Text.Height;
        var plot = new Rect(left, rowHeight / 2, Math.Max(0, RenderSize.Width - left), Math.Max(0, RenderSize.Height - (1.5 * rowHeight) - LabelGap));

        if (plot.Width < 1 || plot.Height < 1)
        {
            return;
        }

        var grid = new Pen(GridBrush, 1);

        foreach (var (part, label) in marks)
        {
            var y = Math.Round(plot.Bottom - (plot.Height * part)) + 0.5;
            drawing.DrawLine(grid, new Point(plot.Left, y), new Point(plot.Right, y));
            Write(label, 0, y - (rowHeight / 2));
        }

        var oldest = Text(Strings.Format(nameof(Strings.Downloads_Ago), TimeText.Of(TimeSpan.FromSeconds(Math.Max(LeastSeconds, rates.Count)))));
        var now = Text(Strings.Downloads_Now);
        Write(oldest, plot.Left, RenderSize.Height - rowHeight);
        Write(now, plot.Right - now.Width, RenderSize.Height - rowHeight);

        if (rates.Count == 0)
        {
            return;
        }

        var points = rates.Select((rate, index) => At(plot, rates.Count, index, rate, top)).ToArray();

        // One second alone is a point and no line.
        if (points.Length > 1)
        {
            var fill = LineBrush.CloneCurrentValue();
            fill.Opacity = 0.14;
            drawing.DrawGeometry(fill, null, Shape(points, plot.Bottom));
            drawing.DrawGeometry(null, new Pen(LineBrush, 2) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, Shape(points, null));
        }

        if (_pointer is { } pointer)
        {
            var index = Nearest(points, pointer.X);
            var at = points[index];
            drawing.DrawLine(grid, new Point(at.X, plot.Top), new Point(at.X, plot.Bottom));
            Mark(at);
            Say(at, rates[index], rates.Count - index);
        }
        else
        {
            Mark(points[^1]);
        }

        void Mark(Point at) => drawing.DrawEllipse(LineBrush, new Pen(SurfaceBrush, 2), at, Dot + 1, Dot + 1);

        void Say(Point at, long rate, int secondsAgo)
        {
            const double Padding = 6;
            var text = Text(Strings.Format(nameof(Strings.Downloads_Chart_Point), PerSecond(rate), TimeText.Of(TimeSpan.FromSeconds(secondsAgo))));
            var box = new Rect(0, 0, text.Width + (2 * Padding), text.Height + Padding);

            // On the side with room for it.
            box.X = at.X + Dot + Padding + box.Width <= plot.Right ? at.X + Dot + Padding : Math.Max(plot.Left, at.X - Dot - Padding - box.Width);
            box.Y = Math.Clamp(at.Y - (box.Height / 2), 0, Math.Max(0, plot.Bottom - box.Height));
            drawing.DrawRoundedRectangle(SurfaceBrush, grid, box, 4, 4);
            Write(text, box.X + Padding, box.Y + (Padding / 2));
        }

        // From its left edge in both directions: a text that runs from right to left is placed by its right one.
        void Write(FormattedText text, double x, double y) =>
            drawing.DrawText(text, new Point(text.FlowDirection == FlowDirection.RightToLeft ? x + text.Width : x, y));
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        _pointer = e.GetPosition(this);
        InvalidateVisual();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        _pointer = null;
        InvalidateVisual();
    }

    internal static string PerSecond(long rate) => Strings.Format(nameof(Strings.Downloads_PerSecond), SizeText.Of(rate));

    private static Point At(Rect plot, int count, int index, long rate, long top)
    {
        // Room for the point and its ring at the right.
        var width = Math.Max(0, plot.Width - Dot - 2);
        var across = Math.Max(LeastSeconds, count) - 1;

        return new Point(plot.Left + width - ((count - 1 - index) * width / across), plot.Bottom - (plot.Height * rate / top));
    }

    private static int Nearest(Point[] points, double x)
    {
        var nearest = points.Length - 1;

        for (var index = points.Length - 2; index >= 0 && Math.Abs(points[index].X - x) <= Math.Abs(points[nearest].X - x); index--)
        {
            nearest = index;
        }

        return nearest;
    }

    /// <param name="floor">Where the filled shape ends below, or null for the line alone.</param>
    private static StreamGeometry Shape(Point[] points, double? floor)
    {
        var shape = new StreamGeometry();

        using (var draw = shape.Open())
        {
            draw.BeginFigure(floor is { } from ? new Point(points[0].X, from) : points[0], floor is not null, floor is not null);
            draw.PolyLineTo(floor is { } to ? [.. points, new Point(points[^1].X, to)] : [.. points.Skip(1)], true, true);
        }

        shape.Freeze();
        return shape;
    }

    private FormattedText Text(string text) => new(
        text,
        CultureInfo.CurrentUICulture,
        CultureInfo.CurrentUICulture.TextInfo.IsRightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight,
        new Typeface((FontFamily)GetValue(System.Windows.Documents.TextElement.FontFamilyProperty), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal),
        11,
        TextBrush,

        // The digits of every other number on the page.
        new NumberSubstitution(NumberCultureSource.Override, CultureInfo.GetCultureInfo("en-US"), NumberSubstitutionMethod.European),
        VisualTreeHelper.GetDpi(this).PixelsPerDip);

    private static DependencyProperty Register<T>(string name, T value) => DependencyProperty.Register(
        name, typeof(T), typeof(RateChart), new FrameworkPropertyMetadata(value, FrameworkPropertyMetadataOptions.AffectsRender));
}
