using System.Windows.Controls;
using DevServer.App.ViewModels;

namespace DevServer.App.Views;

/// <summary>The Environments screen. Bound entirely; the one line of logic here is explained below.</summary>
public partial class EnvironmentsView : UserControl
{
    public EnvironmentsView()
    {
        InitializeComponent();

        // The same wiring PackagesView uses: the view tells the view model it is now on
        // screen, and the view model decides what that means. Reading the list is not
        // starting anything (CR-16 is about services, not reads), so there is no reason to
        // withhold it behind a manual refresh the way Home and Packages don't either.
        Loaded += (_, _) =>
        {
            if (DataContext is EnvironmentsViewModel viewModel &&
                viewModel.LoadCommand.CanExecute(null))
            {
                viewModel.LoadCommand.Execute(null);
            }
        };
    }
}
