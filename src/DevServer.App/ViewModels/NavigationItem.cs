using CommunityToolkit.Mvvm.ComponentModel;

namespace DevServer.App.ViewModels;

/// <summary>
/// One destination in the shell's navigation rail.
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
