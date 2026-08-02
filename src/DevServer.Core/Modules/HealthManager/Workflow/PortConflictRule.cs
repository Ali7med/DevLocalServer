using DevServer.Core.Abstractions;
using DevServer.Core.Modules.HealthManager;
using DevServer.Core.Results;

namespace DevServer.Core.Modules.HealthManager.Workflow;

/// <summary>
/// Port Conflicts: a port a declared service needs is already held by something else.
/// </summary>
/// <remarks>
/// <para>
/// The one rule whose subject is the machine rather than this application's own records,
/// and therefore the one whose answer legitimately differs between two runs a minute
/// apart. That is a property of ports, not a defect in the rule — and it is why verifying
/// a repair by re-running the rule is the only honest verification (`14` §13.4).
/// </para>
/// <para>
/// No repair is offered. Whatever holds the port belongs to someone else, and ending it
/// would reach outside the components related to the finding, which `07` forbids — and
/// under CR-13's user-scoped boundary this application could not do it for most of the
/// processes that actually cause the conflict. The finding names the port and, where
/// Windows will say, what is holding it. The developer decides.
/// </para>
/// <para>
/// Findings are raised per port rather than per Package, and duplicates are collapsed: two
/// installed versions of one server declaring the same port is one conflict on the
/// machine, and reporting it twice would suggest two problems to solve.
/// </para>
/// </remarks>
internal sealed class PortConflictRule : IDiagnosticRule
{
    private readonly IInstalledPackageStore _installed;
    private readonly IPackageConfigurationStore _configuration;
    private readonly IServiceEndpointSource _endpoints;
    private readonly IPortProbe _ports;

    public PortConflictRule(
        IInstalledPackageStore installed,
        IPackageConfigurationStore configuration,
        IServiceEndpointSource endpoints,
        IPortProbe ports)
    {
        _installed = installed;
        _configuration = configuration;
        _endpoints = endpoints;
        _ports = ports;
    }

    public DiagnosticCategory Category => DiagnosticCategory.PortConflict;

    public async Task<RuleOutcome> RunAsync(CancellationToken cancellationToken)
    {
        var records = await _installed.GetAllAsync(cancellationToken).ConfigureAwait(false);

        var findings = new List<DiagnosticFinding>();
        var reported = new HashSet<int>();

        foreach (var record in records)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var read = await _configuration
                .ReadAsync(record.PackageId, record.Version, record.InstallRoot, cancellationToken)
                .ConfigureAwait(false);

            // An unreadable configuration is the Configuration rule's finding, not this
            // one. Raising it here too would report one broken file as two problems, and
            // the second would carry an action that does not address it.
            if (!read.IsSuccess || read.Value is null)
            {
                continue;
            }

            foreach (var endpoint in _endpoints.Endpoints(record.PackageId, read.Value.Values))
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (!reported.Add(endpoint.Port))
                {
                    continue;
                }

                if (!await _ports.IsInUseAsync(endpoint.Port, cancellationToken).ConfigureAwait(false))
                {
                    continue;
                }

                var listener = await _ports
                    .DescribeListenerAsync(endpoint.Port, cancellationToken)
                    .ConfigureAwait(false);

                findings.Add(new DiagnosticFinding
                {
                    Category = DiagnosticCategory.PortConflict,
                    Code = ProblemCodes.DiagnosticPortInUse,

                    // A warning, not an error. A held port is an ordinary state of a
                    // working developer's machine — often their own server, running — and
                    // grading it as an error would make a healthy environment look broken.
                    Severity = ProblemSeverity.Warning,
                    Component = $"{record.PackageId.Value}:{endpoint.Port}",
                    Detail = listener is null
                        ? $"port {endpoint.Port} declared by {endpoint.ServiceLabel} is in use"
                        : $"port {endpoint.Port} declared by {endpoint.ServiceLabel} is held by {listener}",
                });
            }
        }

        return findings.Count == 0 ? RuleOutcome.Clean() : RuleOutcome.Found(findings);
    }
}
