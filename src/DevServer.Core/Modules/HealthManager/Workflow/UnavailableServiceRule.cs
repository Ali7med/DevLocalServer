using DevServer.Core.Abstractions;
using DevServer.Core.Modules.HealthManager;
using DevServer.Core.Modules.ServiceManager;
using DevServer.Core.Results;

namespace DevServer.Core.Modules.HealthManager.Workflow;

/// <summary>
/// Unavailable Service: a service this application knows about is not answering the way
/// its own record says it should.
/// </summary>
/// <remarks>
/// <para>
/// `02` and `14` §6.7/§13.1 rule 5 named the Health Manager's edge into the Service
/// Manager from the start, alongside Configuration Manager and Package Manager — this rule
/// draws the edge the other two already used, rather than opening a new one (Rule 8).
/// Until now the category stood in for <see cref="UnavailableSubjectRule"/> under
/// <see cref="Results.ProblemCodes.DiagnosticServiceManagerUnavailable"/> for a reason that
/// stopped being true the day CR-3 shipped: the module existed, nothing had asked it yet.
/// </para>
/// <para>
/// <b>"Unavailable" is deliberately narrow.</b> A declared service that is simply not
/// running is the ordinary state of nearly every installation — CR-16 means nothing starts
/// implicitly — so this rule never raises a finding for that alone. It raises one for
/// exactly two conditions, both read straight off <see cref="ServiceReport"/> rather than
/// derived: <see cref="ServiceReport.TerminatedUnexpectedly"/> (this application started
/// it and it is no longer running) and <see cref="ServiceReport.RequirementNotRunning"/>
/// on a service that <em>is</em> running (CR-40 consequence 1 — half of what a Project
/// needs is up). The same two booleans and the same reasoning already back the tray icon's
/// <see cref="ServiceReport"/> reading in <c>ServiceHealthWatcher</c>; this rule does not
/// invent a second definition of "a problem" beside that one.
/// </para>
/// <para>
/// No repair is offered, for the reason <see cref="PortConflictRule"/> offers none: this
/// build has no declared action that restarts a service, and a finding whose only honest
/// answer is "start it yourself" carries no <see cref="RecommendedRepair"/>.
/// </para>
/// </remarks>
internal sealed class UnavailableServiceRule : IDiagnosticRule
{
    private readonly IInstalledPackageStore _installed;
    private readonly IPackageConfigurationStore _configuration;
    private readonly IServiceOperations _services;

    public UnavailableServiceRule(
        IInstalledPackageStore installed,
        IPackageConfigurationStore configuration,
        IServiceOperations services)
    {
        _installed = installed;
        _configuration = configuration;
        _services = services;
    }

    public DiagnosticCategory Category => DiagnosticCategory.UnavailableService;

    public async Task<RuleOutcome> RunAsync(CancellationToken cancellationToken)
    {
        var records = await _installed.GetAllAsync(cancellationToken).ConfigureAwait(false);

        var subjects = new List<ServiceSubject>(records.Count);

        foreach (var record in records)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var read = await _configuration
                .ReadAsync(record.PackageId, record.Version, record.InstallRoot, cancellationToken)
                .ConfigureAwait(false);

            subjects.Add(new ServiceSubject
            {
                Installation = record,
                ConfigurationValues = read.Value?.Values
                    ?? new Dictionary<string, string>(StringComparer.Ordinal),
            });
        }

        // Batch, not one call per subject: only the batch overload can answer
        // RequirementNotRunning at all — it describes a relationship between two
        // installations, and a single-subject report has no standing to carry it.
        IReadOnlyList<ServiceReport> reports = subjects.Count == 0
            ? []
            : await _services.StatusAsync(subjects, cancellationToken).ConfigureAwait(false);

        var findings = new List<DiagnosticFinding>();

        foreach (var report in reports)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!report.IsRegistered)
            {
                // Not registered is not a fault. Most installations declare no service at
                // all, and one that does but has never been started has an entry to make,
                // not damage to repair.
                continue;
            }

            if (report.TerminatedUnexpectedly)
            {
                findings.Add(new DiagnosticFinding
                {
                    Category = DiagnosticCategory.UnavailableService,
                    Code = ProblemCodes.DiagnosticServiceTerminatedUnexpectedly,
                    Severity = ProblemSeverity.Error,
                    Component = report.PackageId.Value,
                    Detail = $"{report.Name.Value} was started by this application and is no longer running",
                });

                continue;
            }

            if (report.IsRunning && report.RequirementNotRunning)
            {
                findings.Add(new DiagnosticFinding
                {
                    Category = DiagnosticCategory.UnavailableService,
                    Code = ProblemCodes.DiagnosticServiceRequirementNotRunning,
                    Severity = ProblemSeverity.Warning,
                    Component = report.PackageId.Value,
                    Detail = $"{report.Name.Value} is running while a service it requires is not",
                });
            }
        }

        return findings.Count == 0 ? RuleOutcome.Clean() : RuleOutcome.Found(findings);
    }
}
