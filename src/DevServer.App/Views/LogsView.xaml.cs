using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using DevServer.App.Presentation;
using DevServer.App.ViewModels;

namespace DevServer.App.Views;

/// <summary>
/// The Logs screen. What is decided here is only where the lines are scrolled to, which is the
/// one thing about them a view model cannot know.
/// </summary>
public partial class LogsView : UserControl
{
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };

    private ScrollViewer? _scroller;

    /// <summary>Whether the newest line is in view, and is to stay so.</summary>
    private bool _atEnd = true;

    public LogsView()
    {
        InitializeComponent();

        LinesList.CommandBindings.Add(new CommandBinding(
            ApplicationCommands.Copy, (_, _) => (DataContext as LogsViewModel)?.CopyCommand.Execute(LinesList.SelectedItems)));

        _timer.Tick += async (_, _) =>
        {
            if (DataContext is LogsViewModel viewModel)
            {
                await viewModel.FollowAsync().ConfigureAwait(true);
            }
        };

        this.Follow<LogsViewModel>(
            shown: viewModel =>
            {
                viewModel.PropertyChanged += OnViewModelChanged;
                viewModel.LoadCommand.Execute(null);
                _timer.Start();
            },
            left: viewModel =>
            {
                _timer.Stop();
                viewModel.PropertyChanged -= OnViewModelChanged;
            });

        LinesList.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler(OnScrolled));
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        // Another log, another search: the end of it is what was asked for.
        if (e.PropertyName is nameof(LogsViewModel.Selected) or nameof(LogsViewModel.Search) or nameof(LogsViewModel.Filter))
        {
            _atEnd = true;
        }
    }

    private void OnScrolled(object sender, ScrollChangedEventArgs e)
    {
        _scroller ??= e.OriginalSource as ScrollViewer ?? Find(LinesList);

        // Longer or taller: the lines moved and not the user.
        if (e.ExtentHeightChange != 0 || e.ViewportHeightChange != 0)
        {
            if (_atEnd)
            {
                _scroller?.ScrollToEnd();
            }
        }
        else if (e.VerticalChange != 0)
        {
            _atEnd = e.VerticalOffset >= e.ExtentHeight - e.ViewportHeight - 2;
        }

        ToEnd.Visibility = _atEnd ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>Whoever opens a stack trace reads it from its beginning, and is not taken to the end of the log.</summary>
    private void OnToggleTrace(object sender, RoutedEventArgs e) => _atEnd = false;

    private void OnToEnd(object sender, RoutedEventArgs e)
    {
        _atEnd = true;
        _scroller?.ScrollToEnd();
        ToEnd.Visibility = Visibility.Collapsed;
    }

    private static ScrollViewer? Find(DependencyObject parent)
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child = VisualTreeHelper.GetChild(parent, index);

            if ((child as ScrollViewer ?? Find(child)) is { } found)
            {
                return found;
            }
        }

        return null;
    }
}
