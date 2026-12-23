using System.Windows.Controls;
using DevServer.App.ViewModels;

namespace DevServer.App.Views;

/// <summary>The package list. Bound entirely; the one line of logic here is explained below.</summary>
public partial class PackagesView : UserControl
{
    public PackagesView()
    {
        InitializeComponent();

        // View wiring, not behaviour: the view is telling the view model that it is now on
        // screen, and the view model decides what that means. Reading the list from the
        // view model's constructor instead would start work before anything could show that
        // it was happening — and would put input/output in a constructor, which
        // 14-SOLUTION_ARCHITECTURE.md §14.2 keeps out of the path that builds the container.
        //
        // The command refuses to run a second time while it is running, so a Loaded raised
        // again by re-parenting re-reads at worst once, which is what the button beside the
        // list does anyway.
        Loaded += async (_, _) =>
        {
            if (DataContext is not PackagesViewModel viewModel)
            {
                return;
            }

            viewModel.Attach();

            if (viewModel.LoadCommand.CanExecute(null))
            {
                await viewModel.LoadCommand.ExecuteAsync(null).ConfigureAwait(true);
            }

            // After the list, which is answered from this machine and must not wait for a network.
            await viewModel.CheckVersionsWhenDueAsync(DateTimeOffset.UtcNow).ConfigureAwait(true);
        };

        Unloaded += (_, _) => (DataContext as PackagesViewModel)?.Detach();
    }
}
