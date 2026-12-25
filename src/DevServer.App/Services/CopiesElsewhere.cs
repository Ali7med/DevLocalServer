using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.PackageManager;
using Microsoft.Extensions.Logging;

namespace DevServer.App.Services;

/// <summary>
/// Looks for copies of Packages that the user installed themselves, and remembers the answers until DevServer is
/// closed.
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
/// One for the two pages that list the catalog, so they cannot disagree about it. A page is built again each time it
/// is opened, and looking starts every program that is found to ask for its version. Asked again are what the
/// user asks for, with Refresh or Discover, and what is about to be installed (CR-86).
/// </para>
/// </remarks>
public sealed class CopiesElsewhere : IDisposable
{
    /// <summary>How many Packages are looked for at once. Each may start a program.</summary>
    internal const int AtOnce = 4;

    private readonly IPackageOperationPlanner _planner;
    private readonly IPackageOperations _packages;
    private readonly ILogger<CopiesElsewhere> _log;
    private readonly SemaphoreSlim _room = new(AtOnce);
    private readonly Lock _gate = new();
    private readonly Dictionary<PackageId, DiscoveredInstallation?> _known = [];
    private int _generation;

    public CopiesElsewhere(
        IPackageOperationPlanner planner,
        IPackageOperations packages,
        ILogger<CopiesElsewhere> log)
    {
        _planner = planner;
        _packages = packages;
        _log = log;
    }

    /// <summary>The copy to show, from memory when it was looked for. Null when there is none, or it could not be looked for.</summary>
    public Task<DiscoveredInstallation?> FindAsync(PackageId package, CancellationToken cancellationToken) =>
        FindAsync(package, again: false, cancellationToken);

    /// <summary>The same, looked for now whatever was found before.</summary>
    public Task<DiscoveredInstallation?> FindAgainAsync(PackageId package, CancellationToken cancellationToken) =>
        FindAsync(package, again: true, cancellationToken);

    /// <summary>Looks where a plan says, and remembers what is found.</summary>
    public async Task<DiscoveryOutcome> DiscoverAsync(DiscoveryRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var generation = Generation();

        // Off the thread that draws the window: locating reads every folder on the search
        // path before its first await, and one of them may be a drive that is slow to answer.
        var outcome = await Task
            .Run(() => InTurnAsync(() => _packages.DiscoverAsync(request, cancellationToken), cancellationToken), cancellationToken)
            .ConfigureAwait(false);

        // One that was stopped may have looked in half of the places.
        cancellationToken.ThrowIfCancellationRequested();

        lock (_gate)
        {
            if (generation == _generation)
            {
                _known[request.PackageId] = Best(outcome);
            }
        }

        return outcome;
    }

    /// <summary>Which of the copies to show. One whose version was confirmed is preferred: it is known to run.</summary>
    public static DiscoveredInstallation? Best(DiscoveryOutcome outcome)
    {
        ArgumentNullException.ThrowIfNull(outcome);

        return outcome.Found.FirstOrDefault(copy => copy.Version is not null) ?? outcome.Found.FirstOrDefault();
    }

    /// <summary>Lets go of every answer, so that each is looked for again. What is being looked for now is not kept either.</summary>
    public void Forget()
    {
        lock (_gate)
        {
            _known.Clear();
            _generation++;
        }
    }

    public void Dispose() => _room.Dispose();

    private async Task<DiscoveredInstallation?> FindAsync(PackageId package, bool again, CancellationToken cancellationToken)
    {
        if (!again && TryRemember(package, out var known))
        {
            return known;
        }

        try
        {
            return _planner.PlanDiscovery(package).Value is { } request
                ? Best(await DiscoverAsync(request, cancellationToken).ConfigureAwait(false))
                : null;
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch (Exception exception)
        {
            // Logged, not reported. Nobody asked for this, and the row goes on saying what it
            // said before.
            _log.LogWarning(exception, "Looking for an existing copy of {PackageId} failed", package.Value);

            return null;
        }
    }

    private bool TryRemember(PackageId package, out DiscoveredInstallation? copy)
    {
        lock (_gate)
        {
            return _known.TryGetValue(package, out copy);
        }
    }

    private int Generation()
    {
        lock (_gate)
        {
            return _generation;
        }
    }

    private async Task<DiscoveryOutcome> InTurnAsync(Func<Task<DiscoveryOutcome>> look, CancellationToken cancellationToken)
    {
        await _room.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            return await look().ConfigureAwait(false);
        }
        finally
        {
            _room.Release();
        }
    }
}
