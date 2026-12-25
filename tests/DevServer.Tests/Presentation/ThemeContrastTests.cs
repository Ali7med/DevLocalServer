using System.Windows.Media;
using System.Xml.Linq;
using DevServer.Tests.Support;
using Xunit;

namespace DevServer.Tests.Presentation;

/// <summary>The colours of both themes, counted rather than looked at.</summary>
public sealed class ThemeContrastTests
{
    [Fact]
    public void The_contrast_is_counted_as_it_is_defined()
    {
        Assert.Equal(21, Contrast.Of(Colors.Black, Colors.White), 2);
        Assert.Equal(1, Contrast.Of(Colors.Red, Colors.Red), 2);
        Assert.Equal(4.48, Contrast.Of((Color)ColorConverter.ConvertFromString("#777777"), Colors.White), 2);
    }

    [Theory]
    [InlineData("Light")]
    [InlineData("Dark")]
    public void The_edge_of_a_field_can_be_seen_on_everything_a_field_is_on(string theme)
    {
        var colours = ColoursOf(theme);

        Assert.All(
            ["InputBrush", "InputHoverBrush", "WindowBrush", "SurfaceBrush", "SurfaceAltBrush", "SurfaceHoverBrush", "PopupBrush", "DialogBrush"],
            surface => Assert.True(
                Contrast.Of(colours["FieldBorderBrush"], colours[surface]) >= 3,
                $"{theme}: {colours["FieldBorderBrush"]} on {surface} is {Contrast.Of(colours["FieldBorderBrush"], colours[surface]):F2}"));
    }

    private static Dictionary<string, Color> ColoursOf(string theme) => XDocument
        .Load(RepositoryFiles.Path("src", "DevServer.App", "Resources", "Themes", $"{theme}.xaml"))
        .Descendants()
        .Where(element => element.Attribute("Color") is not null)
        .ToDictionary(
            element => element.Attributes().Single(attribute => attribute.Name.LocalName == "Key").Value,
            element => (Color)ColorConverter.ConvertFromString(element.Attribute("Color")!.Value));
}
