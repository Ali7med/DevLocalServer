using DevServer.Core.Abstractions;
using DevServer.Core.Modules.HealthManager;
using DevServer.Core.Results;

namespace DevServer.Core.Modules.HealthManager.Workflow;

/// <summary>
/// Missing Packages: an installation is recorded and what it created is gone.
/// </summary>
/// <remarks>
/// <para>
/// Checked against the <em>installation record</em> and never against the current
/// declaration. The record says what this installation actually created; a declaration
/// revised since would report every older installation as damaged, and the developer would
/// be told to repair things that are exactly as they were installed.
/// </para>
/// <para>
/// This is the one category in Wave 5 with an action attached, and it is the safe kind:
/// running the Package's declared repair restores what the record says should be there and
/// touches nothing else.
/// </para>
/// </remarks>
internal sealed class InstallationIntegrityRule : IDiagnosticRule
{
    private readonly IInstalledPackageStore _installed;
    private readonly IInstallationVerifier _verifier;

    public InstallationIntegrityRule(IInstalledPackageStore installed, IInstallationVerifier verifier)
    {
        _installed = installed;
        _verifier = verifier;
    }

    public DiagnosticCategory Category => DiagnosticCategory.MissingPackage;

    public async Task<RuleOutcome> RunAsync(CancellationToken cancellationToken)
    {
        var records = await _installed.GetAllAsync(cancellationToken).ConfigureAwait(false);

        // Nothing installed is a clean answer, not an unassessed one. The rule ran, looked
        // at every installation there is, and found nothing wrong with any of them.
        var findings = new List<DiagnosticFinding>();

        foreach (var record in records)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var missing = await _verifier.MissingPathsAsync(record, cancellationToken).ConfigureAwait(false);

            if (missing.Count == 0)
            {
                continue;
            }

            findings.Add(new DiagnosticFinding
            {
                Category = DiagnosticCategory.MissingPackage,
                Code = ProblemCodes.DiagnosticInstallationFilesMissing,

                // An installation missing files cannot run at all, so nothing softer would
                // be true. It is not Critical: the application itself is fine, and Critical
                // is reserved for conditions that stop it rather than one Package.
                Severity = ProblemSeverity.Error,
                Component = record.PackageId.Value,
                Detail = $"{missing.Count} recorded path(s) absent under {record.InstallRoot}",
                Repair = new RecommendedRepair
                {
                    Action = RepairAction.RepairInstallation,
                    Target = record.PackageId.Value,
                    Version = record.Version,
                },
            });
        }

        return findings.Count == 0 ? RuleOutcome.Clean() : RuleOutcome.Found(findings);
    }
}
