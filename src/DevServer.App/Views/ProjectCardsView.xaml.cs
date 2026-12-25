using System.Collections;
using System.Windows;
using System.Windows.Controls;

namespace DevServer.App.Views;

/// <summary>Projects as cards that open their page (CR-88). Bound entirely.</summary>
public partial class ProjectCardsView : UserControl
{
    public static readonly DependencyProperty ItemsProperty = DependencyProperty.Register(nameof(Items), typeof(IEnumerable), typeof(ProjectCardsView));

    public ProjectCardsView() => InitializeComponent();

    /// <summary>Which projects are shown.</summary>
    public IEnumerable? Items
    {
        get => (IEnumerable?)GetValue(ItemsProperty);
        set => SetValue(ItemsProperty, value);
    }

    /// <summary>The list itself, for whoever has to know which cards can be seen.</summary>
    internal ItemsControl List => Cards;
}
