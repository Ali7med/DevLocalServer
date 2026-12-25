using System.Windows.Controls;
using DevServer.App.Presentation;
using DevServer.App.ViewModels;

namespace DevServer.App.Views;

/// <summary>"About and storage" in Settings. It measures when it comes on the screen, and stops when it is left.</summary>
public partial class StorageView : UserControl
{
    public StorageView()
    {
        InitializeComponent();

        this.Follow<StorageViewModel>(
            shown: viewModel =>
            {
                if (viewModel.MeasureCommand.CanExecute(null))
                {
                    viewModel.MeasureCommand.Execute(null);
                }
            },
            left: viewModel => viewModel.MeasureCancelCommand.Execute(null));
    }
}
