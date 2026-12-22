using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.PackageManager;
using Microsoft.Extensions.Logging;

namespace DevServer.App.ViewModels;

/// <summary>
/// Looks for a copy of a Package that the user installed themselves.
/// </summary>
/// <remarks>
/// <para>
/// A developer who already has Node or Git reads "Not installed" as this application being
/// wrong about their machine, and they are right. The question could already be answered, but
/// only by a button nobody knew to press.
/// </para>
/// <para>
/// <b>Finding a copy never adopts it.</b> No installation is recorded (CR-45): this
/// application did not create those files, so it must not offer to repair or remove them.
/// </para>
/// <para>
/// One rule for the two screens that list the catalog, so they cannot disagree about it.
/// </para>
/// </remarks>
internal static class CopyElsewhere
{
    /// <summary>The copy to show, or null when there is none or it could not be looked for.</summary>
    public static async Task<DiscoveredInstallation?> FindAsync(
        IPackageOperationPlanner planner,
        IPackageOperations packages,
        PackageId packageId,
        ILogger log,
        CancellationToken cancellationToken)
    {
        try
        {
            if (planner.PlanDiscovery(packageId).Value is not { } request)
            {
                return null;
            }

            // Off the thread that draws the window: locating reads every folder on the search
            // path before its first await, and one of them may be a drive that is slow to answer.
            var outcome = await Task
                .Run(() => packages.DiscoverAsync(request, cancellationToken), cancellationToken)
                .ConfigureAwait(false);

            // One whose version was confirmed is preferred: it is known to run.
            return outcome.Found.FirstOrDefault(copy => copy.Version is not null)
                ?? outcome.Found.FirstOrDefault();
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch (Exception exception)
        {
            // Logged, not reported. Nobody asked for this, and the row goes on saying what it
            // said before.
            log.LogWarning(exception, "Looking for an existing copy of {PackageId} failed", packageId.Value);

            return null;
        }
    }
}
