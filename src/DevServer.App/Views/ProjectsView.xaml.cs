using System.Windows.Controls;
using DevServer.App.ViewModels;

namespace DevServer.App.Views;

/// <summary>The Projects screen. Bound entirely; the one line of logic here is explained below.</summary>
public partial class ProjectsView : UserControl
{
    public ProjectsView()
    {
        InitializeComponent();

        // The same wiring PackagesView uses: the view tells the view model it is now on
        // screen, and the view model decides what that means. Reading the list is not
        // starting anything, so there is no reason to withhold it behind a manual refresh.
        Loaded += (_, _) =>
        {
            if (DataContext is not ProjectsViewModel viewModel)
            {
                return;
            }

            viewModel.Attach();

            if (viewModel.LoadCommand.CanExecute(null))
            {
                viewModel.LoadCommand.Execute(null);
            }
        };

        Unloaded += (_, _) => (DataContext as ProjectsViewModel)?.Detach();
    }
}
