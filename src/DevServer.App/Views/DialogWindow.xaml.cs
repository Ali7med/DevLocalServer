using System.Windows;
using DevServer.App.Presentation;

namespace DevServer.App.Views;

/// <summary>A themed modal dialog: a report to acknowledge, or a question with two answers.</summary>
public partial class DialogWindow : Window
{
    public DialogWindow(DialogContent content)
    {
        ArgumentNullException.ThrowIfNull(content);

        InitializeComponent();

        DataContext = content;

        // The role decides the fill: an action that removes something the user has is drawn
        // as destructive, everything else as the primary action. Resolved here rather than
        // in a trigger because a trigger cannot swap which style a button is based on, and
        // restating the danger role's fill, line and foreground in markup would be the same
        // decision written twice.
        ConfirmButton.Style = (Style)FindResource(
            content.IsDestructive ? "DangerButton" : "PrimaryButton");

        if (content.DeclineLabel is null)
        {
            // A report: one way out, and every way out means the same thing. Escape and the
            // close verb both land on the single button, so nothing is left with no answer.
            DeclineButton.Visibility = Visibility.Collapsed;
            ConfirmButton.IsCancel = true;
            ConfirmButton.IsDefault = true;
        }
        else
        {
            // A question, and the answer that does nothing is the default one. Enter held
            // down, or pressed out of habit over a dialog the user has not read, must not
            // be what approves destroying something (C23: silence is a refusal).
            DeclineButton.IsDefault = true;
        }

        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoaded;

        // Focus starts on the answer that changes nothing, for the same reason it is the
        // default — and it starts somewhere visible, because a modal opened with focus
        // nowhere leaves a keyboard user pressing Tab to find out where they are.
        var landing = DeclineButton.Visibility == Visibility.Visible
            ? DeclineButton
            : ConfirmButton;

        landing.Focus();
    }

    private void OnConfirm(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
    }

    private void OnDecline(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }
}
