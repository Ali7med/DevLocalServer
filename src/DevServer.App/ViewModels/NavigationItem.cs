using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;

namespace DevServer.App.ViewModels;

/// <summary>
/// One destination in the shell's navigation rail, or one of the tabs such a destination has.
/// </summary>
/// <param name="title">
/// Already localized. Resolved when the shell is built, which is also when the shell is
/// rebuilt after a language change — so the rail follows the language with it.
/// </param>
/// <param name="viewModelType">The view model the destination resolves to.</param>
public sealed partial class NavigationItem(string title, Type viewModelType) : ObservableObject
{
    public string Title { get; } = title;

    public Type ViewModelType { get; } = viewModelType;

    /// <summary>Pages that are opened from this one and are shown in its place, so they have no entry of their own.</summary>
    public IReadOnlyList<Type> Within { get; init; } = [];

    /// <summary>The pages this destination is made of. Empty for one that is a single page.</summary>
    public ObservableCollection<NavigationItem> Tabs { get; } = [];

    /// <summary>Whether it stands at the lower end of the menu, with what is not a place to work in.</summary>
    public bool IsAtFoot { get; init; }

    /// <summary>The page that was open here last, which is the one to come back to.</summary>
    internal Type Last { get; set; } = viewModelType;

    /// <summary>Whether it is the tab that is shown.</summary>
    [ObservableProperty]
    private bool isCurrent;

    /// <summary>Whether a page is shown here.</summary>
    internal bool Holds(Type page) => ViewModelType == page || Within.Contains(page) || Tabs.Any(tab => tab.Holds(page));

    /// <summary>The keys that lead here, which follow from its place in the menu. Null when it has none.</summary>
    public string? Keys
    {
        get;
        internal set => SetProperty(ref field, value);
    }

    /// <summary>What goes on there now, in a few letters. Empty while nothing does (CR-87).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRunning))]
    private string running = string.Empty;

    public bool IsRunning => Running.Length > 0;

    [ObservableProperty]
    private string runningHint = string.Empty;

    [ObservableProperty]
    private bool isPaused;

    /// <summary>What happened there since the user last looked. Empty once they have.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNews))]
    private string news = string.Empty;

    public bool HasNews => News.Length > 0;

    [ObservableProperty]
    private string newsHint = string.Empty;

    [ObservableProperty]
    private bool isBadNews;

    /// <summary>What a screen reader says of the row.</summary>
    public override string ToString() => string.Join(", ", new[] { Title, RunningHint, NewsHint }.Where(part => part.Length > 0));
}
