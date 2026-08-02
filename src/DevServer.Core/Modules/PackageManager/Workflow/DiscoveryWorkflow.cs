using DevServer.Core.Abstractions;
using DevServer.Core.Results;
using Microsoft.Extensions.Logging;

namespace DevServer.Core.Modules.PackageManager.Workflow;

/// <summary>
/// Finds tools already installed on the operating system (CR-17).
/// </summary>
/// <remarks>
/// Two stages, kept apart because they carry different risk. Locating reads and may
/// scan; confirming executes exactly one thing — a candidate the user already installed.
/// </remarks>
internal sealed class DiscoveryWorkflow
{
    private readonly IEnvironmentProbe _probe;
    private readonly ILogger _log;

    public DiscoveryWorkflow(IEnvironmentProbe probe, ILogger log)
    {
        _probe = probe;
        _log = log;
    }

    public async Task<DiscoveryOutcome> RunAsync(
        DiscoveryRequest request,
        CancellationToken cancellationToken)
    {
        var component = request.PackageId.Value;
        var problems = new List<Problem>();

        IReadOnlyList<LocatedCandidate> candidates;

        try
        {
            candidates = await _probe.LocateAsync(request.Plan, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // A failing probe does not abort discovery for everything else (§13.1 rule 4),
            // and it is reported rather than swallowed.
            _log.LogWarning(ex, "Locating {Package} failed", component);

            return new DiscoveryOutcome
            {
                PackageId = request.PackageId,
                Found = [],
                Problems = [Problem.Warning(ProblemCodes.DiscoveryProbeFailed, component, ex.Message)],
            };
        }

        var found = new List<DiscoveredInstallation>();

        foreach (var candidate in candidates)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var version = await ConfirmAsync(request, candidate, component, problems, cancellationToken)
                .ConfigureAwait(false);

            found.Add(new DiscoveredInstallation
            {
                Root = candidate.Root,
                ExecutablePath = candidate.ExecutablePath,
                Source = candidate.Source,
                Version = version,
            });
        }

        _log.LogInformation(
            "Discovery for {Package} found {Count} candidates, {Confirmed} with a confirmed version",
            component,
            found.Count,
            found.Count(f => f.Version is not null));

        return new DiscoveryOutcome
        {
            PackageId = request.PackageId,
            Found = found,
            Problems = problems,
        };
    }

    /// <summary>
    /// Stage two: ask the located executable what it is.
    /// </summary>
    /// <remarks>
    /// Null is a legitimate answer and becomes "found, version unknown". Substituting a
    /// guess would let a Project resolve against a version nobody confirmed, and the
    /// developer would meet the mismatch as a bug in their own project rather than as a
    /// message from this application (§13.1 rule 3).
    /// </remarks>
    private async Task<string?> ConfirmAsync(
        DiscoveryRequest request,
        LocatedCandidate candidate,
        string component,
        List<Problem> problems,
        CancellationToken cancellationToken)
    {
        if (request.VersionProbe is not { } probe)
        {
            problems.Add(Problem.Warning(ProblemCodes.DiscoveryVersionNotDeclared, component, candidate.Root));
            return null;
        }

        try
        {
            var version = await _probe.ProbeVersionAsync(candidate, probe, cancellationToken)
                .ConfigureAwait(false);

            if (version is null)
            {
                problems.Add(Problem.Warning(ProblemCodes.DiscoveryVersionUnknown, component, candidate.Root));
            }

            return version;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.LogWarning(ex, "Version probe for {Package} at {Root} failed", component, candidate.Root);
            problems.Add(Problem.Warning(ProblemCodes.DiscoveryVersionUnknown, component, candidate.Root));

            return null;
        }
    }
}
