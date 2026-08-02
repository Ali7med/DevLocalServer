namespace DevServer.Core.Results;

/// <summary>
/// A single reported condition: what happened, how serious it is, and what it affected.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="Code"/> is a stable identifier, not a message. The presentation layer maps
/// it to localized text — 14-SOLUTION_ARCHITECTURE.md §17.3 rule 5 keeps user-facing
/// wording out of the domain and application layers, which is also what allows the
/// application to be presented in more than one language (CR-7).
/// </para>
/// <para>
/// <see cref="Detail"/> is developer-facing context for the log only. It must never be
/// shown to the user: 11-NON_FUNCTIONAL_REQUIREMENTS.md forbids surfacing internals.
/// </para>
/// </remarks>
public sealed record Problem
{
    public required string Code { get; init; }

    public required ProblemSeverity Severity { get; init; }

    /// <summary>The component the problem concerns, per 07-DIAGNOSTICS_AND_REPAIR.md.</summary>
    public string? Component { get; init; }

    /// <summary>Developer-facing context. Goes to the log; never to the user.</summary>
    public string? Detail { get; init; }

    public static Problem Warning(string code, string? component = null, string? detail = null) =>
        new() { Code = code, Severity = ProblemSeverity.Warning, Component = component, Detail = detail };

    public static Problem Error(string code, string? component = null, string? detail = null) =>
        new() { Code = code, Severity = ProblemSeverity.Error, Component = component, Detail = detail };

    public static Problem Critical(string code, string? component = null, string? detail = null) =>
        new() { Code = code, Severity = ProblemSeverity.Critical, Component = component, Detail = detail };
}
