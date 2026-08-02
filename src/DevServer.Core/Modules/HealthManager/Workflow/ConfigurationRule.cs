using DevServer.Core.Abstractions;
using DevServer.Core.Modules.HealthManager;
using DevServer.Core.Results;

namespace DevServer.Core.Modules.HealthManager.Workflow;

/// <summary>
/// Invalid Configuration: an installation's settings cannot be read, or were seeded by a
/// declaration that has since changed.
/// </summary>
/// <remarks>
/// <para>
/// Two findings with deliberately different weight, because the developer's position in
/// each is different. An unreadable file means the installation will not start and cannot
/// explain why — an error, with an action. A revision that has moved on means the file
/// still works and may simply be older than the catalog — a warning, with no action, and
/// that absence is the point: "repairing" it would overwrite settings that are doing their
/// job because a string changed.
/// </para>
/// <para>
/// The rule reads the values and never the rendered technology file. Parsing
/// <c>php.ini</c> to judge it would require the Core to know what one is (Rule 3), and the
/// rendered file is authoritative nowhere — it is derived from these values.
/// </para>
/// </remarks>
internal sealed class ConfigurationRule : IDiagnosticRule
{
    private readonly IInstalledPackageStore _installed;
    private readonly IPackageConfigurationStore _configuration;

    public ConfigurationRule(IInstalledPackageStore installed, IPackageConfigurationStore configuration)
    {
        _installed = installed;
        _configuration = configuration;
    }

    public DiagnosticCategory Category => DiagnosticCategory.InvalidConfiguration;

    public async Task<RuleOutcome> RunAsync(CancellationToken cancellationToken)
    {
        var records = await _installed.GetAllAsync(cancellationToken).ConfigureAwait(false);
        var findings = new List<DiagnosticFinding>();

        foreach (var record in records)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var read = await _configuration
                .ReadAsync(record.PackageId, record.Version, record.InstallRoot, cancellationToken)
                .ConfigureAwait(false);

            if (!read.IsSuccess || read.Value is null)
            {
                findings.Add(new DiagnosticFinding
                {
                    Category = DiagnosticCategory.InvalidConfiguration,
                    Code = ProblemCodes.DiagnosticConfigurationUnreadable,
                    Severity = ProblemSeverity.Error,
                    Component = record.PackageId.Value,

                    // The store's own problem codes, not its message: they are keys, and
                    // this is the log-facing half of the finding.
                    Detail = read.Problems.Count > 0
                        ? string.Join(", ", read.Problems.Select(p => p.Code))
                        : "configuration absent",

                    Repair = new RecommendedRepair
                    {
                        Action = RepairAction.ResetPackageConfiguration,
                        Target = record.PackageId.Value,
                        Version = record.Version,
                    },
                });

                continue;
            }

            if (!string.Equals(
                    read.Value.DeclarationRevision,
                    record.DeclarationRevision,
                    StringComparison.Ordinal))
            {
                findings.Add(new DiagnosticFinding
                {
                    Category = DiagnosticCategory.InvalidConfiguration,
                    Code = ProblemCodes.DiagnosticConfigurationRevisionChanged,
                    Severity = ProblemSeverity.Warning,
                    Component = record.PackageId.Value,
                    Detail =
                        $"configuration seeded at revision {read.Value.DeclarationRevision}, " +
                        $"installation recorded at {record.DeclarationRevision}",

                    // No repair, deliberately. See the remarks on this type.
                });
            }
        }

        return findings.Count == 0 ? RuleOutcome.Clean() : RuleOutcome.Found(findings);
    }
}
