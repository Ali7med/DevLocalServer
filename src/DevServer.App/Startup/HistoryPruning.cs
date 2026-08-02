using DevServer.Core.Abstractions;
using DevServer.Core.Results;
using Microsoft.Extensions.DependencyInjection;

namespace DevServer.App.Startup;

/// <summary>
/// Startup stage 9a: the retention bound applied to both histories, once the store is
/// open and before anything is shown.
/// </summary>
/// <remarks>
/// <para>
/// Both records are bounded here rather than on their write paths, which is CR-12's
/// decision and applies to each of them identically: a write path that also deletes is a
/// write path that can fail while deleting, and the record reported as unwritten would
/// then be the one the user just asked for, for a reason that had nothing to do with it.
/// </para>
/// <para>
/// <b>Both, not one.</b> `14` §16.5 raises CR-12 over what retention applies to "the
/// history data" in a paragraph that names Diagnostics History alongside Operation
/// History, and §16.3 rule 4 makes either of them growing without bound a defect. A
/// stage that bounded only the record CR-12's title mentions would leave the other
/// unbounded in exactly the way the rule forbids.
/// </para>
/// <para>
/// <b>Nothing here throws for an expected condition.</b> Every failure travels back as a
/// value, because §14.2 makes the storage stage immediately above fatal and this one not:
/// an application that cannot open its store cannot record anything it goes on to do,
/// while an over-long history is bounded waste of disk. Refusing to start over
/// housekeeping would deny the user the application in exchange for it. The caller
/// reports the condition and continues (§14.3 rule 4 — degraded is never silent).
/// </para>
/// <para>
/// <b>Why this is not a private method on <see cref="App"/>.</b> It was one, and as one
/// it could not be verified: a private member of a WPF <see cref="System.Windows.Application"/>
/// is reachable only by starting a message loop, so the only test available was one that
/// re-implemented the stage and then agreed with itself. Stage <em>order</em> is fixed by
/// §14.3 rule 5 and is unchanged; that rule governs the sequence, not which file the
/// sequence's work is written in.
/// </para>
/// </remarks>
internal static class HistoryPruning
{
    /// <summary>
    /// Enforces the Operation History's retention bound, exempting what CR-12 exempts.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The total is asked for first, so an ordinary start does one indexed query and stops
    /// there. Gathering the exemptions means reading every installation record and listing
    /// the restore points of every installed Package — work proportional to what is on the
    /// machine, which a start with nothing to prune has no business paying for.
    /// </para>
    /// <para>
    /// The exemptions are assembled here rather than looked up inside the history, because
    /// <see cref="IOperationHistory"/> cannot ask what a restore point is or what is
    /// installed without depending on the modules that own those answers (CR-12). This is
    /// composition-root work; it is the one place that already knows all three.
    /// </para>
    /// <para>
    /// A failure travels back as a value rather than an exception. It is reported and
    /// startup continues: the history being one entry over its bound is not a reason to
    /// refuse the user the application.
    /// </para>
    /// </remarks>
    public static async Task<OperationResult<int>> PruneOperationHistoryAsync(
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var history = services.GetRequiredService<IOperationHistory>();

        var count = await history.CountAsync(cancellationToken).ConfigureAwait(false);

        if (!count.IsSuccess)
        {
            return count;
        }

        if (count.Value <= OperationHistoryRetention.DefaultMaximumEntries)
        {
            return OperationResult<int>.Success(0);
        }

        var installed = await services
            .GetRequiredService<IInstalledPackageStore>()
            .GetAllAsync(cancellationToken)
            .ConfigureAwait(false);

        // Distinct: two installed versions of one Package are two records but one Package,
        // and listing its restore points twice would make every one of them look like two
        // live points — which exempts nothing extra, but does make the log say a number
        // that is not true.
        var installedPackageIds = installed
            .Select(record => record.PackageId)
            .Distinct()
            .ToArray();

        var restorePoints = services.GetRequiredService<IRestorePointService>();
        var livePointIds = new List<RestorePointId>();

        foreach (var packageId in installedPackageIds)
        {
            var points = await restorePoints.ListAsync(packageId, cancellationToken).ConfigureAwait(false);

            livePointIds.AddRange(points.Select(point => point.Id));
        }

        return await history
            .PruneAsync(
                new OperationHistoryRetention
                {
                    InstalledPackageIds = installedPackageIds,
                    LiveRestorePointIds = livePointIds,
                },
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Enforces the Diagnostics History's retention bound.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The twin of <see cref="PruneOperationHistoryAsync"/>, and shorter by exactly the
    /// part that does not apply: nothing exempts a diagnostic run. An Operation History
    /// entry can be the only explanation of a live restore point or of a Package that is
    /// still installed, so pruning it breaks something outside the history. A diagnostic
    /// run explains only itself, and the run worth keeping is simply the recent one —
    /// which is what the count bound already keeps.
    /// </para>
    /// <para>
    /// No total is asked for first, and the contrast with the twin is deliberate rather
    /// than an omission. There the count exists to avoid reading every installation record
    /// and listing every Package's restore points on a start with nothing to prune. Here
    /// there is nothing to gather, so a count would be one more query, one more way to
    /// fail, and it would guard work it could not save.
    /// </para>
    /// <para>
    /// <see cref="DiagnosticsRetention.Default"/> rather than a bound composed here: the
    /// number and the reasoning behind it belong with the record they bound, and a
    /// composition root holding its own copy would be a second place for it to be wrong.
    /// </para>
    /// </remarks>
    public static Task<OperationResult<int>> PruneDiagnosticsHistoryAsync(
        IServiceProvider services,
        CancellationToken cancellationToken) =>
        services
            .GetRequiredService<IDiagnosticsHistory>()
            .PruneAsync(DiagnosticsRetention.Default, cancellationToken);
}
