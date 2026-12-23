using System.Windows.Controls;
using DevServer.App.ViewModels;

namespace DevServer.App.Views;

/// <summary>What pages show with dump() and dd() (CR-72).</summary>
public partial class DumpsView : UserControl
{
    public DumpsView()
    {
        InitializeComponent();

        Loaded += async (_, _) =>
        {
            if (DataContext is DumpsViewModel viewModel)
            {
                await viewModel.AttachAsync().ConfigureAwait(true);
            }
        };

        Unloaded += (_, _) => (DataContext as DumpsViewModel)?.Detach();
    }
}
