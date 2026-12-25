using DevServer.Core.Abstractions;
using DevServer.Core.Results;

namespace DevServer.Tests.Support;

/// <summary>
/// A step executor that records what it was asked to do and can be told to fail at a
/// chosen step.
/// </summary>
/// <remarks>
/// This is the point of separating the workflow from execution
/// (14-SOLUTION_ARCHITECTURE.md §5.4, §5.7). Arranging for step four of six to fail
/// against a real file system is awkward and slow; here it is one property, so the
/// Rule 13 behaviour that matters most is the easiest thing to test rather than the
/// hardest.
/// </remarks>
internal sealed class FakeStepExecutor : IStepExecutor
{
    private readonly List<string> _executed = [];

    /// <summary>The label of the step that should fail, if any.</summary>
    public string? FailAt { get; init; }

    /// <summary>Whether the step that fails had begun to write.</summary>
    public bool FailsHalfWay { get; init; }

    /// <summary>Runs after each successful step, for arranging cancellation mid-run.</summary>
    public Action<string>? OnExecuted { get; init; }

    /// <summary>Runs inside each step before it finishes, for arranging a Stop in its middle.</summary>
    public Action<string>? OnExecuting { get; init; }

    /// <summary>The labels executed, in order.</summary>
    public IReadOnlyList<string> Executed => _executed;

    public Task<OperationResult> ExecuteAsync(
        ResolvedStep step,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(step);

        OnExecuting?.Invoke(step.Label);

        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromResult(OperationResult.Cancelled());
        }

        if (string.Equals(step.Label, FailAt, StringComparison.Ordinal))
        {
            // An operational failure travels as data, not as an exception (§17.2 class 2).
            var problem = Problem.Error("StepFailed", step.Label);

            return Task.FromResult(FailsHalfWay
                ? OperationResult.Partial([], [step.Label], problem)
                : OperationResult.Failure(problem));
        }

        _executed.Add(step.Label);
        OnExecuted?.Invoke(step.Label);

        return Task.FromResult(OperationResult.Success());
    }
}
