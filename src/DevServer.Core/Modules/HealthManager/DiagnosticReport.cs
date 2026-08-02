using DevServer.Core.Results;

namespace DevServer.Core.Modules.HealthManager;

/// <summary>
/// The result of one diagnostic run.
/// </summary>
/// <remarks>
/// <para>
/// Three lists rather than one, because they answer three different questions and merging
/// them would lose the distinction that matters most: what was found, what was
/// <em>not looked at</em>, and what went wrong while looking.
/// </para>
/// <para>
/// <see cref="NotAssessed"/> is the honest half. A category whose subject does not exist
/// in this build — Projects and running services arrive in Phase 3 — is reported as not
/// assessed, never as clean. `14` §13.1 rule 3: a detector that cannot determine a state
/// says so, because a run that silently returned "no problems" for two of five categories
/// would be read as a clean environment by the one person relying on it.
/// </para>
/// </remarks>
public sealed record DiagnosticReport
{
    public required DateTimeOffset StartedAt { get; init; }

    public required DateTimeOffset CompletedAt { get; init; }

    /// <summary>Every problem detected, in category order.</summary>
    public required IReadOnlyList<DiagnosticFinding> Findings { get; init; }

    /// <summary>Categories that did not run, and why.</summary>
    public required IReadOnlyList<UnassessedCategory> NotAssessed { get; init; }

    /// <summary>
    /// Conditions met while running — a rule that threw, a source that could not be read.
    /// </summary>
    /// <remarks>
    /// Separate from findings on purpose. A rule that failed has not found a healthy
    /// environment and has not found a problem either; folding its failure into
    /// <see cref="Findings"/> would report a defect in this application as a defect in the
    /// user's environment.
    /// </remarks>
    public required IReadOnlyList<Problem> Problems { get; init; }

    /// <summary>True when every category ran and none of them found anything.</summary>
    /// <remarks>
    /// Requires <see cref="NotAssessed"/> to be empty as well. A run that skipped two
    /// categories is not a clean environment; it is a partial answer, and the difference is
    /// the whole reason the two lists are separate.
    /// </remarks>
    public bool IsClean => Findings.Count == 0 && NotAssessed.Count == 0 && Problems.Count == 0;

    /// <summary>The highest severity among the findings, or null when there are none.</summary>
    public ProblemSeverity? WorstSeverity =>
        Findings.Count == 0 ? null : Findings.Max(f => f.Severity);
}

/// <summary>A category that could not be assessed, and the reason.</summary>
public sealed record UnassessedCategory
{
    public required DiagnosticCategory Category { get; init; }

    /// <summary>A stable key naming the reason. Translated at the boundary.</summary>
    public required string ReasonCode { get; init; }
}
