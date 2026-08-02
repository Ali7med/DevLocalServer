namespace DevServer.Core.Results;

/// <summary>
/// Severity of a reported problem.
/// Required by 07-DIAGNOSTICS_AND_REPAIR.md ("Each detected issue shall provide ... Severity")
/// and used by the shared error model so every layer grades failures the same way.
/// </summary>
public enum ProblemSeverity
{
    /// <summary>Informational: nothing is wrong; the condition is worth reporting.</summary>
    Information = 0,

    /// <summary>Handled but abnormal: the operation continued, possibly degraded.</summary>
    Warning = 1,

    /// <summary>The operation, or a part of it, did not succeed.</summary>
    Error = 2,

    /// <summary>The application cannot continue in its current state.</summary>
    Critical = 3,
}
