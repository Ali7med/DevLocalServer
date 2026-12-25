using System.Windows;
using System.Windows.Controls;
using DevServer.App.Presentation;
using DevServer.Tests.Support;
using Xunit;

namespace DevServer.Tests.Presentation;

/// <summary>Which entries of a list somebody can see: only for those is found out what costs something.</summary>
public sealed class SeenItemsTests
{
    [Fact]
    public void Those_above_and_below_the_screen_are_not_seen() => WindowThread.Run(() =>
    {
        var list = new ItemsControl { ItemContainerStyle = new Style(typeof(ContentPresenter)) { Setters = { new Setter(FrameworkElement.HeightProperty, 100d) } } };
        var scroll = new ScrollViewer { Width = 200, Height = 250, Content = new StackPanel { Children = { new Border { Height = 50 }, list } } };

        for (var number = 0; number < 10; number++)
        {
            list.Items.Add($"{number}");
        }

        // Before it is drawn none has a place.
        Assert.Empty(SeenItems.Of<string>(list, scroll));

        Draw();
        Assert.Equal(["0", "1"], SeenItems.Of<string>(list, scroll));

        scroll.ScrollToVerticalOffset(200);
        Draw();
        Assert.Equal(["1", "2", "3"], SeenItems.Of<string>(list, scroll));

        void Draw()
        {
            scroll.Measure(new Size(200, 250));
            scroll.Arrange(new Rect(0, 0, 200, 250));
            scroll.UpdateLayout();
            WindowThread.Pump();
        }
    });
}
