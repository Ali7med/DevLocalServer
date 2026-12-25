using System.Windows;
using System.Windows.Controls;
using DevServer.App.Presentation;

namespace DevServer.App.Views;

/// <summary>A themed modal dialog: a report to acknowledge, or a question with two or three answers.</summary>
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

        Option.Visibility = content.OptionLabel is null ? Visibility.Collapsed : Visibility.Visible;
        AlternativeButton.Visibility = content.AlternativeLabel is null ? Visibility.Collapsed : Visibility.Visible;

        if (content.FurtherLabel is not null)
        {
            // Two ways to say yes need sentences and not words, so the answers stand under each other,
            // and the one that changes nothing comes last.
            Answers.Orientation = Orientation.Vertical;
            Answers.HorizontalAlignment = HorizontalAlignment.Stretch;
            Answers.Children.Remove(DeclineButton);
            Answers.Children.Add(DeclineButton);
            FurtherButton.Visibility = Visibility.Visible;
            ConfirmButton.Style = (Style)FindResource("SecondaryButton");
            ConfirmButton.Margin = default;
            FurtherButton.Margin = DeclineButton.Margin = (Thickness)FindResource("Space.StackGap");
        }

        Loaded += OnLoaded;
    }

    /// <summary>What the user chose. Closing the dialog in any other way is no answer.</summary>
    public DialogAnswer Answer { get; private set; }

    /// <summary>Whether what stands beside the answers was chosen with one that says yes.</summary>
    public bool IsOptionChosen => Option.IsChecked == true && Answer is not (DialogAnswer.None or DialogAnswer.Declined);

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
        Answer = DialogAnswer.Confirmed;
        DialogResult = true;
    }

    private void OnAlternative(object sender, RoutedEventArgs e)
    {
        Answer = DialogAnswer.Alternative;
        DialogResult = true;
    }

    private void OnFurther(object sender, RoutedEventArgs e)
    {
        Answer = DialogAnswer.Further;
        DialogResult = true;
    }

    private void OnDecline(object sender, RoutedEventArgs e)
    {
        Answer = DialogAnswer.Declined;
        DialogResult = false;
    }
}
