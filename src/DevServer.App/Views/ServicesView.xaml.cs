using System.Windows.Controls;
using DevServer.App.ViewModels;

namespace DevServer.App.Views;

/// <summary>The services screen. Bound entirely; the one line of logic here is explained below.</summary>
public partial class ServicesView : UserControl
{
    public ServicesView()
    {
        InitializeComponent();

        // The same wiring PackagesView uses. Reading which services exist starts none of them.
        Loaded += (_, _) =>
        {
            if (DataContext is ServicesViewModel viewModel &&
                viewModel.LoadCommand.CanExecute(null))
            {
                viewModel.LoadCommand.Execute(null);
            }
        };
    }
}
