using DevServer.Core.Abstractions;

namespace DevServer.Tests.Support;

/// <summary>
/// An approval that answers however the test needs, and records what it was asked.
/// </summary>
/// <remarks>
/// This type is the reason the approval contract was moved from the presentation layer
/// to the Core (14-SOLUTION_ARCHITECTURE.md §5.5). With the contract where a workflow
/// can depend on it, "a refused approval changes nothing" is an assertion. With the
/// contract in the presentation layer it was a convention, and the destructive path was
/// the one path no test could reach.
/// </remarks>
internal sealed class FakeApprovalService : IApprovalService
{
    private readonly ApprovalDecision _decision;
    private readonly Func<int>? _stepsExecuted;

    private FakeApprovalService(ApprovalDecision decision, Func<int>? stepsExecuted = null)
    {
        _decision = decision;
        _stepsExecuted = stepsExecuted;
    }

    public int RequestCount { get; private set; }

    public ApprovalRequest? LastRequest { get; private set; }

    /// <summary>
    /// How many steps had run when approval was requested. Zero is the only correct
    /// answer: approval that arrives after the first change is not approval.
    /// </summary>
    public int StepsExecutedWhenAsked { get; private set; }

    public static FakeApprovalService Approving() => new(ApprovalDecision.Approved);

    /// <summary>Chooses what the question offers beside plain approval as well.</summary>
    public static FakeApprovalService ApprovingEverything() => new(ApprovalDecision.ApprovedWithOptional);

    public static FakeApprovalService Refusing() => new(ApprovalDecision.Declined);

    public Task<ApprovalDecision> RequestAsync(
        ApprovalRequest request,
        CancellationToken cancellationToken = default)
    {
        RequestCount++;
        LastRequest = request;
        StepsExecutedWhenAsked = _stepsExecuted?.Invoke() ?? 0;

        return Task.FromResult(_decision);
    }
}
