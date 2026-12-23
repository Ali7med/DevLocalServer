using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using DevServer.App.ViewModels;

namespace DevServer.App.Views;

/// <summary>The overview. Bound entirely; the one line of logic here is explained below.</summary>
public partial class HomeView : UserControl
{
    public HomeView()
    {
        InitializeComponent();

        // View wiring, not behaviour: the view is telling the view model it is now on
        // screen, and the view model decides what that means — which is to read, and to
        // start nothing (CR-16). Reading from the view model's constructor instead would
        // begin work before anything could show it was happening, and would put
        // input/output in the path that builds the container
        // (14-SOLUTION_ARCHITECTURE.md §14.2).
        //
        // The command refuses to run a second time while it is running, so a Loaded raised
        // again by re-parenting re-reads at worst once — which is what the Refresh button
        // beside the list does anyway.
        Loaded += (_, _) =>
        {
            if (DataContext is not HomeViewModel viewModel)
            {
                return;
            }

            viewModel.Attach();

            if (viewModel.LoadCommand.CanExecute(null))
            {
                viewModel.LoadCommand.Execute(null);
            }
        };

        Unloaded += (_, _) => (DataContext as HomeViewModel)?.Detach();

        // Only while somebody can see it: a window in the taskbar asks nothing.
        var look = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(5) };
        look.Tick += async (_, _) =>
        {
            if (DataContext is HomeViewModel viewModel && IsVisible && Window.GetWindow(this)?.WindowState is not (null or WindowState.Minimized))
            {
                await viewModel.LookAgainAsync().ConfigureAwait(true);
            }
        };
        Loaded += (_, _) => look.Start();
        Unloaded += (_, _) => look.Stop();
    }
}
