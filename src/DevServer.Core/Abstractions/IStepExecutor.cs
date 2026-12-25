using DevServer.Core.Results;

namespace DevServer.Core.Abstractions;

/// <summary>
/// Carries out one resolved step of a package operation.
/// </summary>
/// <remarks>
/// <para>
/// The workflow decides <em>what happens in what order</em>; this performs it
/// (14-SOLUTION_ARCHITECTURE.md §5.4, §5.7). The split is what keeps the pipeline
/// testable: a workflow that expanded archives and started processes itself could only
/// be exercised against a real machine, and the Rule 13 behaviour that matters most —
/// what happens when step four of six fails — is the hardest thing to arrange for real.
/// </para>
/// <para>
/// Implementations report; they do not decide. An executor that retried, chose an
/// alternative, or suppressed a failure would be making a decision that belongs to the
/// workflow (§5.7).
/// </para>
/// </remarks>
public interface IStepExecutor
{
    /// <summary>
    /// Executes one step and reports what happened.
    /// </summary>
    /// <remarks>
    /// Returns a result rather than throwing for an operational failure: a locked file
    /// or a process that will not start are expected outcomes of this work, and the
    /// pipeline needs them as data so it can report how far it got (§17.2 class 2). One that failed
    /// after it had begun to write is partial, and one that failed before that is not.
    /// </remarks>
    Task<OperationResult> ExecuteAsync(ResolvedStep step, CancellationToken cancellationToken = default);
}

/// <summary>
/// A step with every placeholder already resolved, ready to be carried out.
/// </summary>
/// <remarks>
/// <para>
/// Resolution happens before execution, deliberately. An executor handed a raw
/// declaration would have to resolve <c>{root}</c> itself, which puts path construction
/// in the layer least able to validate it — and gives every executor its own chance to
/// get containment wrong.
/// </para>
/// <para>
/// <see cref="Kind"/> is a plain string rather than the Package layer's enumeration,
/// because <c>DevServer.Core</c> does not reference <c>DevServer.Packages</c> (C2). The
/// interpreter names the kind; the Core carries it through without understanding it.
/// </para>
/// </remarks>
public sealed record ResolvedStep
{
    /// <summary>What kind of step this is, as the Package Definition layer named it.</summary>
    public required string Kind { get; init; }

    /// <summary>A stable label for reporting which steps completed (Rule 13).</summary>
    public required string Label { get; init; }

    /// <summary>The resolved parameters. Paths here are absolute and already contained.</summary>
    public required IReadOnlyDictionary<string, string> Parameters { get; init; }

    /// <summary>Resolved arguments, one element per argument. Never a command line.</summary>
    public IReadOnlyList<string> Arguments { get; init; } = [];

    /// <summary>Whether carrying this step out changes the environment.</summary>
    /// <remarks>
    /// Drives whether the operation needs approval (C23) and whether it needs a restore
    /// point (C43). A step that reads is neither.
    /// </remarks>
    public bool ModifiesEnvironment { get; init; } = true;

    /// <summary>How long the step may take before it is stopped and reported.</summary>
    public TimeSpan Timeout { get; init; } = TimeSpan.FromMinutes(5);
}
