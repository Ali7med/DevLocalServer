using System.Windows.Controls;
using DevServer.App.Presentation;
using DevServer.App.ViewModels;

namespace DevServer.App.Views;

/// <summary>What pages show with dump() and dd() (CR-72).</summary>
public partial class DumpsView : UserControl
{
    public DumpsView()
    {
        InitializeComponent();

        this.Follow<DumpsViewModel>(
            shown: async viewModel => await viewModel.AttachAsync().ConfigureAwait(true),
            left: viewModel => viewModel.Detach());
    }
}
