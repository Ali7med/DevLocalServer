using DevServer.Core.Modules.ServiceManager;

namespace DevServer.App.ViewModels;

/// <summary>One row of the services page.</summary>
public sealed class ServiceListItem(ServiceSubject subject, string packageName) : ServiceRowItem(subject, packageName)
{
    /// <summary>The folder a web server publishes, or empty for a service that publishes none.</summary>
    public string RootFolder =>
        Subject.ConfigurationValues.GetValueOrDefault(PackagesViewModel.RootFolderName) ?? string.Empty;

    public bool HasRootFolder => RootFolder.Length > 0;
}
