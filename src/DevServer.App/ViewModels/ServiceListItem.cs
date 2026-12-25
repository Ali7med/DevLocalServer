using DevServer.Core.Modules.ServiceManager;

namespace DevServer.App.ViewModels;

/// <summary>One row of the services page.</summary>
/// <param name="rootFolder">The folder a web server publishes, or empty for a service that publishes none.</param>
public sealed class ServiceListItem(ServiceSubject subject, string packageName, string rootFolder = "") : ServiceRowItem(subject, packageName)
{
    /// <summary>What its row stands under, together with the other versions of it.</summary>
    public ServicePackage Package => new(IconKey, PackageName);

    /// <summary>The folder a web server publishes, or empty for a service that publishes none.</summary>
    public string RootFolder { get; } = rootFolder;

    public bool HasRootFolder => RootFolder.Length > 0;
}

/// <summary>One application on the services page. Equal for all its versions, which is what puts them together.</summary>
public sealed record ServicePackage(string IconKey, string Name);
