using System.Windows.Controls;
using DevServer.App.ViewModels;

namespace DevServer.App.Views;

/// <summary>The catalog, browsed by category. Bound entirely; the one line of logic here is explained below.</summary>
public partial class PackageBrowserView : UserControl
{
    public PackageBrowserView()
    {
        InitializeComponent();

        // View wiring, not behaviour: the view is telling the view model that it is now on
        // screen, and the view model decides what that means. Reading from the view model's
        // constructor instead would start work before anything could show that it was
        // happening — and would put input/output in the path that builds the container,
        // which 14-SOLUTION_ARCHITECTURE.md §14.2 keeps it out of.
        //
        // The command refuses to run a second time while it is running, so a Loaded raised
        // again by re-parenting re-reads at worst once.
        Loaded += (_, _) =>
        {
            if (DataContext is not PackageBrowserViewModel viewModel)
            {
                return;
            }

            viewModel.Attach();

            if (viewModel.LoadCommand.CanExecute(null))
            {
                viewModel.LoadCommand.Execute(null);
            }
        };

        Unloaded += (_, _) => (DataContext as PackageBrowserViewModel)?.Detach();
    }
}
