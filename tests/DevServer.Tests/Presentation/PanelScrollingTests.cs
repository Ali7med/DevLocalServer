using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using DevServer.App.Presentation;
using Xunit;

namespace DevServer.Tests.Presentation;

public sealed class PanelScrollingTests
{
    private const int Down = -120;
    private const int Up = 120;

    [Fact]
    public void The_wheel_over_a_list_scrolls_the_page() => OnWindowThread(() =>
    {
        var list = List(height: double.NaN);
        var page = Page(list);

        Turn(list, Down);
        Assert.True(page.VerticalOffset > 0);

        Turn(list, Up);
        Assert.Equal(0, page.VerticalOffset);
    });

    [Fact]
    public void A_list_with_its_own_scroll_bar_keeps_the_wheel_until_its_end() => OnWindowThread(() =>
    {
        var list = List(height: 60);
        PanelScrolling.SetKeepsWheel(list, true);
        var page = Page(list);
        var inner = Inside<ScrollViewer>(list)!;

        Turn(list, Down);
        Assert.True(inner.VerticalOffset > 0);
        Assert.Equal(0, page.VerticalOffset);

        inner.ScrollToEnd();
        page.UpdateLayout();
        Turn(list, Down);
        Assert.True(page.VerticalOffset > 0);
    });

    private static ListBox List(double height) => new()
    {
        Height = height,
        ItemsSource = Enumerable.Range(1, 40).Select(number => $"row {number}").ToList(),
    };

    private static ScrollViewer Page(ListBox list)
    {
        var content = new StackPanel();
        content.Children.Add(list);
        content.Children.Add(new Border { Height = 1000 });

        var page = new ScrollViewer { Content = content };
        PanelScrolling.SetOwnsWheel(page, true);
        page.Measure(new Size(300, 200));
        page.Arrange(new Rect(0, 0, 300, 200));
        page.UpdateLayout();
        return page;
    }

    /// <summary>As Windows does it: down through the page first, then up from the row.</summary>
    private static void Turn(ListBox list, int delta)
    {
        var row = Inside<ListBoxItem>(list)!;
        var preview = Wheel(delta, UIElement.PreviewMouseWheelEvent);
        row.RaiseEvent(preview);

        if (!preview.Handled)
        {
            row.RaiseEvent(Wheel(delta, UIElement.MouseWheelEvent));
        }

        list.UpdateLayout();
        for (DependencyObject? parent = list; parent is not null; parent = VisualTreeHelper.GetParent(parent))
        {
            (parent as UIElement)?.UpdateLayout();
        }
    }

    private static MouseWheelEventArgs Wheel(int delta, RoutedEvent routed) =>
        new(Mouse.PrimaryDevice, Environment.TickCount, delta) { RoutedEvent = routed };

    private static T? Inside<T>(DependencyObject parent)
        where T : DependencyObject
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child = VisualTreeHelper.GetChild(parent, index);

            if ((child as T ?? Inside<T>(child)) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    private static void OnWindowThread(Action test)
    {
        ExceptionDispatchInfo? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                test();
            }
            catch (Exception exception)
            {
                failure = ExceptionDispatchInfo.Capture(exception);
            }
        });

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        failure?.Throw();
    }
}
