using System.Windows.Controls;
using DevServer.App.ViewModels;

namespace DevServer.App.Views;

/// <summary>The Diagnostics screen. Bound entirely; the one line of logic here is explained below.</summary>
public partial class DiagnosticsView : UserControl
{
    public DiagnosticsView()
    {
        InitializeComponent();

        // The same wiring ProjectsView and PackagesView use: the view tells the view model
        // it is now on screen, and the view model decides what that means. Running
        // diagnostics is not starting anything — IHealthMonitor changes nothing — so there
        // is no reason to withhold it behind a manual "Run" click the first time the screen
        // is reached.
        Loaded += (_, _) =>
        {
            if (DataContext is DiagnosticsViewModel viewModel &&
                viewModel.RunCommand.CanExecute(null))
            {
                viewModel.RunCommand.Execute(null);
            }
        };
    }
}
