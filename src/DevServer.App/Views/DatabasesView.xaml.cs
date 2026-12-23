using System.Windows.Controls;
using DevServer.App.ViewModels;

namespace DevServer.App.Views;

/// <summary>The databases and their backups. Bound entirely; showing it reads the list.</summary>
public partial class DatabasesView : UserControl
{
    public DatabasesView()
    {
        InitializeComponent();

        Loaded += (_, _) =>
        {
            if (DataContext is DatabasesViewModel viewModel && viewModel.LoadCommand.CanExecute(null))
            {
                viewModel.LoadCommand.Execute(null);
            }
        };
    }
}
