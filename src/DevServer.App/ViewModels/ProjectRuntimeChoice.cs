using CommunityToolkit.Mvvm.ComponentModel;
using DevServer.App.Resources;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;

namespace DevServer.App.ViewModels;

/// <summary>What a Project's code runs on, and the versions it could run on instead (CR-60, CR-77).</summary>
public sealed partial class ProjectRuntimeChoice : ObservableObject
{
    private readonly Action<ProjectRuntimeChoice, string> _chosen;

    public ProjectRuntimeChoice(ProjectRuntime runtime, Action<ProjectRuntimeChoice, string> chosen)
    {
        ArgumentNullException.ThrowIfNull(runtime);

        PackageId = runtime.PackageId;
        Name = runtime.Name;
        Versions = runtime.Version is null ? [Strings.Projects_Runtime_None, .. runtime.Installed] : runtime.Installed;
        Current = runtime.Version ?? Strings.Projects_Runtime_None;

        // The field and not the property: nobody chose anything yet.
        version = Current;
        _chosen = chosen;
    }

    public PackageId PackageId { get; }

    public string Name { get; }

    public IReadOnlyList<string> Versions { get; }

    /// <summary>What the Project uses now.</summary>
    public string Current { get; }

    [ObservableProperty]
    private string? version;

    partial void OnVersionChanged(string? value)
    {
        if (value is not null && value != Current && value != Strings.Projects_Runtime_None)
        {
            _chosen(this, value);
        }
    }
}
