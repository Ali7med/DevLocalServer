using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using DevServer.App.ViewModels;

namespace DevServer.App.Views;

/// <summary>The details of the chosen Package (CR-59).</summary>
public partial class PackageDetailsView : UserControl
{
    public PackageDetailsView()
    {
        InitializeComponent();

        DataContextChanged += OnDataContextChanged;
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.OldValue is INotifyPropertyChanged previous)
        {
            PropertyChangedEventManager.RemoveHandler(previous, OnViewModelChanged, string.Empty);
        }

        if (e.NewValue is INotifyPropertyChanged current)
        {
            PropertyChangedEventManager.AddHandler(current, OnViewModelChanged, string.Empty);
        }
    }

    /// <summary>
    /// Back to the top when work starts, where its progress and its result are, and when another
    /// Package is chosen.
    /// </summary>
    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is PackagesViewModel viewModel &&
            ((e.PropertyName == nameof(PackagesViewModel.IsWorkingHere) && viewModel.IsWorkingHere) ||
             (e.PropertyName == nameof(PackagesViewModel.SelectedPackage) && !viewModel.IsBusy)))
        {
            Scroller.ScrollToTop();
        }
    }
}
