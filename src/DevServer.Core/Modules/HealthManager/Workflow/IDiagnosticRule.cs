using DevServer.Core.Modules.HealthManager;

namespace DevServer.Core.Modules.HealthManager.Workflow;

/// <summary>
/// One detection rule: one category, one question about the machine.
/// </summary>
/// <remarks>
/// <para>
/// One rule per category of `07`, each independent and individually executable. That is
/// what makes `14` §13.4 possible at all: a repair is verified by re-running the rule that
/// produced the finding, which requires the rule to be a thing that can be re-run on its
/// own rather than a branch inside one large scan.
/// </para>
/// <para>
/// A rule never modifies anything (`14` §13.1 rule 1). Nothing on this contract returns a
/// change, and a rule that fixed what it found would have taken the user's approval away
/// from them — the approval `07` requires before the environment is touched.
/// </para>
/// </remarks>
internal interface IDiagnosticRule
{
    /// <summary>The category this rule answers for.</summary>
    DiagnosticCategory Category { get; }

    /// <summary>Looks, and reports what it saw or why it could not look.</summary>
    Task<RuleOutcome> RunAsync(CancellationToken cancellationToken);
}

/// <summary>What one rule concluded.</summary>
/// <remarks>
/// Findings and "could not assess" are different answers, so they are different fields.
/// A rule that returned an empty finding list when it had not run would report a healthy
/// environment on the strength of having looked at nothing.
/// </remarks>
internal sealed record RuleOutcome
{
    private static readonly IReadOnlyList<DiagnosticFinding> None = [];

    public IReadOnlyList<DiagnosticFinding> Findings { get; init; } = None;

    /// <summary>
    /// Non-null when the category could not be assessed, naming why.
    /// </summary>
    /// <remarks>
    /// A stable key, translated at the boundary like every other code in the solution.
    /// </remarks>
    public string? UnassessedReasonCode { get; init; }

    public static RuleOutcome Clean() => new();

    public static RuleOutcome Found(IReadOnlyList<DiagnosticFinding> findings) =>
        new() { Findings = findings };

    public static RuleOutcome NotAssessed(string reasonCode) =>
        new() { UnassessedReasonCode = reasonCode };
}
