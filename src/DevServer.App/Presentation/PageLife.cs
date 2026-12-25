using System.Windows;

namespace DevServer.App.Presentation;

/// <summary>Tells the view model of a page when the page is on the screen, and when it was left.</summary>
internal static class PageLife
{
    /// <remarks>
    /// What was shown is kept here until it is left. By the time WPF tells a page that it was taken off the
    /// screen it has taken the page's data context away as well: the pages asked for it then, found nothing, and
    /// went on listening to everything for as long as DevServer ran (CR-88).
    /// </remarks>
    public static void Follow<TViewModel>(this FrameworkElement page, Action<TViewModel> shown, Action<TViewModel> left)
        where TViewModel : class
    {
        ArgumentNullException.ThrowIfNull(page);

        TViewModel? current = null;

        page.Loaded += (_, _) => Show();

        // One page after another of the same kind, faster than WPF draws them: it keeps the first one's view and
        // only gives it the other's data, so nothing is loaded and nothing unloaded.
        page.DataContextChanged += (_, _) =>
        {
            if (page.IsLoaded)
            {
                Show();
            }
        };

        page.Unloaded += (_, _) =>
        {
            if (current is { } viewModel)
            {
                current = null;
                left(viewModel);
            }
        };

        void Show()
        {
            // WPF says it again when a page is moved to another parent, and nothing was left then.
            if (page.DataContext is not TViewModel viewModel || ReferenceEquals(viewModel, current))
            {
                return;
            }

            if (current is { } before)
            {
                left(before);
            }

            current = viewModel;
            shown(viewModel);
        }
    }
}
