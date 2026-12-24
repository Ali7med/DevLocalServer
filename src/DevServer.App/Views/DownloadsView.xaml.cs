using System.Windows.Controls;
using System.Windows.Threading;
using DevServer.App.Presentation;
using DevServer.App.ViewModels;

namespace DevServer.App.Views;

/// <summary>What is downloaded now and what was before (CR-85).</summary>
public partial class DownloadsView : UserControl
{
    private readonly DispatcherTimer _everySecond = new() { Interval = TimeSpan.FromSeconds(1) };

    public DownloadsView()
    {
        InitializeComponent();
        _everySecond.Tick += (_, _) => (DataContext as DownloadsViewModel)?.Look();

        this.Follow<DownloadsViewModel>(
            shown: async viewModel =>
            {
                _everySecond.Start();
                await viewModel.AttachAsync().ConfigureAwait(true);
            },
            left: viewModel =>
            {
                _everySecond.Stop();
                viewModel.Detach();
            });
    }
}
