using DevServer.Core.Results;

namespace DevServer.Core.Modules.HealthManager;

/// <summary>
/// One detected problem.
/// </summary>
/// <remarks>
/// <para>
/// `07` requires four things of every detected issue: a description, a severity, the
/// affected component, and a recommended repair where one exists. They are the four
/// required members here, so a finding that omits one cannot be constructed.
/// </para>
/// <para>
/// <see cref="Code"/> is a key, not a sentence — the same arrangement the rest of the
/// solution uses (`14` §17.3 rule 5). It is what allows a finding raised in a rule to be
/// read in Arabic without the rule knowing any language exists.
/// </para>
/// </remarks>
public sealed record DiagnosticFinding
{
    public required DiagnosticCategory Category { get; init; }

    /// <summary>A stable key describing the problem. Translated at the boundary.</summary>
    public required string Code { get; init; }

    public required ProblemSeverity Severity { get; init; }

    /// <summary>
    /// The component the problem concerns — a Package identifier, a configuration file, a
    /// port. `07` requires diagnostic results to identify it, so "something is wrong" is
    /// not expressible.
    /// </summary>
    public required string Component { get; init; }

    /// <summary>
    /// Developer-facing context. Goes to the log and to the history; never to the user
    /// (11-NON_FUNCTIONAL_REQUIREMENTS.md).
    /// </summary>
    public string? Detail { get; init; }

    /// <summary>
    /// What would fix it, when this build can fix it. Null is the ordinary case.
    /// </summary>
    /// <remarks>
    /// A recommendation, never an action: producing it must not begin performing it
    /// (`14` §13.2 rule 2). Nothing on this record executes.
    /// </remarks>
    public RecommendedRepair? Repair { get; init; }
}

/// <summary>What a finding suggests be done about it.</summary>
public sealed record RecommendedRepair
{
    public required RepairAction Action { get; init; }

    /// <summary>
    /// The single thing the action applies to, in the terms the action needs — a Package
    /// identifier for both actions this build supports.
    /// </summary>
    /// <remarks>
    /// One target rather than a list. `07` restricts a repair to the components related to
    /// the reported issue, and the narrowest reading of "related" that is still useful is
    /// the one thing the finding named.
    /// </remarks>
    public required string Target { get; init; }

    /// <summary>The installed version the action applies to, when the target has versions.</summary>
    public string? Version { get; init; }
}
