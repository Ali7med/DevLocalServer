namespace DevServer.Core.Results;

/// <summary>
/// The outcome of an operation.
/// </summary>
/// <remarks>
/// <see cref="PartiallyCompleted"/> exists because of Rule 13
/// (00-ARCHITECTURE_RULES.md): the system must never leave the environment in a
/// partially configured state <em>without reporting it</em>. Rule 13 does not require
/// that partial states never occur — it requires that they are never silent. Collapsing
/// this value into <see cref="Failed"/> would make the distinction unreportable.
/// </remarks>
public enum OperationStatus
{
    /// <summary>Everything the operation set out to do was done.</summary>
    Succeeded = 0,

    /// <summary>Some steps completed and some did not. What was done is reported.</summary>
    PartiallyCompleted = 1,

    /// <summary>The operation did not complete. Nothing was left half-applied.</summary>
    Failed = 2,

    /// <summary>The caller cancelled. Cancellation is not a failure.</summary>
    Cancelled = 3,
}
