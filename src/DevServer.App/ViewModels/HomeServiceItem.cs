using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevServer.Core.Modules.ServiceManager;

namespace DevServer.App.ViewModels;

/// <summary>One service on the overview, with a detail that opens on request.</summary>
public sealed partial class HomeServiceItem(ServiceSubject subject, string packageName) : ServiceRowItem(subject, packageName)
{
    [ObservableProperty]
    private bool isInfoOpen;

    [RelayCommand]
    private void ToggleInfo() => IsInfoOpen = !IsInfoOpen;
}
