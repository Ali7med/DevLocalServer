using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DevServer.App.Presentation;
using Xunit;

namespace DevServer.Tests.Presentation;

/// <summary>The chart is really drawn: what it does wrong shows nowhere else, and ends the application (CR-85).</summary>
public sealed class RateChartTests
{
    [Theory]
    [InlineData("en-US")]
    [InlineData("ar-IQ")]
    public void It_is_drawn_with_nothing_one_second_and_two_minutes(string culture)
    {
        Exception? failure = null;
        var pixels = new List<int>();
        var thread = new Thread(() =>
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);

            try
            {
                pixels.AddRange(new long[][] { [], [0], [500_000], [0, 0, 0], [.. Enumerable.Range(0, 120).Select(second => second * 20_000L)] }.Select(Blue));
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        Assert.Null(failure);

        // Nothing without a second, a point with one, and with more a line and what is under it.
        Assert.Equal(0, pixels[0]);
        Assert.All(pixels[1..], count => Assert.True(count > 0));
        Assert.True(pixels[4] > 5 * pixels[2]);
    }

    /// <summary>How many points have the colour of the line, or of it over white.</summary>
    private static int Blue(long[] rates)
    {
        const int Width = 400;
        const int Height = 140;
        var chart = new RateChart { Rates = rates, LineBrush = Brushes.Blue, GridBrush = Brushes.LightGray, TextBrush = Brushes.Gray };
        chart.Measure(new Size(Width, Height));
        chart.Arrange(new Rect(0, 0, Width, Height));
        var bitmap = new RenderTargetBitmap(Width, Height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(chart);
        var bytes = new byte[Width * Height * 4];
        bitmap.CopyPixels(bytes, Width * 4, 0);

        return bytes.Chunk(4).Count(pixel => pixel[0] > pixel[2] + 20);
    }
}
