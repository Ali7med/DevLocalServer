using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using DevServer.App.Presentation;
using DevServer.App.ViewModels;

namespace DevServer.App.Views;

/// <summary>The Projects page. Bound entirely; the wiring here is explained below.</summary>
public partial class ProjectsView : UserControl
{
    public ProjectsView()
    {
        InitializeComponent();

        // Only while somebody can see it: a window in the taskbar asks nothing (CR-88).
        var look = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(5) };
        look.Tick += async (_, _) =>
        {
            if (DataContext is ProjectsViewModel viewModel && IsVisible && Window.GetWindow(this)?.WindowState is not (null or WindowState.Minimized))
            {
                await viewModel.LookAgainAsync().ConfigureAwait(true);
            }
        };

        // The same wiring PackagesView uses: the view tells the view model it is now on
        // screen, and the view model decides what that means. Reading the list is not
        // starting anything, so there is no reason to withhold it behind a manual refresh.
        this.Follow<ProjectsViewModel>(
            shown: viewModel =>
            {
                viewModel.AttachForms();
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
                viewModel.DetachForms();
            });
    }
}
