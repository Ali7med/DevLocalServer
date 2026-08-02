using DevServer.Core.Modules.PackageManager;
using DevServer.Core.Results;
using Microsoft.Extensions.Logging;

namespace DevServer.Core.Modules.EnvironmentManager.Workflow;

/// <summary>
/// Decides what state an Environment is in.
/// </summary>
/// <remarks>
/// <para>
/// Status is derived here and stored nowhere. `05` lists "Current Status" under Environment
/// Identity, which reads like a column; a column would be correct until the moment somebody
/// removed a Package, and would then be a record asserting <c>Ready</c> about an Environment
/// that is not. What is stored is identity, name and what the Environment supplies.
/// </para>
/// <para>
/// The one question this cannot answer itself — is that Package installed at a usable
/// version — goes to the Package Manager through its published contract (§6.10). Reading the
/// installed store directly would work and would be an edge §6.11 does not have; worse, it
/// would be a second definition of "installed and usable" sitting next to `03`'s.
/// </para>
/// </remarks>
internal sealed class EnvironmentValidator
{
    /// <summary>Names this module in a <see cref="Problem"/>, per `07`.</summary>
    private const string Component = "EnvironmentManager";

    private readonly IPackageOperations _packages;
    private readonly ILogger _log;

    public EnvironmentValidator(IPackageOperations packages, ILogger log)
    {
        _packages = packages;
        _log = log;
    }

    /// <summary>
    /// Validates one Environment: <c>Invalid</c>, <c>Incomplete</c> or <c>Ready</c>, never
    /// <c>Running</c> or <c>Stopped</c>.
    /// </summary>
    /// <remarks>
    /// Nothing here observes a service, so nothing here may report a state that means one is
    /// running. The two service states are added by <see cref="Observe"/>, from what the
    /// caller supplies.
    /// </remarks>
    public async Task<EnvironmentReport> ValidateAsync(
        DevelopmentEnvironment environment,
        CancellationToken cancellationToken)
    {
        var duplicated = environment.Supplies
            .GroupBy(supplied => supplied.PackageId)
            .Where(group => group.Count() > 1)
            .Select(group => group.Key)
            .ToArray();

        if (duplicated.Length > 0)
        {
            // Returned before anything is asked of the Package Manager. An Environment that
            // supplies one Package twice is unusable whatever the machine has installed, and
            // reporting what is missing as well would offer the user an action — install
            // this — that does not fix the thing that is wrong.
            return new EnvironmentReport
            {
                EnvironmentId = environment.Id,
                Status = EnvironmentStatus.Invalid,
                Problems =
                [
                    .. duplicated.Select(packageId => Problem.Error(
                        ProblemCodes.EnvironmentDuplicateSuppliedPackage,
                        component: Component,
                        detail: packageId.Value)),
                ],
            };
        }

        var unmet = new List<UnmetRequirement>();

        foreach (var supplied in environment.Supplies)
        {
            // One call per supplied Package, with that Package as the subject, because the
            // question genuinely is per-Package: is this one present at this one version.
            // Collapsing them into a single request would need a subject Package to name,
            // and there is none — an Environment is not a Package.
            var report = await _packages
                .VerifyDependenciesAsync(
                    new DependencyCheckRequest
                    {
                        PackageId = supplied.PackageId,

                        // The exact version, expressed as a range whose bounds coincide.
                        // An Environment is an answer, not a requirement (`05`): a wider
                        // range here would let a Project start against a version the
                        // Environment does not name, and two Projects sharing the
                        // Environment could then be running against different ones.
                        Requires =
                        [
                            new PackageRequirement
                            {
                                PackageId = supplied.PackageId,
                                Minimum = supplied.Version,
                                Maximum = supplied.Version,
                            },
                        ],
                    },
                    cancellationToken)
                .ConfigureAwait(false);

            unmet.AddRange(report.Unmet);
        }

        if (unmet.Count == 0)
        {
            return new EnvironmentReport
            {
                EnvironmentId = environment.Id,
                Status = EnvironmentStatus.Ready,
            };
        }

        _log.LogInformation(
            "Environment {Environment} is incomplete: {Count} supplied package(s) are unusable",
            environment.Id.Value,
            unmet.Count);

        return new EnvironmentReport
        {
            EnvironmentId = environment.Id,
            Status = EnvironmentStatus.Incomplete,
            Unmet = unmet,

            // `05` requires the detected problems to be reported, not merely counted. The
            // structured list above is what a caller acts on; these are what the user reads,
            // and a report carrying only the former would leave the shell with nothing to
            // say beyond "incomplete".
            Problems = [.. unmet.Select(ProblemFor)],
        };
    }

    /// <summary>
    /// Folds observed service states into a validated status.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Validation wins. An Environment missing a Package is <c>Incomplete</c> whatever its
    /// services are doing, because <c>Running</c> would describe a state the user cannot act
    /// on — they would be told the Environment is up while the thing they are about to start
    /// against it is not installed.
    /// </para>
    /// <para>
    /// An empty observation is not an observation. It yields <c>Ready</c>, never
    /// <c>Stopped</c>: not knowing and knowing-it-is-stopped are different, and only the
    /// second should read as an Environment waiting to be started.
    /// </para>
    /// </remarks>
    public static EnvironmentStatus Observe(
        EnvironmentStatus validated,
        IReadOnlyList<ServiceState> observed)
    {
        if (validated != EnvironmentStatus.Ready || observed.Count == 0)
        {
            return validated;
        }

        // Every observed service, not some. A Project relying on a half-running Environment
        // starts against a database that is not there — so a partial observation reports
        // Stopped, which is the answer whose next action (activate) is the right one. The
        // alternative, reporting Ready, would throw the observation away and make
        // "looked, and it is half up" indistinguishable from "nobody looked".
        return observed.All(service => service.IsRunning)
            ? EnvironmentStatus.Running
            : EnvironmentStatus.Stopped;
    }

    /// <summary>The reported condition behind one unmet supply.</summary>
    private static Problem ProblemFor(UnmetRequirement unmet) => Problem.Error(
        unmet.Reason == UnmetReason.NotInstalled
            ? ProblemCodes.EnvironmentPackageNotInstalled
            : ProblemCodes.EnvironmentPackageVersionUnavailable,
        component: Component,
        detail: $"{unmet.Requirement.PackageId.Value} {unmet.Requirement.Minimum}");
}
