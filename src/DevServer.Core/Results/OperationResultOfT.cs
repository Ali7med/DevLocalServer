namespace DevServer.Core.Results;

/// <summary>
/// An <see cref="OperationResult"/> that carries a value when it succeeds.
/// </summary>
/// <remarks>
/// <see cref="Value"/> is only meaningful when <see cref="OperationResult.IsSuccess"/>
/// is true. Callers check the status before reading it; there is deliberately no
/// throwing accessor, because a result type that throws on inspection defeats its own
/// purpose.
/// </remarks>
public sealed class OperationResult<T> : OperationResult
{
    private OperationResult(
        OperationStatus status,
        T? value,
        IReadOnlyList<Problem>? problems = null,
        IReadOnlyList<string>? completedSteps = null,
        IReadOnlyList<string>? incompleteSteps = null)
        : base(status, problems, completedSteps, incompleteSteps)
    {
        Value = value;
    }

    public T? Value { get; }

    public static OperationResult<T> Success(T value) =>
        new(OperationStatus.Succeeded, value);

    public static new OperationResult<T> Cancelled() =>
        new(OperationStatus.Cancelled, default);

    public static new OperationResult<T> Failure(params Problem[] problems) =>
        new(OperationStatus.Failed, default, problems);

    /// <summary>
    /// A degraded success: a usable value was produced, but something was reported
    /// on the way. Used when a configuration file was unreadable and defaults were
    /// applied — 05-CONFIGURATION_SYSTEM.md requires the user to be told, and
    /// 14-SOLUTION_ARCHITECTURE.md §14.2 requires startup to continue regardless.
    /// </summary>
    public static OperationResult<T> SuccessWithProblems(T value, params Problem[] problems) =>
        new(OperationStatus.Succeeded, value, problems);
}
