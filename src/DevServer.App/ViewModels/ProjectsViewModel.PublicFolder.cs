using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevServer.App.Presentation;
using DevServer.App.Resources;
using DevServer.Core.Capabilities;
using DevServer.Core.Domain;
using DevServer.Core.Modules.ProjectManager;
using Microsoft.Extensions.Logging;

namespace DevServer.App.ViewModels;

/// <summary>Which folder of the open Project the browser opens.</summary>
/// <remarks>
/// It was one of any number of keys and values the user could write down, and the only one that anything read.
/// The others are kept as they are.
/// </remarks>
public sealed partial class ProjectsViewModel
{
    private int _publicFolderGeneration;

    /// <summary>The folder inside the Project, or empty when it is found by its first page.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PublicFolderText))]
    [NotifyCanExecuteChangedFor(nameof(FindPublicFolderCommand))]
    private string publicFolder = string.Empty;

    public string PublicFolderText => PublicFolder.Length == 0 ? Strings.Projects_PublicFolder_Found : ProblemText.LeftToRight(PublicFolder);

    private bool CanFindPublicFolder => CanActOnSelected && PublicFolder.Length > 0;

    private async Task LoadPublicFolderAsync(ProjectId? projectId)
    {
        var generation = ++_publicFolderGeneration;
        PublicFolder = string.Empty;

        if (projectId is not { } id)
        {
            return;
        }

        var read = await _projects.GetConfigurationAsync(id, CancellationToken.None).ConfigureAwait(true);

        if (generation == _publicFolderGeneration && read.Value is { } configuration)
        {
            PublicFolder = configuration.Values.GetValueOrDefault(ProjectSites.PublicFolderKey)?.Trim() ?? string.Empty;
        }
    }

    [RelayCommand(CanExecute = nameof(CanActOnSelected))]
    private async Task ChoosePublicFolderAsync()
    {
        if (Selected is not { } project || _dialogs.PickFolder(Strings.Projects_PublicFolder_Title, project.Location) is not { } chosen)
        {
            return;
        }

        var inside = Path.GetRelativePath(project.Location, chosen);

        if (Path.IsPathRooted(inside) || inside == ".." || inside.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
        {
            About(project.Id);
            StatusMessage = Strings.Projects_PublicFolder_Outside;
            return;
        }

        await SavePublicFolderAsync(project, inside.Replace(Path.DirectorySeparatorChar, '/')).ConfigureAwait(true);
    }

    [RelayCommand(CanExecute = nameof(CanFindPublicFolder))]
    private Task FindPublicFolderAsync() =>
        Selected is { } project ? SavePublicFolderAsync(project, string.Empty) : Task.CompletedTask;

    private async Task SavePublicFolderAsync(ProjectListItem project, string folder)
    {
        IsBusy = true;
        About(project.Id);

        try
        {
            var read = await _projects.GetConfigurationAsync(project.Id, CancellationToken.None).ConfigureAwait(true);

            // Unread settings are not written over.
            if (read.Value is not { } now)
            {
                StatusMessage = read.Problems.Count > 0 ? ProblemText.Describe(read.Problems[0]) : Strings.Projects_ConfigurationSaveFailed;
                return;
            }

            var values = new Dictionary<string, string>(now.Values, StringComparer.Ordinal);
            values.Remove(ProjectSites.PublicFolderKey);

            if (folder.Length > 0)
            {
                values[ProjectSites.PublicFolderKey] = folder;
            }

            var saved = await _projects
                .ConfigureAsync(new ConfigureProjectRequest { ProjectId = project.Id, Values = values }, CancellationToken.None)
                .ConfigureAwait(true);

            if (!saved.IsSuccess)
            {
                StatusMessage = saved.Problems.Count > 0 ? ProblemText.Describe(saved.Problems[0]) : Strings.Projects_ConfigurationSaveFailed;
                return;
            }

            if (Selected?.Id == project.Id)
            {
                PublicFolder = folder;
            }
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "The folder of {Project} could not be saved", project.Id.Value);
            StatusMessage = Strings.Projects_ConfigurationSaveFailed;
            return;
        }
        finally
        {
            IsBusy = false;
        }

        // The web server reads it when the Project starts, and does so also when it runs already.
        if (project.IsRunning)
        {
            await StartAsync(project, CancellationToken.None).ConfigureAwait(true);
        }
    }
}
