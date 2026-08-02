
namespace DevServer.Core.Modules.HealthManager;

/// <summary>
/// The Health Manager's published contract: look at the environment and report.
/// </summary>
/// <remarks>
/// <para>
/// `02` places the Health Manager's edges into the Configuration, Service and Package
/// Managers, and gives it one responsibility — identifying problems. Nothing on this
/// contract changes anything, and that is enforced by what it does not offer: there is no
/// method here that could modify the environment, so a caller wanting a repair has to go
/// to the Repair Manager and pass through its approval.
/// </para>
/// <para>
/// Detection is deterministic (Rule 12): the same environment yields the same findings.
/// The one thing that legitimately varies between runs is what the machine is doing at the
/// time — a port held now and free later — and that is a property of the subject, not of
/// the rule.
/// </para>
/// </remarks>
public interface IHealthMonitor
{
    /// <summary>
    /// Runs every category and reports what was found, what was not assessed, and what
    /// went wrong while looking.
    /// </summary>
    /// <remarks>
    /// A failing rule does not abort the run (`14` §13.1 rule 4). The remaining categories
    /// still execute and the failure is itself reported — a diagnostic run that gave up at
    /// the first unreadable file would be least useful exactly on the machines that need it.
    /// </remarks>
    Task<DiagnosticReport> RunAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Runs one category. Used to verify a repair by re-running the rule that produced the
    /// finding, rather than trusting the repair's own report (`14` §13.4).
    /// </summary>
    Task<DiagnosticReport> RunAsync(
        DiagnosticCategory category,
        CancellationToken cancellationToken = default);
}
