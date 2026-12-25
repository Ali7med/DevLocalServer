using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;

namespace DevServer.App.Presentation;

/// <summary>One of several choices that does something as soon as it is chosen, such as a tab.</summary>
/// <remarks>
/// A screen reader does not click one of a group, it selects it, and WPF then only marks it: the tab looked chosen and
/// the page stayed the same. Here selecting it is a click.
/// </remarks>
public sealed class OptionButton : RadioButton
{
    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private sealed class Peer(OptionButton owner) : RadioButtonAutomationPeer(owner), ISelectionItemProvider
    {
        void ISelectionItemProvider.Select()
        {
            if (!IsEnabled())
            {
                throw new System.Windows.Automation.ElementNotEnabledException();
            }

            // Afterwards, as for a button: whoever asked does not wait for the page.
            owner.Dispatcher.InvokeAsync(owner.OnClick);
        }
    }
}
