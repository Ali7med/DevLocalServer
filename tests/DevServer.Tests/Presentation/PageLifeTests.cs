using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using DevServer.App.Presentation;
using Xunit;

namespace DevServer.Tests.Presentation;

/// <summary>
/// That a page stops listening once it is left. Every page asked itself for its view model at that moment, when
/// WPF had taken it away already, so none ever did (CR-88).
/// </summary>
public sealed class PageLifeTests
{
    private static readonly List<string> Told = [];

    /// <summary>A page as the shell makes them: by a template, with what it shows for its data context.</summary>
    private sealed class Page : Border
    {
        public Page()
        {
            this.Follow<string>(shown => Told.Add($"{shown} shown"), left => Told.Add($"{left} left"));
            Unloaded += (_, _) => Told.Add($"its data context: {DataContext ?? "gone"}");
        }
    }

    [Fact]
    public void A_page_is_told_when_it_is_shown_and_when_it_is_left() => OnWindowThread(() =>
    {
        Told.Clear();
        var place = new ContentControl { ContentTemplate = new DataTemplate { VisualTree = new FrameworkElementFactory(typeof(Page)) } };
        using var window = new HwndSource(new HwndSourceParameters("test") { WindowStyle = 0, Width = 100, Height = 100 }) { RootVisual = place };

        place.Content = "first";
        Settle();
        Assert.Equal(["first shown"], Told);

        // Another page of another kind takes its place.
        place.ContentTemplate = null;
        place.Content = new Border();
        Settle();
        Assert.Equal(["first shown", "first left", "its data context: gone"], Told);
    });

    [Fact]
    public void A_page_that_gets_something_else_to_show_leaves_the_first() => OnWindowThread(() =>
    {
        Told.Clear();
        var page = new Page { DataContext = "first" };
        using var window = new HwndSource(new HwndSourceParameters("test") { WindowStyle = 0, Width = 100, Height = 100 }) { RootVisual = page };
        Settle();

        // WPF says it once more when nothing was left in between.
        page.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
        Assert.Equal(["first shown"], Told);

        page.DataContext = "second";
        page.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
        Assert.Equal(["first shown", "first left", "second shown"], Told);
    });

    [Fact]
    public void A_page_that_is_replaced_by_another_of_its_kind_is_left_and_the_other_shown() => OnWindowThread(() =>
    {
        // WPF keeps the view of the first and gives it the data of the second, without a word about either.
        Told.Clear();
        var place = new ContentControl { ContentTemplate = new DataTemplate { VisualTree = new FrameworkElementFactory(typeof(Page)) }, Content = "first" };
        using var window = new HwndSource(new HwndSourceParameters("test") { WindowStyle = 0, Width = 100, Height = 100 }) { RootVisual = place };
        Settle();

        place.Content = "second";
        Settle();
        Assert.Equal(["first shown", "first left", "second shown"], Told);
    });

    [Fact]
    public void No_page_does_it_by_itself()
    {
        var views = Path.Combine(SolutionRoot(), "src", "DevServer.App", "Views");

        Assert.All(
            Directory.GetFiles(views, "*.cs", SearchOption.AllDirectories),
            file => Assert.DoesNotContain("Unloaded +=", File.ReadAllText(file), StringComparison.Ordinal));
    }

    private static string SolutionRoot()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);

        while (current is not null && !File.Exists(Path.Combine(current.FullName, "DevServer.slnx")))
        {
            current = current.Parent;
        }

        return current?.FullName ?? throw new DirectoryNotFoundException($"No DevServer.slnx above {AppContext.BaseDirectory}.");
    }

    /// <summary>Lets everything that waits happen, which is when WPF tells pages about their life.</summary>
    private static void Settle() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);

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
            finally
            {
                Dispatcher.CurrentDispatcher.InvokeShutdown();
            }
        });

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        failure?.Throw();
    }
}
