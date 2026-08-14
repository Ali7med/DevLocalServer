using DevServer.Core.Abstractions;
using DevServer.Core.Capabilities;
using DevServer.Core.Domain;
using DevServer.Core.Results;
using Microsoft.Extensions.Logging;

namespace DevServer.Core.Modules.EnvironmentManager.Workflow;

/// <summary>
/// Starts and stops everything an Environment supplies — CR-46's answer, built.
/// </summary>
/// <remarks>
/// <para>
/// <b>The three questions CR-46 asked, and where each one is answered.</b> The order is derived
/// from the declared dependencies rather than stored (a), a failure is contained to what
/// depends on it (b), and a partly activated Environment reports <c>Stopped</c> (c). None of
/// the three is decided in this file: (a) and (b) are <see cref="ServiceSweep"/>, shared with
/// the Project Manager so that activating an Environment and starting a Project that uses it
/// cannot disagree; (c) is <see cref="EnvironmentValidator.Observe"/>, which already maps an
/// observation where some services are running and some are not onto <c>Stopped</c>. What is
/// decided here is which stable codes the outcome carries, because those are per-operation.
/// </para>
/// <para>
/// <b>It holds no Service Manager type.</b> `14` §6.11 gives this module one edge — the Package
/// Manager — and starting a service is not it. What it holds is
/// <see cref="ISuppliedServiceControl"/>, a capability contract belonging to no module, which
/// takes the two fields a <c>SuppliedPackage</c> already carries. So the conformance suite sees
/// no new edge, and this workflow can be read without knowing what a <c>ServiceSubject</c> is.
/// </para>
/// <para>
/// <b>Separate from <see cref="EnvironmentValidator"/> rather than folded into it.</b> One
/// reports what is true, the other changes what is true, and `05` keeps that line: validation
/// is what a Project runs before it starts, and a validator that could also start something
/// would eventually be called for its side effect.
/// </para>
/// </remarks>
internal sealed class EnvironmentActivator
{
    /// <summary>Names the module in a <see cref="Problem"/>, per `07`.</summary>
    private const string Component = "EnvironmentManager";

    private readonly ISuppliedServiceControl _services;
    private readonly IDeclaredDependencySource _dependencies;
    private readonly ILogger _log;

    public EnvironmentActivator(
        ISuppliedServiceControl services,
        IDeclaredDependencySource dependencies,
        ILogger log)
    {
        _services = services;
        _dependencies = dependencies;
        _log = log;
    }

    /// <summary>Starts every service the Environment supplies, in the order they depend on.</summary>
    public async Task<OperationResult> ActivateAsync(
        DevelopmentEnvironment environment,
        CancellationToken cancellationToken)
    {
        var versions = Versions(environment);

        var outcome = await ServiceSweep
            .StartAsync(
                Members(environment),
                Requires,
                (packageId, token) => _services.StartAsync(packageId, versions[packageId], token),
                (packageId, token) => _services.StopAsync(packageId, versions[packageId], token),
                cancellationToken)
            .ConfigureAwait(false);

        Log("Activating", environment, outcome);

        return ServiceSweep.Report(
            outcome,
            Component,
            ProblemCodes.EnvironmentActivationFailed,
            ProblemCodes.EnvironmentActivationSkipped,
            ProblemCodes.EnvironmentActivationStopped,
            ProblemCodes.EnvironmentActivationStranded);
    }

    /// <summary>Stops every service the Environment supplies, in the reverse of that order.</summary>
    public async Task<OperationResult> DeactivateAsync(
        DevelopmentEnvironment environment,
        CancellationToken cancellationToken)
    {
        var versions = Versions(environment);

        var outcome = await ServiceSweep
            .StopAsync(
                Members(environment),
                Requires,
                (packageId, token) => _services.StopAsync(packageId, versions[packageId], token),
                cancellationToken)
            .ConfigureAwait(false);

        Log("Deactivating", environment, outcome);

        return ServiceSweep.Report(outcome, Component, ProblemCodes.EnvironmentDeactivationFailed);
    }

    /// <summary>What one Package declares it requires, for the ordering.</summary>
    /// <remarks>
    /// Read through <see cref="DeclaredRequirements"/> rather than here, so that this
    /// activation and the Project start that acts on the same services cannot come to order
    /// them differently — including when a declaration cannot be read at all.
    /// </remarks>
    private IReadOnlyList<PackageId> Requires(PackageId packageId) =>
        DeclaredRequirements.Of(_dependencies, packageId);

    private static IReadOnlyList<PackageId> Members(DevelopmentEnvironment environment) =>
        [.. environment.Supplies.Select(supplied => supplied.PackageId)];

    /// <summary>The version each supplied Package is pinned to.</summary>
    /// <remarks>
    /// The store refuses to write a definition that supplies the same Package twice, so the
    /// last one wins here rather than throwing: a definition that became invalid — written by
    /// an older build, or edited by hand — is <see cref="EnvironmentStatus.Invalid"/>, which is
    /// validation's answer to give, not an exception thrown out of an activation.
    /// </remarks>
    private static IReadOnlyDictionary<PackageId, string> Versions(DevelopmentEnvironment environment)
    {
        var versions = new Dictionary<PackageId, string>();

        foreach (var supplied in environment.Supplies)
        {
            versions[supplied.PackageId] = supplied.Version;
        }

        return versions;
    }

    private void Log(string operation, DevelopmentEnvironment environment, SweepOutcome outcome)
    {
        if (outcome.Failed.Count == 0)
        {
            return;
        }

        _log.LogWarning(
            "{Operation} environment {Environment}: {Completed} completed, {Failed} failed, "
                + "{Skipped} skipped, {Reversed} taken down again",
            operation,
            environment.Id.Value,
            outcome.Completed.Count,
            outcome.Failed.Count,
            outcome.Skipped.Count,
            outcome.Reversed.Count);
    }
}
