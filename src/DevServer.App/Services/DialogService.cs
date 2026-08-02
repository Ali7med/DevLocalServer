using System.Windows;

namespace DevServer.App.Services;

/// <summary>The WPF realization of <see cref="IDialogService"/>.</summary>
internal sealed class DialogService : IDialogService
{
    public void ShowError(string title, string message)
    {
        var owner = Application.Current?.MainWindow;

        // The owner may not exist yet: a failure during startup is reported before any
        // window is shown, and an ownerless dialog is still better than a silent failure.
        if (owner is not null && owner.IsLoaded)
        {
            MessageBox.Show(owner, message, title, MessageBoxButton.OK, MessageBoxImage.Error);
        }
        else
        {
            MessageBox.Show(message, title, MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    public bool Confirm(string title, string message)
    {
        var owner = Application.Current?.MainWindow;

        // No is the default button. The dialog that appears for a destructive action must
        // not make "yes" the thing a held-down Enter key produces.
        var result = owner is not null && owner.IsLoaded
            ? MessageBox.Show(owner, message, title, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No)
            : MessageBox.Show(message, title, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);

        return result == MessageBoxResult.Yes;
    }
}
