using DevServer.App.Resources;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.ProjectManager;
using Microsoft.Extensions.Logging;

namespace DevServer.App.ViewModels;

/// <summary>What becomes of a Project's database when the Project is removed.</summary>
public sealed partial class ProjectsViewModel
{
    /// <summary>The database its settings name for certain, or null: then the question does not speak of one.</summary>
    private async Task<ProjectDatabaseUse?> DatabaseOfAsync(ProjectId project)
    {
        try
        {
            return await _databases.OfAsync(project).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            // It only adds to the question, and nothing is done to a database that was not found.
            _log.LogError(ex, "The database of project {Project} could not be looked for", project.Value);
            return null;
        }
    }

    /// <summary>It stays unless the user chooses otherwise, and that is not offered while another Project uses it.</summary>
    private ProjectBelonging? BelongingOf(ProjectDatabaseUse? use) => use is null ? null : new ProjectBelonging(
        new ApprovalEffect
        {
            Kind = use.IsShared ? ApprovalEffectKind.KeepSharedDatabase : ApprovalEffectKind.KeepDatabase,
            Target = $"{use.Database.Name} ({use.Server})",
            PackageId = use.Database.Package,
        },
        use.IsShared ? null : token => _databases.DeleteAsync(use.Database, token));

    private void SayDeleted(ProjectRemovalReport report, ProjectDatabaseUse? use)
    {
        if (report.BelongingDeleted && use is not null)
        {
            _subject = null;
            NoticeMessage = Strings.Format(nameof(Strings.Projects_DatabaseDeleted), use.Database.Name);
        }
    }
}
