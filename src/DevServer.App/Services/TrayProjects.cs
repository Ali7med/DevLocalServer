using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.ProjectManager;
using Microsoft.Extensions.Logging;

namespace DevServer.App.Services;

/// <summary>One project in the menu of the tray icon.</summary>
/// <param name="IsAtWork">Whether it is being made, started or stopped, or was left half made. Nothing is begun with it then.</param>
public sealed record TrayProject(Project Project, Uri? Address, bool IsRunning, bool IsAtWork);

/// <summary>The latest projects, and what can be done with them while the window is not there.</summary>
public sealed class TrayProjects(
    IProjectOperations projects,
    IProjectSites sites,
    ISiteNames names,
    IProjectPreparation preparation,
    IProjectActivity activity,
    ISharedSites sharing,
    IProjectBlueprints blueprints,
    LatestProjects latest,
    SiteChecks checks,
    ILogger<TrayProjects> log)
{
    /// <summary>As they are now. None when that cannot be found out: the rest of the menu is needed all the same.</summary>
    public async Task<IReadOnlyList<TrayProject>> ReadAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var addresses = await sites.AddressesAsync(cancellationToken).ConfigureAwait(false);
            var found = new List<TrayProject>();

            foreach (var project in latest.Of(await projects.ListAsync(cancellationToken).ConfigureAwait(false)))
            {
                var status = await projects.StatusAsync(project.Id, cancellationToken).ConfigureAwait(false);
                var settings = await projects.GetConfigurationAsync(project.Id, cancellationToken).ConfigureAwait(false);

                found.Add(new TrayProject(
                    project,
                    addresses.GetValueOrDefault(project.Id),
                    status.Value?.Status is ProjectStatus.Running,
                    settings.Value is { IsUnfinished: true } || activity.Current.Any(job => job.Project == project.Id)));
            }

            return found;
        }
        catch (OperationCanceledException)
        {
            return [];
        }
        catch (Exception ex)
        {
            log.LogError(ex, "The latest projects could not be read for the tray icon");
            return [];
        }
    }

    /// <summary>Starts one without the window.</summary>
    /// <returns>
    /// Whether it is started, needs its page first because something is missing, or did not start. The page then says
    /// why and what can be done.
    /// </returns>
    public async Task<TrayStart> StartAsync(ProjectId project)
    {
        latest.Used(project);

        try
        {
            if ((await projects.ListAsync().ConfigureAwait(false)).FirstOrDefault(listed => listed.Id == project) is not { } found)
            {
                return TrayStart.Failed;
            }

            // Its server may have been given another database since anybody looked.
            preparation.Forget();
            var lacks = await preparation.LookAsync(project).ConfigureAwait(false);
            var described = await blueprints.ReadAsync(found.Location).ConfigureAwait(false);

            if (lacks.CanPrepare || (described is not null && !await blueprints.IsMetAsync(project, described).ConfigureAwait(false)))
            {
                return TrayStart.NotReady;
            }

            if ((await projects.AssignedEnvironmentAsync(project).ConfigureAwait(false)).Value is null)
            {
                return TrayStart.Failed;
            }

            // Without the permission it starts all the same, at the address that needs none.
            await names.EnsureAsync().ConfigureAwait(false);

            // What was said about its first page is about the last time it ran.
            checks.Forget(project);

            if (!(await projects.StartAsync(project).ConfigureAwait(false)).IsSuccess)
            {
                return TrayStart.Failed;
            }

            // Once for each start, whoever asked for it, and not of a project that lacks something the user has to bring.
            CheckingSite = checks.FollowsStarts && lacks.Needs.Count == 0 ? checks.CheckAsync(project) : Task.CompletedTask;
            return TrayStart.Started;
        }
        catch (Exception ex)
        {
            log.LogError(ex, "{Project} could not be started from the tray icon", project.Value);
            return TrayStart.Failed;
        }
    }

    /// <summary>The check that follows a start, while it goes on. Nothing waits for it.</summary>
    internal Task CheckingSite { get; private set; } = Task.CompletedTask;

    /// <returns>Whether it was stopped.</returns>
    public async Task<bool> StopAsync(ProjectId project)
    {
        try
        {
            checks.Forget(project);
            var stopped = await projects.StopAsync(project).ConfigureAwait(false);

            // An address that leads to nothing looks broken to whoever was given it.
            await sharing.StopAsync(project).ConfigureAwait(false);
            return stopped.IsSuccess;
        }
        catch (Exception ex)
        {
            log.LogError(ex, "{Project} could not be stopped from the tray icon", project.Value);
            return false;
        }
    }

    public void Used(ProjectId project) => latest.Used(project);
}

public enum TrayStart
{
    Started,
    NotReady,
    Failed,
}
