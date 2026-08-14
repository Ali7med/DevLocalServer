using DevServer.Core.Domain;
using DevServer.Core.Results;

namespace DevServer.Core.Capabilities;

/// <summary>
/// Starts or stops a set of Packages' services in dependency order, containing a failure.
/// </summary>
/// <remarks>
/// <para>
/// <b>CR-46(a) and (b), in one place, because two callers do the same thing for different
/// reasons.</b> An Environment's activation starts the services it supplies because the user
/// asked for the Environment; a Project's start starts the same services because the user asked
/// for the Project. The order and the containment must be identical — a Project started from
/// the Projects screen and an Environment activated from the Environments screen would
/// otherwise disagree about what "started" means for the same three services — and identical is
/// what one definition gets and two copies eventually do not.
/// </para>
/// <para>
/// <b>Neither <em>how</em> a service starts nor <em>who</em> asked is decided here.</b> Both
/// arrive as delegates, which is what lets the Environment Manager pass an operation that
/// records a person (CR-16) and the Project Manager pass one that records the Project (CR-4)
/// without this type knowing that either kind of requester exists. It holds no Service Manager
/// vocabulary at all — only <see cref="PackageId"/> — so it adds no module edge to any caller.
/// </para>
/// <para>
/// <b>It reports rather than decides.</b> What comes back is five lists and the reported
/// conditions; which of them is a failure, which is a partial success and what stable code each
/// one carries is the caller's, because the codes are per-operation (`07`) and the caller is
/// what the user asked for.
/// </para>
/// </remarks>
internal static class ServiceSweep
{
    /// <summary>Starts every member, in the order its declared dependencies imply.</summary>
    /// <remarks>
    /// <para>
    /// <b>A failure ends one branch of the graph and nothing else</b> — the owner's answer to
    /// CR-46(b), in their words: the failing service stops along with the services that depend
    /// on it, and the rest carries on and starts. So a member whose dependency failed is
    /// skipped if it had not started, and stopped if the order was such that it had; every
    /// member independent of the failure is started, because it would have worked and the user
    /// asked for it.
    /// </para>
    /// <para>
    /// <b>Neither alternative was chosen, and the difference is visible.</b> A roll-back would
    /// stop services that are running correctly and that other Projects sharing the Environment
    /// may be using; stopping at the first failure would leave the rest unstarted for a reason
    /// unrelated to it.
    /// </para>
    /// </remarks>
    public static async Task<SweepOutcome> StartAsync(
        IReadOnlyList<PackageId> members,
        Func<PackageId, IReadOnlyList<PackageId>> requires,
        Func<PackageId, CancellationToken, Task<OperationResult>> start,
        Func<PackageId, CancellationToken, Task<OperationResult>> stop,
        CancellationToken cancellationToken)
    {
        var completed = new List<PackageId>();
        var failed = new List<PackageId>();
        var skipped = new List<PackageId>();
        var reversed = new List<PackageId>();
        var stranded = new List<PackageId>();
        var problems = new List<Problem>();

        // What must not be started, because what it depends on did not start.
        var contained = new HashSet<PackageId>();

        foreach (var member in StartOrder.Of(members, requires))
        {
            if (contained.Contains(member))
            {
                skipped.Add(member);
                continue;
            }

            var started = await start(member, cancellationToken).ConfigureAwait(false);

            problems.AddRange(started.Problems);

            if (started.IsSuccess)
            {
                completed.Add(member);
                continue;
            }

            failed.Add(member);

            foreach (var dependent in StartOrder.Dependents(member, members, requires))
            {
                contained.Add(dependent);

                // Already started, so it is taken down rather than skipped. That the order
                // above normally prevents this does not make it unreachable: a dependency
                // cycle, or a declaration that could not be read, both produce it — and a
                // service left running against a dependency that never came up is exactly the
                // half-started state the containment exists to avoid.
                if (!completed.Remove(dependent))
                {
                    continue;
                }

                var stopped = await stop(dependent, cancellationToken).ConfigureAwait(false);

                problems.AddRange(stopped.Problems);

                // A take-down that was refused is not a take-down. Reporting it as reversed
                // would tell the user this service is down when it is running against a
                // dependency that never came up — the one state in this whole sweep that
                // nothing else will correct, and the one they most need naming.
                if (stopped.IsSuccess)
                {
                    reversed.Add(dependent);
                }
                else
                {
                    stranded.Add(dependent);
                }
            }
        }

        return new SweepOutcome
        {
            Completed = completed,
            Failed = failed,
            Skipped = skipped,
            Reversed = reversed,
            Stranded = stranded,
            Problems = problems,
        };
    }

