using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using DevServer.App.Presentation;
using DevServer.App.ViewModels;

namespace DevServer.App.Views;

/// <summary>The overview. Bound entirely; the one line of logic here is explained below.</summary>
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

        // View wiring, not behaviour: the view is telling the view model it is now on
        // screen, and the view model decides what that means — which is to read, and to
        // start nothing (CR-16). Reading from the view model's constructor instead would
        // begin work before anything could show it was happening, and would put
        // input/output in the path that builds the container
        // (14-SOLUTION_ARCHITECTURE.md §14.2).
        this.Follow<HomeViewModel>(
            shown: viewModel =>
            {
                viewModel.Attach();
                look.Start();

                if (viewModel.LoadCommand.CanExecute(null))
                {
                    viewModel.LoadCommand.Execute(null);
                }
            },
            left: viewModel =>
            {
                look.Stop();
                viewModel.Detach();
            });
    }
}
