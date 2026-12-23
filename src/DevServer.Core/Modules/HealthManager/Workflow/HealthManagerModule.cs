using DevServer.Core.Abstractions;
using DevServer.Core.Modules.HealthManager;
using DevServer.Core.Modules.ServiceManager;
using DevServer.Core.Results;
using Microsoft.Extensions.Logging;

namespace DevServer.Core.Modules.HealthManager.Workflow;

/// <summary>
/// The Health Manager: runs the detection rules and reports.
/// </summary>
/// <remarks>
/// <para>
/// A dispatcher and nothing else. Every judgement about the environment lives in a rule,
/// and the module's own job is the part `14` §13.1 rules 4 and 5 describe: run all of
/// them, let none of them stop the others, and report what happened either way.
/// </para>
/// <para>
/// It modifies nothing, and there is no path through it that could. That is what lets a
/// diagnostic run be offered freely — the user can ask at any time without being asked to
/// approve anything, because nothing is at risk.
/// </para>
/// </remarks>
public sealed class HealthManagerModule : IHealthMonitor
{
    private readonly IReadOnlyList<IDiagnosticRule> _rules;
    private readonly IClock _clock;
    private readonly ILogger<HealthManagerModule> _log;

    public HealthManagerModule(
        IInstalledPackageStore installed,
        IInstallationVerifier verifier,
        IPackageConfigurationStore configuration,
        IServiceEndpointSource endpoints,
        IPortProbe ports,
        IServiceOperations services,
        IClock clock,
        ILogger<HealthManagerModule> log)
    {
        _clock = clock;
        _log = log;

        // Constructed here rather than injected as a collection. The set is closed — it is
        // the five categories of `07` — and a container-supplied list would let a sixth
        // arrive by registration, which is exactly the review nobody would perform.
        _rules =
        [
            new InstallationIntegrityRule(installed, verifier),
            new ConfigurationRule(installed, configuration),
            new PortConflictRule(installed, configuration, endpoints, ports, services),
            new UnavailableSubjectRule(
                DiagnosticCategory.MissingProjectDependency,
                ProblemCodes.DiagnosticProjectSystemUnavailable),
            new UnavailableServiceRule(installed, configuration, services),
        ];
    }

    public Task<DiagnosticReport> RunAsync(CancellationToken cancellationToken = default) =>
        RunAsync(_rules, cancellationToken);

    public Task<DiagnosticReport> RunAsync(
        DiagnosticCategory category,
        CancellationToken cancellationToken = default)
    {
        var selected = _rules.Where(rule => rule.Category == category).ToArray();

        // An unknown category yields an empty run rather than an exception. The enumeration
        // is closed, so arriving here means a category was added without a rule — a defect
        // worth reporting, not worth crashing a diagnostic run the user asked for.
        if (selected.Length == 0)
        {
            _log.LogWarning("No diagnostic rule is registered for category {Category}", category);
        }

        return RunAsync(selected, cancellationToken);
    }

    private async Task<DiagnosticReport> RunAsync(
        IReadOnlyList<IDiagnosticRule> rules,
        CancellationToken cancellationToken)
    {
        var startedAt = _clock.UtcNow;

        var findings = new List<DiagnosticFinding>();
        var notAssessed = new List<UnassessedCategory>();
        var problems = new List<Problem>();

        foreach (var rule in rules)
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                var outcome = await rule.RunAsync(cancellationToken).ConfigureAwait(false);

                if (outcome.UnassessedReasonCode is { } reason)
                {
                    notAssessed.Add(new UnassessedCategory
                    {
                        Category = rule.Category,
                        ReasonCode = reason,
                    });

                    continue;
                }

                findings.AddRange(outcome.Findings);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // §13.1 rule 4: one rule failing does not cost the user the other four.
                // Recorded as a problem rather than a finding — a rule that threw has not
                // found a fault in the environment, it has found one in this application.
                _log.LogWarning(ex, "Diagnostic rule for {Category} failed", rule.Category);

                problems.Add(Problem.Warning(
                    ProblemCodes.DiagnosticRuleFailed,
                    component: rule.Category.ToString(),
                    detail: ex.Message));

                // The category was not assessed either, and saying only that it failed
                // would leave the report claiming five categories ran.
                notAssessed.Add(new UnassessedCategory
                {
                    Category = rule.Category,
                    ReasonCode = ProblemCodes.DiagnosticRuleFailed,
                });
            }
        }

        var report = new DiagnosticReport
        {
            StartedAt = startedAt,
            CompletedAt = _clock.UtcNow,
            Findings = findings,
            NotAssessed = notAssessed,
            Problems = problems,
        };

        _log.LogInformation(
            "Diagnostics completed: {FindingCount} finding(s), {UnassessedCount} category/categories not assessed",
            findings.Count,
            notAssessed.Count);

        return report;
    }
}
