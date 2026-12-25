using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using DevServer.App.Presentation;
using DevServer.App.ViewModels;

namespace DevServer.App.Views;

/// <summary>Home. Bound entirely, but for saying when somebody can see it.</summary>
public partial class HomeView : UserControl
{
    public HomeView()
    {
        InitializeComponent();

        // Only while somebody can see it: a window in the taskbar asks nothing.
        var look = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(5) };
        look.Tick += async (_, _) =>
        {
            if (DataContext is HomeViewModel viewModel && IsVisible && Window.GetWindow(this)?.WindowState is not (null or WindowState.Minimized))
            {
                await viewModel.LookAgainAsync().ConfigureAwait(true);
            }
        };

        // The view model decides what being shown means, which is to read and to start nothing (CR-16).
        this.Follow<HomeViewModel>(
            shown: viewModel =>
            {
                viewModel.Attach();
                look.Start();
            },
            left: viewModel =>
            {
                look.Stop();
                viewModel.Detach();
            });
    }
}
