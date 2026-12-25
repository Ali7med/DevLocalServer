using System.Windows.Controls;
using DevServer.App.Presentation;
using DevServer.App.ViewModels;

namespace DevServer.App.Views;

/// <summary>The Diagnostics screen. Bound entirely; the one line of logic here is explained below.</summary>
public partial class DiagnosticsView : UserControl
{
    public DiagnosticsView()
    {
        InitializeComponent();

        // The view tells the view model that it is on screen. Checking is not starting anything, so nobody has to ask for
        // it the first time. Whoever comes back to something that was wrong wants to know whether it still is.
        this.Follow<DiagnosticsViewModel>(
            shown: viewModel =>
            {
                if (viewModel is not { HasRun: true, Findings.Count: 0 } && viewModel.RunCommand.CanExecute(null))
                {
                    viewModel.RunCommand.Execute(null);
                }
            },
            left: _ => { });
    }
}