    /// <summary>Stops every member, in the reverse of the order they start in.</summary>
    /// <remarks>
    /// <para>
    /// <b>Reverse, and derived from the same order rather than from a second rule.</b> A
    /// database stopped before the runtime that is talking to it is the partly written state
    /// Rule 13 exists to prevent, and the only ordering that avoids it is the one the start
    /// used, read backwards.
    /// </para>
    /// <para>
    /// <b>Nothing is contained.</b> A stop that fails does not prevent the next one: leaving
    /// the rest running because one service would not stop is the opposite of what the user
    /// asked for, and unlike a start there is no state a later stop could corrupt.
    /// </para>
    /// </remarks>
    public static async Task<SweepOutcome> StopAsync(
        IReadOnlyList<PackageId> members,
        Func<PackageId, IReadOnlyList<PackageId>> requires,
        Func<PackageId, CancellationToken, Task<OperationResult>> stop,
        CancellationToken cancellationToken)
    {
        var completed = new List<PackageId>();
        var failed = new List<PackageId>();
        var problems = new List<Problem>();

        foreach (var member in StartOrder.Of(members, requires).Reverse())
        {
            var stopped = await stop(member, cancellationToken).ConfigureAwait(false);

            problems.AddRange(stopped.Problems);

            if (stopped.IsSuccess)
            {
                completed.Add(member);
            }
            else
            {
                failed.Add(member);
            }
        }

        return new SweepOutcome
        {
            Completed = completed,
            Failed = failed,
            Skipped = [],
            Reversed = [],
            // A stop sweep attempts every member, so nothing is contained and nothing is left
            // running against a dependency that never came up. A refusal here is simply failed.
            Stranded = [],
            Problems = problems,
        };
    }

    /// <summary>The one result shape a sweep is reported as.</summary>
    /// <remarks>
    /// <para>
    /// <b><see cref="OperationResult.Partial"/> is only reached when it is true.</b> Nothing
    /// incomplete is a success; nothing completed is a failure — a partial result with an empty
    /// completed list would report "some of it worked" about an operation where none of it did.
    /// </para>
    /// <para>
    /// A sweep over nothing succeeds. An Environment that supplies no Packages, or a Project
    /// whose Environment supplies none, is a definition the user is allowed to create (`05`),
    /// and failing an operation on it would be this application objecting to something it
    /// permitted.
    /// </para>
    /// </remarks>
    public static OperationResult Report(
        SweepOutcome outcome,
        string component,
        string failedCode,
        string? skippedCode = null,
        string? reversedCode = null,
        string? strandedCode = null)
    {
        var problems = new List<Problem>(outcome.Problems);

        foreach (var member in outcome.Failed)
        {
            problems.Add(Problem.Error(failedCode, component: component, detail: member.Value));
        }

        // Warnings, not errors: nothing went wrong with these two groups. The errors are the
        // ones above, on the services that actually failed, and reporting the consequences as
        // errors too would tell the user four things are broken when one is.
        foreach (var member in outcome.Skipped)
        {
            problems.Add(Problem.Warning(
                skippedCode ?? failedCode, component: component, detail: member.Value));
        }

        foreach (var member in outcome.Reversed)
        {
            problems.Add(Problem.Warning(
                reversedCode ?? failedCode, component: component, detail: member.Value));
        }

        // An error, unlike the two above, because this one is not a consequence the caller
        // arranged: it is a service the application meant to take down and could not, and the
        // user is the only one who can now do anything about it.
        foreach (var member in outcome.Stranded)
        {
            problems.Add(Problem.Error(
                strandedCode ?? failedCode, component: component, detail: member.Value));
        }

        var completed = Named(outcome.Completed);
        var incomplete = Named(
            [.. outcome.Failed, .. outcome.Skipped, .. outcome.Reversed, .. outcome.Stranded]);

        if (incomplete.Count == 0)
        {
            return problems.Count > 0
                ? OperationResult.SuccessWithProblems([.. problems])
                : OperationResult.Success();
        }

        return completed.Count == 0
            ? OperationResult.Failure([.. problems])
            : OperationResult.Partial(completed, incomplete, [.. problems]);
    }

    private static IReadOnlyList<string> Named(IReadOnlyList<PackageId> members) =>
        [.. members.Select(member => member.Value)];
}

/// <summary>What one sweep did, one list per outcome.</summary>
/// <remarks>
/// Five lists rather than a count, because every one of them is something a caller shows the
/// user: what is running now, what would not start, what was not attempted, what was taken
/// down again, and what would not be taken down. A summary that said "two of four" would be the
/// same answer for five different situations.
/// </remarks>
internal sealed record SweepOutcome
{
    /// <summary>Members the operation succeeded for, and that were not taken down again.</summary>
    public required IReadOnlyList<PackageId> Completed { get; init; }

    /// <summary>Members the operation was attempted for and failed.</summary>
    public required IReadOnlyList<PackageId> Failed { get; init; }

    /// <summary>Members not attempted, because something they depend on failed.</summary>
    public required IReadOnlyList<PackageId> Skipped { get; init; }

    /// <summary>Members that had started, and were stopped because a dependency failed.</summary>
    public required IReadOnlyList<PackageId> Reversed { get; init; }

    /// <summary>Members that had started, should have been stopped, and would not stop.</summary>
    /// <remarks>
    /// Separate from <see cref="Reversed"/> because the two are opposite facts about the same
    /// attempt, and separate from <see cref="Failed"/> because nothing about this member's own
    /// start went wrong. It is running when the application has decided it should not be.
    /// </remarks>
    public required IReadOnlyList<PackageId> Stranded { get; init; }

    /// <summary>Everything the operations themselves reported, in the order they reported it.</summary>
    public required IReadOnlyList<Problem> Problems { get; init; }
}
