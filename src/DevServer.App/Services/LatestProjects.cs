using DevServer.Core.Abstractions;
using DevServer.Core.Domain;

namespace DevServer.App.Services;

/// <summary>Which projects the user was at last, for the menu of the tray icon.</summary>
public sealed class LatestProjects(IApplicationSettingsService settings)
{
    internal const int Most = 5;

    /// <summary>The user opened it, started it or looked at its site.</summary>
    public void Used(ProjectId project)
    {
        // Written only when it is another one: this is asked for at every press of a button.
        if (settings.Current.LatestProjects.FirstOrDefault() != project.Value)
        {
            _ = settings.UpdateAsync(current => current with
            {
                LatestProjects = [.. current.LatestProjects.Where(id => id != project.Value).Prepend(project.Value).Take(Most)],
            });
        }
    }

    /// <summary>The latest of these, and after them those that were added last.</summary>
    public IReadOnlyList<Project> Of(IReadOnlyList<Project> projects)
    {
        var latest = settings.Current.LatestProjects.ToList();

        return
        [
            .. projects
                .OrderBy(project => latest.IndexOf(project.Id.Value) is >= 0 and var place ? place : int.MaxValue)
                .ThenByDescending(project => project.RegisteredAt)
                .Take(Most),
        ];
    }
}
