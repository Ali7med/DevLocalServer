using DevServer.Core.Abstractions;
using DevServer.Core.Results;

namespace DevServer.Tests.Support;

/// <summary>
/// Resolves a plan into steps, and records what it was given to resolve against.
/// </summary>
/// <remarks>
/// <para>
/// <b>It derives the steps from the plan by default, and that is the point.</b> The
/// pipeline refuses an operation whose resolved steps are not the ones its approval
/// described, so a double that invented an unrelated list would make every installation
/// test fail for a reason unrelated to what it was testing. Deriving keeps the labels
/// identical the way the real resolver does — one rule, in the Package Definition layer —
/// and leaves <see cref="Steps"/> for the tests that want to break that agreement
/// deliberately.
/// </para>
/// <para>
/// <see cref="Requests"/> is what makes the ordering assertable. The real question an
/// installation test asks is <em>when</em> resolution happened, and the answer is visible
/// only in what it was handed: a resolution that carries an artifact path is one that
/// happened after retrieval.
/// </para>
/// </remarks>
internal sealed class FakeStepPlanResolver : IStepPlanResolver
{
    private readonly List<StepResolutionRequest> _requests = [];

    /// <summary>What resolution was asked for, in order.</summary>
    public IReadOnlyList<StepResolutionRequest> Requests => _requests;

    /// <summary>The steps to answer with, instead of the ones the plan describes.</summary>
    public IReadOnlyList<ResolvedStep>? Steps { get; init; }

    /// <summary>Makes resolution report this condition rather than answering.</summary>
    /// <remarks>
    /// The shipped catalog's real behaviour today: a plan whose kinds need an artifact that
    /// was not retrieved refuses. A test arranges it here rather than by omitting the
    /// artifact, because omitting it would also change what the retrieval double did.
    /// </remarks>
    public Problem? Fails { get; init; }

    public OperationResult<IReadOnlyList<ResolvedStep>> Resolve(
        StepPlan plan,
        StepResolutionRequest request)
    {
        _requests.Add(request);

        if (Fails is { } problem)
        {
            return OperationResult<IReadOnlyList<ResolvedStep>>.Failure(problem);
        }

        IReadOnlyList<ResolvedStep> steps = Steps ??
        [
            .. plan.Steps.Select(step => new ResolvedStep
            {
                Kind = step.Kind,
                Label = step.Label,
                Parameters = new Dictionary<string, string>(StringComparer.Ordinal),
                ModifiesEnvironment = step.ModifiesEnvironment,
            }),
        ];

        return OperationResult<IReadOnlyList<ResolvedStep>>.Success(steps);
    }
}
