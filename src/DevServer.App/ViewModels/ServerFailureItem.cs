using CommunityToolkit.Mvvm.Input;
using DevServer.App.Presentation;
using DevServer.App.Resources;
using DevServer.App.Services;
using DevServer.Core.Abstractions;
using DevServer.Core.Modules.ServiceManager;
using DevServer.Core.Results;

namespace DevServer.App.ViewModels;

/// <summary>
/// A server that did not start, beside the failure of the row it is about: what it said, its log, and the settings
/// file it complains about.
/// </summary>
/// <remarks>One for every page that starts servers, so that none of them tells less than another.</remarks>
public sealed partial class ServerFailureItem(ServiceFailure failure, IFixes fixes, bool hasRun = false)
{
    /// <summary>Which server, and why in its own words.</summary>
    public string Text { get; } = FailureText.Describe(failure, hasRun);

    /// <summary>Whether it complains about a file the user may write in. A repair keeps what is written there.</summary>
    public bool HasSettingsFile => failure.SettingsFile is not null;

    /// <summary>The words of the two buttons, which are drawn by a style that outlives a change of language.</summary>
    public string SettingsFileText { get; } = Strings.Services_OpenSettingsFile;

    public string LogText { get; } = Strings.Services_ShowLog;

    [RelayCommand]
    private void ShowLog() => fixes.ShowLog(failure);

    [RelayCommand]
    private void OpenSettingsFile() => fixes.OpenSettingsFile(failure);

    /// <summary>What is known about the server these problems are about, or null when they are about none.</summary>
    internal static async Task<ServerFailureItem?> ForAsync(IFixes fixes, IReadOnlyList<Problem> problems, ServiceSubject? service = null, bool hasRun = false) =>
        await fixes.ExplainAsync(problems, service).ConfigureAwait(true) is { } known ? new ServerFailureItem(known, fixes, hasRun) : null;
}
