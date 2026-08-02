using DevServer.Core.Modules.HealthManager;

namespace DevServer.Core.Modules.HealthManager.Workflow;

/// <summary>
/// A category whose subject this build does not have yet.
/// </summary>
/// <remarks>
/// <para>
/// Two of the five categories `07` names describe things Phase 3 introduces: Projects, and
/// services that something owns and runs. Neither exists here, so neither can be assessed.
/// </para>
/// <para>
/// This exists rather than the categories simply being absent, and the difference is the
/// whole reason for it. A report that listed three categories would read as a complete
/// run; a report that listed five with two marked "not assessed" tells the developer
/// exactly what was and was not looked at (`14` §13.1 rule 3). Silence about a category is
/// indistinguishable from a clean result, and the person relying on it is the one who
/// cannot tell the difference.
/// </para>
/// <para>
/// Phase 3 replaces each instance with a real rule. Nothing else changes: the dispatcher
/// treats them identically, and the presentation already renders both answers — which is
/// what stops those phases from having to build the reporting path at the same time as
/// the detection.
/// </para>
/// </remarks>
internal sealed class UnavailableSubjectRule : IDiagnosticRule
{
    private readonly string _reasonCode;

    public UnavailableSubjectRule(DiagnosticCategory category, string reasonCode)
    {
        Category = category;
        _reasonCode = reasonCode;
    }

    public DiagnosticCategory Category { get; }

    public Task<RuleOutcome> RunAsync(CancellationToken cancellationToken) =>
        Task.FromResult(RuleOutcome.NotAssessed(_reasonCode));
}
