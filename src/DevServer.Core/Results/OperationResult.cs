namespace DevServer.Core.Results;

/// <summary>
/// The result of an operation: what happened, and what was reported while it happened.
/// </summary>
/// <remarks>
/// <para>
/// This is the shared return shape for the application layer. Expected outcomes and
/// operational failures travel as <em>data</em>, not as exceptions
/// (14-SOLUTION_ARCHITECTURE.md §17.3). Exceptions are reserved for defects.
/// </para>
/// <para>
/// <see cref="CompletedSteps"/> and <see cref="IncompleteSteps"/> are what make Rule 13
/// satisfiable: a caller can always describe how far a state-modifying operation got.
/// </para>
/// </remarks>
public class OperationResult
{
    private static readonly IReadOnlyList<Problem> NoProblems = [];
    private static readonly IReadOnlyList<string> NoSteps = [];

    protected OperationResult(
        OperationStatus status,
        IReadOnlyList<Problem>? problems = null,
        IReadOnlyList<string>? completedSteps = null,
        IReadOnlyList<string>? incompleteSteps = null)
    {
        Status = status;
        Problems = problems ?? NoProblems;
        CompletedSteps = completedSteps ?? NoSteps;
        IncompleteSteps = incompleteSteps ?? NoSteps;
    }

    public OperationStatus Status { get; }

    public IReadOnlyList<Problem> Problems { get; }

    /// <summary>Steps that completed. Reported even when the operation failed (Rule 13).</summary>
    public IReadOnlyList<string> CompletedSteps { get; }

    /// <summary>Steps that did not complete.</summary>
    public IReadOnlyList<string> IncompleteSteps { get; }

    public bool IsSuccess => Status == OperationStatus.Succeeded;

    public bool IsCancelled => Status == OperationStatus.Cancelled;

    /// <summary>True when the environment may have been left partly changed.</summary>
    public bool IsPartial => Status == OperationStatus.PartiallyCompleted;

    public static OperationResult Success() => new(OperationStatus.Succeeded);

    public static OperationResult Cancelled() => new(OperationStatus.Cancelled);

    public static OperationResult Failure(params Problem[] problems) =>
        new(OperationStatus.Failed, problems);

    public static OperationResult Partial(
        IReadOnlyList<string> completedSteps,
        IReadOnlyList<string> incompleteSteps,
        params Problem[] problems) =>
        new(OperationStatus.PartiallyCompleted, problems, completedSteps, incompleteSteps);

    /// <summary>
    /// The operation did what it set out to do, and something is worth reporting anyway.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Distinct from <see cref="Partial"/>, and the distinction is the environment. Partial
    /// means the environment may have been left half-changed and Rule 13 applies. This means
    /// the environment is exactly as intended, and a secondary undertaking around it did not
    /// hold — a shared installation whose files are in place and whose search-path entry
    /// could not be written (CR-30).
    /// </para>
    /// <para>
    /// Reporting one of those as a failure would tell the user to install something that is
    /// already installed; reporting it as a plain success would leave them typing a tool
    /// name that resolves to nothing, with no explanation anywhere.
    /// </para>
    /// </remarks>
    public static OperationResult SuccessWithProblems(params Problem[] problems) =>
        new(OperationStatus.Succeeded, problems);
}
