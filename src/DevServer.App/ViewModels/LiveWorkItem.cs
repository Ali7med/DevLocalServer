using CommunityToolkit.Mvvm.ComponentModel;
using DevServer.App.Presentation;
using DevServer.Core.Abstractions;

namespace DevServer.App.ViewModels;

/// <summary>One thing that is being downloaded or installed now, wherever a page shows it (CR-87).</summary>
public sealed partial class LiveWorkItem(string key, DownloadSubject subject) : ObservableObject
{
    internal string Key { get; } = key;

    public string IconKey { get; } = subject.Package?.Value ?? string.Empty;

    [ObservableProperty]
    private string name = subject.Name;

    [ObservableProperty]
    private PackageOperationProgress? progress;

    /// <summary>How fast its file arrives. Empty while none does.</summary>
    [ObservableProperty]
    private string speed = string.Empty;

    internal void Show(PackageOperationProgress value, long rate)
    {
        Progress = value;
        Speed = rate > 0 ? RateChart.PerSecond(rate) : string.Empty;
    }
}
