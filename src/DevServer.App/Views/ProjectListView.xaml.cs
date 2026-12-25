using System.Collections.Specialized;
using System.Windows.Controls;
using System.Windows.Threading;
using DevServer.App.Presentation;
using DevServer.App.ViewModels;

namespace DevServer.App.Views;

/// <summary>Every project as a card that opens its page (CR-88). Bound entirely, but for saying which cards can be seen.</summary>
public partial class ProjectListView : UserControl
{
    private bool _isTelling;

    public ProjectListView()
    {
        InitializeComponent();

        // Finding out what a project lacks costs something, and is done for those that somebody can see.
        Scroll.ScrollChanged += (_, _) => TellSoon();
        IsVisibleChanged += (_, _) => TellSoon();
        ((INotifyCollectionChanged)Cards.List.Items).CollectionChanged += (_, _) => TellSoon();
    }

    /// <summary>Once the cards are drawn: before that none of them has a place.</summary>
    private void TellSoon()
    {
        if (!_isTelling)
        {
            _isTelling = true;
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
            {
                _isTelling = false;
                (DataContext as ProjectsViewModel)?.Sees(IsVisible ? SeenItems.Of<ProjectListItem>(Cards.List, Scroll) : []);
            });
        }
    }
}
