using System.Windows.Controls;
using System.Windows.Threading;
using DevServer.App.Presentation;
using DevServer.App.ViewModels;

namespace DevServer.App.Views;

/// <summary>The mail the projects send. Opening this page opens the mail.</summary>
public partial class MailView : UserControl
{
    /// <summary>
    /// Who goes down the menu with the arrow keys comes past this page, and wanted neither a server nor a browser in front
    /// of the window. Who chose it does not notice the moment.
    /// </summary>
    internal static readonly TimeSpan Passing = TimeSpan.FromMilliseconds(400);

    public MailView()
    {
        InitializeComponent();

        var stays = new DispatcherTimer { Interval = Passing };
        stays.Tick += (_, _) =>
        {
            stays.Stop();

            if (DataContext is MailViewModel viewModel && viewModel.OpenCommand.CanExecute(null))
            {
                viewModel.OpenCommand.Execute(null);
            }
        };

        this.Follow<MailViewModel>(shown: _ => stays.Start(), left: _ => stays.Stop());
    }
}
