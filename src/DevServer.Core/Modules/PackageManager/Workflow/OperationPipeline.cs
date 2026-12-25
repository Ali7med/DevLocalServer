using DevServer.Core.Abstractions;
using DevServer.Core.Results;
using Microsoft.Extensions.Logging;

namespace DevServer.Core.Modules.PackageManager.Workflow;

/// <summary>
/// The single ordered path every package operation passes through (Rule 6).
/// </summary>
/// <remarks>
/// <para>
/// Install, update, repair and remove differ only in the steps they carry. Everything
/// that makes an operation safe — a restore point before the first change, approval
/// before the environment changes, ordered execution, stopping at the first failure,
/// putting the prior state back, reporting how far it got, recording what happened —
/// belongs to the path rather than to any one operation. That is what Rule 6 buys: a
/// shortcut path would be a path without those, and it would be added for the operation
/// someone was in a hurry to ship.
/// </para>
/// <para>
/// <b>Restore points arrive here with CR-23.</b> Update, repair and remove are protected;
/// install is not, because it creates a root that did not exist and its undo is deleting
/// that derived root. A protected operation that cannot be protected still does not run —
/// the blanket refusal that stood here while CR-23 was open has become a refusal on a much
/// narrower condition, which is the shape C43 always had.
/// </para>
/// </remarks>
internal sealed class OperationPipeline
{
    private readonly IStepExecutor _executor;
    private readonly IApprovalService _approval;
    private readonly IRestorePointService _restorePoints;
    private readonly IOperationHistory _history;
    private readonly IClock _clock;
    private readonly ILogger _log;

    public OperationPipeline(
        IStepExecutor executor,
        IApprovalService approval,
        IRestorePointService restorePoints,
        IOperationHistory history,
        IClock clock,
        ILogger log)
    {
        _executor = executor;
        _approval = approval;
        _restorePoints = restorePoints;
        _history = history;
        _clock = clock;
        _log = log;
    }

    /// <summary>
    /// The operations that change state the user already had, and what each maps to.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Install and update are both absent by decision (CR-23 as corrected), not by
    /// omission. Each creates a versioned root that did not exist and modifies nothing
    /// prior, so the undo for both is removing what they created. Repair re-extracts and
    /// re-renders inside an existing root; remove deletes one.
    /// </para>
    /// <para>
    /// A dictionary rather than a list because the mapping is the answer: a name that is
    /// not a key is not protected, and there is exactly one place to look to find out
    /// which.
    /// </para>
    /// </remarks>
    private static readonly IReadOnlyDictionary<string, ProtectedOperation> Protected =
        new Dictionary<string, ProtectedOperation>(StringComparer.Ordinal)
        {
            ["repair"] = ProtectedOperation.Repair,
            ["remove"] = ProtectedOperation.Remove,
        };

    /// <summary>The label the derived deletion reports under.</summary>
    private const string DerivedLabel = "derived";

    /// <summary>The label an unrecorded attempt reports as incomplete.</summary>
    private const string HistoryLabel = "record-operation";

    /// <summary>Runs one operation end to end.</summary>
    /// <param name="request">What to run.</param>
    /// <param name="derivedWork">
    /// Work the pipeline performs after the declared steps, when the operation has any.
    /// Removal's deletion is derived from the installation record rather than declared
    /// (`17` §3.5), and running it here rather than outside is what keeps Rule 6 exact —
    /// the deletion is covered by the same approval, the same restore point and the same
    /// history row as everything else.
    /// </param>
    /// <param name="additionalEffects">
    /// Effects to name in the approval that no declared step describes — again, removal's
    /// deletion. An approval listing only the declared steps would ask the user to approve
    /// a removal without mentioning that anything is deleted.
    /// </param>
    /// <param name="cancellationToken">
    /// Stops the preparation and the steps. What follows them — the undo, the restore point and the
    /// history row — runs whatever it says.
    /// </param>
    /// <param name="prepare">
    /// Work that must happen after the user approves and before the first declared step,
    /// and the steps it produced.
    /// <para>
    /// Installation retrieves and verifies its artifact here — after approval so that a
    /// declined installation costs no bandwidth, and before the first step so that nothing
    /// unverified is ever unpacked (Section 12.5 rule 3). It runs inside the pipeline
    /// rather than before it because a retrieval performed outside would be a retrieval
    /// the user never approved.
    /// </para>
    /// <para>
    /// It returns the steps because for an installation this is the first moment they can
    /// exist: two of the six declared kinds resolve against the artifact's path, and until
    /// preparation has run there is no path. A stage that returned only success would leave
    /// the pipeline holding a plan it is not allowed to read (Rule 3) and no way to obtain
    /// what it describes. An operation whose steps were already resolved returns none, and
    /// the ones on the request are used.
    /// </para>
    /// </param>
    public async Task<OperationResult> ExecuteAsync(
        PackageOperationRequest request,
        Func<CancellationToken, Task<OperationResult>>? derivedWork = null,
        Func<CancellationToken, Task<OperationResult<IReadOnlyList<ResolvedStep>>>>? prepare = null,
        IReadOnlyList<ApprovalEffect>? additionalEffects = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var component = request.PackageId.Value;
        var started = _clock.UtcNow;

        // Counted from the plan when there is one, because the count is reported to the
        // user and written to history before the steps can exist. A plan that described
        // four steps and a history row that said zero would be the same operation
        // disagreeing with itself about what it set out to do.
        var declaredCount = request.Plan?.Steps.Count ?? request.Steps.Count;
        var stepsTotal = declaredCount + (derivedWork is null ? 0 : 1);

        // The steps to run. Replaced by whatever preparation resolves, when it resolves
        // any; until then this is empty for a planned operation, and no stage before
        // preparation reads it.
        var steps = request.Steps;

        _log.LogInformation(
            "Package operation {Operation} {OperationId} starting for {Package} with {StepCount} steps",
            request.Operation,
            request.OperationId,
            component,
            stepsTotal);

        // Stage 1 — preconditions. An operation with nothing to do would otherwise report
        // success, which is indistinguishable from having done the work. Derived work
        // counts: removal legitimately declares no steps at all.
        if (stepsTotal == 0)
        {
            return await FinishAsync(
                request,
                started,
                OperationOutcome.Refused,
                completed: 0,
                stepsTotal,
                point: null,
                OperationResult.Failure(Problem.Error(ProblemCodes.OperationHasNoSteps, component, request.Operation)))
                .ConfigureAwait(false);
        }

        // Stage 2 — the restore point, before anything is touched.
        var isProtected = Protected.TryGetValue(request.Operation, out var protectedOperation);
        RestorePoint? point = null;

        if (isProtected)
        {
            if (request.InstallationRecord is null)
            {
                // Refused rather than run: with no record there is nothing to capture from
                // and nothing to restore to, and C43 is a constraint rather than a
                // preference.
                _log.LogWarning(
                    "Operation {Operation} for {Package} refused: no installation record to protect",
                    request.Operation,
                    component);

                return await FinishAsync(
                    request,
                    started,
                    OperationOutcome.Refused,
                    completed: 0,
                    stepsTotal,
                    point: null,
                    OperationResult.Failure(Problem.Error(ProblemCodes.OperationRecordMissing, component, request.Operation)))
                    .ConfigureAwait(false);
            }

            var capture = await _restorePoints.CaptureAsync(
                new RestorePointRequest
                {
                    Operation = protectedOperation,
                    InstallationRecord = request.InstallationRecord,
                    ConfigurationFiles = request.ConfigurationFiles,
                    ServiceDefinition = request.ServiceDefinition,
                },
                cancellationToken).ConfigureAwait(false);

            if (capture.IsCancelled)
            {
                return await FinishAsync(
                    request,
                    started,
                    OperationOutcome.Declined,
                    completed: 0,
                    stepsTotal,
                    point: null,
                    OperationResult.Cancelled()).ConfigureAwait(false);
            }

            if (!capture.IsSuccess || capture.Value is null)
            {
                _log.LogError(
                    "Operation {Operation} for {Package} refused: the prior state could not be captured",
                    request.Operation,
                    component);

                return await FinishAsync(
                    request,
                    started,
                    OperationOutcome.Refused,
                    completed: 0,
                    stepsTotal,
                    point: null,
                    OperationResult.Failure([.. Explain(capture.Problems, component)])).ConfigureAwait(false);
            }

            point = capture.Value;
        }

        // Stage 3 — approval, before anything is changed. Refusal is an outcome, not a
        // failure: the user answered, and the answer was no (C23).
        //
        // Described from the plan when there is one. That is not a weakening: the plan is
        // the only description that exists this early, and it exists this early precisely
        // so the user is asked before their bandwidth is spent (§12.5). What the plan
        // describes and what eventually runs are compared at stage 3b.
        var modifying = ModifyingEffects(request);

        // An additional effect counts. It is the only effect some operations have that the
        // declared steps cannot describe — a repair's retrieval (CR-28), a removal's
        // dependants — and an operation that named one and then skipped the approval
        // because no *step* modified anything would perform the very thing the effect was
        // added to disclose.
        var changesSomething =
            modifying.Count > 0 || derivedWork is not null || additionalEffects is { Count: > 0 };

        if (changesSomething)
        {
            var decision = await RequestApprovalAsync(request, modifying, additionalEffects, cancellationToken)
                .ConfigureAwait(false);

            if (decision != ApprovalDecision.Approved)
            {
                _log.LogInformation(
                    "Operation {Operation} for {Package} was not approved",
                    request.Operation,
                    component);

                // Released rather than kept. Nothing changed, so there is nothing to go
                // back to, and keeping it would spend one of the five a Package is allowed
                // on an operation that never ran.
                await ReleaseAsync(request, point).ConfigureAwait(false);

                return await FinishAsync(
                    request,
                    started,
                    OperationOutcome.Declined,
                    completed: 0,
                    stepsTotal,
                    point: null,
                    OperationResult.Cancelled()).ConfigureAwait(false);
            }
        }

        // Stage 3a — preparation, after consent and before the first change. An artifact
        // is retrieved and verified here; if it cannot be, no declared step ever runs and
        // the environment is exactly as it was.
        if (prepare is not null)
        {
            OperationResult<IReadOnlyList<ResolvedStep>> prepared;

            try
            {
                prepared = await prepare(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // The same answer said the other way. It has to end below as well, or the restore
                // point is kept and the history never hears of the attempt.
                prepared = OperationResult<IReadOnlyList<ResolvedStep>>.Cancelled();
            }

            if (!prepared.IsSuccess)
            {
                // Stopped by the user, here or on the Downloads page (CR-85), is no failure.
                _log.Log(
                    prepared.IsCancelled ? LogLevel.Information : LogLevel.Error,
                    "Operation {Operation} for {Package} stopped before its first step",
                    request.Operation,
                    component);

                await ReleaseAsync(request, point).ConfigureAwait(false);

                return await FinishAsync(
                    request,
                    started,
                    prepared.IsCancelled ? OperationOutcome.Declined : OperationOutcome.Failed,
                    completed: 0,
                    stepsTotal,
                    point: null,
                    prepared.IsCancelled ? OperationResult.Cancelled() : OperationResult.Failure([.. prepared.Problems]))
                    .ConfigureAwait(false);
            }

            if (prepared.Value is { } resolved)
            {
                steps = resolved;
            }
        }

        // Stage 3b — what runs must be what was approved.
        //
        // Approval and resolution happen at two different moments, and they have to: the
        // artifact the steps act on does not exist until the user has said yes. So their
        // agreement is a fact to be checked rather than assumed. A resolution that produced
        // a different set of steps would run work nobody was shown, which is the one thing
        // an approval exists to make impossible — and it is caught here, before the first
        // step, so the environment is untouched.
        if (request.Plan is { } plan && !Describes(plan, steps))
        {
            _log.LogError(
                "Operation {Operation} for {Package} resolved to steps its approval did not describe",
                request.Operation,
                component);

            await ReleaseAsync(request, point).ConfigureAwait(false);

            return await FinishAsync(
                request,
                started,
                OperationOutcome.Refused,
                completed: 0,
                stepsTotal,
                point: null,
                OperationResult.Failure(Problem.Error(
                    ProblemCodes.PlanStepsNotAsApproved, component, request.Operation))).ConfigureAwait(false);
        }

        // Stage 4 — execute in order, stopping at the first failure.
        var (result, completedCount) = await RunAsync(
            request, steps, derivedWork, component, started, cancellationToken).ConfigureAwait(false);

        // Stage 5 — settle the restore point according to what actually happened. Nothing from here
        // on takes the user's token: Stop ends the work, and putting back and writing down what was
        // done is not the work.
        if (result.IsSuccess)
        {
            await ReleaseAsync(request, point).ConfigureAwait(false);

            return await FinishAsync(
                request, started, OperationOutcome.Succeeded, completedCount, stepsTotal,
                point: null, result).ConfigureAwait(false);
        }

        var rolledBack = await RollBackAsync(request, point, result).ConfigureAwait(false);

        return await FinishAsync(
            request,
            started,
            rolledBack.Result.IsPartial ? OperationOutcome.PartiallyCompleted
                : rolledBack.Result.IsCancelled ? OperationOutcome.Declined
                : OperationOutcome.Failed,
            completedCount,
            stepsTotal,
            // Referenced only when the restore failed and the point was kept, so a second
            // attempt is possible and the entry that explains it survives pruning.
            rolledBack.Kept ? point : null,
            rolledBack.Result).ConfigureAwait(false);
    }

    // ---- stages ----

    private async Task<(OperationResult Result, int Completed)> RunAsync(
        PackageOperationRequest request,
        IReadOnlyList<ResolvedStep> steps,
        Func<CancellationToken, Task<OperationResult>>? derivedWork,
        string component,
        DateTimeOffset started,
        CancellationToken cancellationToken)
    {
        var completed = new List<string>();

        for (var index = 0; index < steps.Count; index++)
        {
            var step = steps[index];

            if (cancellationToken.IsCancellationRequested)
            {
                // Cancellation is not failure, but it still leaves a partial environment
                // when steps have already run — and Rule 13 requires that to be reported
                // rather than described as a clean stop.
                return (Stop(request, steps, completed, index, OperationStatus.Cancelled, component, null), completed.Count);
            }

            var result = await _executor.ExecuteAsync(step, cancellationToken).ConfigureAwait(false);

            // What a step had already overwritten in an existing installation has to be said. A new
            // root that was never finished is no loss.
            var isExisting = Protected.ContainsKey(request.Operation) || request.Overwrites;

            if (result.IsCancelled)
            {
                // A template is written in one move or not at all.
                var interrupted = isExisting && step.ModifiesEnvironment && step.Kind != "renderTemplate";

                return (
                    Stop(request, steps, completed, index, OperationStatus.Cancelled, component, null, interrupted),
                    completed.Count);
            }

            if (!result.IsSuccess)
            {
                _log.LogError(
                    "Step {Step} of {Operation} failed for {Package} after {Completed} completed steps",
                    step.Label,
                    request.Operation,
                    component,
                    completed.Count);

                return (
                    Stop(request, steps, completed, index, OperationStatus.Failed, component, result.Problems, isExisting && result.IsPartial),
                    completed.Count);
            }

            completed.Add(step.Label);
        }

        if (derivedWork is not null)
        {
            var derived = await derivedWork(cancellationToken).ConfigureAwait(false);

            if (derived.IsCancelled)
            {
                // Before it began: work that has begun is finished.
                return (
                    completed.Count == 0
                        ? OperationResult.Cancelled()
                        : OperationResult.Partial(
                            completed,
                            [DerivedLabel],
                            Problem.Error(ProblemCodes.OperationStoppedPartway, component, request.Operation)),
                    completed.Count);
            }

            if (!derived.IsSuccess)
            {
                // The derived work runs last, so everything declared has already completed.
                // Reporting a clean failure would say nothing happened, which is the
                // opposite of the truth.
                return (
                    OperationResult.Partial(completed, [DerivedLabel], [.. derived.Problems]),
                    completed.Count);
            }

            completed.Add(DerivedLabel);
        }

        _log.LogInformation(
            "Package operation {Operation} completed for {Package} in {Elapsed}",
            request.Operation,
            component,
            _clock.UtcNow - started);

        return (OperationResult.Success(), completed.Count);
    }

    /// <summary>
    /// Puts the prior state back after a failed operation, and reports when it could not.
    /// </summary>
    /// <remarks>
    /// CR-23: a failed restore is fatal and reported, never logged and carried past. The
    /// alternative leaves a Package the application believes it repaired. The point is then
    /// kept rather than released, so a second attempt is still possible. Never cancelled: an
    /// operation that was stopped needs its undo as much as one that failed.
    /// </remarks>
    private async Task<(OperationResult Result, bool Kept)> RollBackAsync(
        PackageOperationRequest request,
        RestorePoint? point,
        OperationResult failure)
    {
        if (point is null)
        {
            return (failure, false);
        }

        var report = await _restorePoints.RestoreAsync(request.PackageId, point.Id, CancellationToken.None)
            .ConfigureAwait(false);

        if (report.IsSuccess)
        {
            _log.LogInformation(
                "Prior state restored for {Package} after {Operation} failed",
                request.PackageId.Value,
                request.Operation);

            await ReleaseAsync(request, point).ConfigureAwait(false);
            return (failure, false);
        }

        _log.LogCritical(
            "Restore failed for {Package} after {Operation} failed; {Restored} restored, {NotRestored} not",
            request.PackageId.Value,
            request.Operation,
            report.Restored.Count,
            report.NotRestored.Count);

        var problems = new List<Problem>(failure.Problems)
        {
            Problem.Critical(
                ProblemCodes.RestorePointRestoreFailed,
                request.PackageId.Value,
                $"{report.NotRestored.Count} item(s) not restored"),
        };

        problems.AddRange(report.Problems);

        // Partial rather than Failed: the environment is now in a state that is neither
        // what it was nor what was asked for, and that is exactly what partial means.
        return (
            OperationResult.Partial(
                failure.CompletedSteps.Count > 0 ? failure.CompletedSteps : [request.Operation],
                failure.IncompleteSteps,
                [.. problems]),
            true);
    }

    /// <summary>Writes the one history row for this attempt and returns the result.</summary>
    /// <remarks>
    /// CR-12: a history write that fails is an operation failure, because the state changed
    /// and the record of it did not — after which the application can no longer answer what
    /// it did to the machine. A successful operation whose row could not be written is
    /// therefore reported as partially completed: part of what the operation owed was not
    /// done. It is not rolled back, because undoing working software to punish a
    /// bookkeeping failure would be the larger harm.
    /// </remarks>
    private async Task<OperationResult> FinishAsync(
        PackageOperationRequest request,
        DateTimeOffset started,
        OperationOutcome outcome,
        int completed,
        int stepsTotal,
        RestorePoint? point,
        OperationResult result)
    {
        var entry = new OperationHistoryEntry
        {
            OperationId = request.OperationId,
            StartedAt = started,
            CompletedAt = _clock.UtcNow,
            PackageId = request.PackageId,
            Version = request.Version ?? request.InstallationRecord?.Version,
            Operation = request.Operation,
            Outcome = outcome,
            ProblemCode = result.Problems.Count > 0 ? result.Problems[0].Code : null,
            DeclarationRevision = request.DeclarationRevision ?? request.InstallationRecord?.DeclarationRevision,
            RestorePointId = point?.Id,
            StepsCompleted = completed,
            StepsTotal = stepsTotal,
        };

        var recorded = await _history.RecordAsync(entry, CancellationToken.None).ConfigureAwait(false);

        if (recorded.IsSuccess)
        {
            return result;
        }

        _log.LogError(
            "Operation {OperationId} for {Package} finished but could not be recorded",
            request.OperationId,
            request.PackageId.Value);

        var problems = new List<Problem>(result.Problems);
        problems.AddRange(recorded.Problems);

        return OperationResult.Partial(
            result.CompletedSteps.Count > 0 ? result.CompletedSteps : [request.Operation],
            [HistoryLabel],
            [.. problems]);
    }

    // ---- helpers ----

    private async Task ReleaseAsync(
        PackageOperationRequest request,
        RestorePoint? point)
    {
        if (point is null)
        {
            return;
        }

        var released = await _restorePoints.ReleaseAsync(request.PackageId, point.Id, CancellationToken.None)
            .ConfigureAwait(false);

        if (!released.IsSuccess)
        {
            // Bounded waste, not a reason to fail an operation that worked: the per-package
            // bound of five releases the oldest anyway, so this cannot accumulate.
            _log.LogWarning(
                "Restore point {Point} for {Package} could not be released",
                point.Id,
                request.PackageId.Value);
        }
    }

    /// <summary>
    /// Every change the operation intends to make, as it can be described before it runs.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Read from the plan when the operation has one, and from the resolved steps when it
    /// does not. The two are the same statement made with different amounts of knowledge:
    /// a resolved step can name the absolute path it will write, while a plan can only name
    /// the target the declaration writes — because approval necessarily precedes both
    /// retrieval and resolution (§12.5), so no resolved path exists at that point to show.
    /// </para>
    /// <para>
    /// The precision that is lost is display precision only. Containment is not enforced by
    /// what the approval prints: the resolver confirms a resolved path stays inside its
    /// intended root, and the executor confirms it again on every entry it writes (C37).
    /// The alternative to naming the declared target was naming nothing, which would have
    /// asked the user to approve a list of step labels.
    /// </para>
    /// </remarks>
    private static IReadOnlyList<ApprovalEffect> ModifyingEffects(PackageOperationRequest request)
    {
        if (request.Plan is { } plan)
        {
            return
            [
                .. plan.Steps
                    .Where(step => step.ModifiesEnvironment)
                    .Select(step => new ApprovalEffect
                    {
                        Kind = EffectOf(step.Kind),
                        Target = step.Target ?? step.Label,
                        PackageId = request.PackageId,
                    }),
            ];
        }

        return
        [
            .. request.Steps
                .Where(step => step.ModifiesEnvironment)
                .Select(step => new ApprovalEffect
                {
                    Kind = EffectOf(step.Kind),
                    Target = step.Parameters.TryGetValue("target", out var target)
                        ? target
                        : step.Label,
                    PackageId = request.PackageId,
                }),
        ];
    }

    /// <summary>
    /// Whether the resolved steps are the ones the plan described, in the same order.
    /// </summary>
    /// <remarks>
    /// Compared on labels, because a label carries both the position and the kind (`17`
    /// §3.5) and one rule in the Package Definition layer produces both lists' labels. That
    /// is what makes this a check rather than a second opinion: two lists built by two
    /// rules would drift, and the drift would show up as an operation refusing itself for
    /// no reason a user could act on.
    /// </remarks>
    private static bool Describes(StepPlan plan, IReadOnlyList<ResolvedStep> steps)
    {
        if (plan.Steps.Count != steps.Count)
        {
            return false;
        }

        for (var index = 0; index < steps.Count; index++)
        {
            if (!string.Equals(plan.Steps[index].Label, steps[index].Label, StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    private async Task<ApprovalDecision> RequestApprovalAsync(
        PackageOperationRequest request,
        IReadOnlyList<ApprovalEffect> modifying,
        IReadOnlyList<ApprovalEffect>? additionalEffects,
        CancellationToken cancellationToken)
    {
        return await _approval.RequestAsync(Describe(request, modifying, additionalEffects), cancellationToken).ConfigureAwait(false);
    }

    private static ApprovalRequest Describe(
        PackageOperationRequest request, IReadOnlyList<ApprovalEffect> modifying, IReadOnlyList<ApprovalEffect>? additionalEffects) => new()
        {
            OperationCode = "Package" + Capitalize(request.ApprovedAs ?? request.Operation),
            Component = request.PackageId.Value,
            Effects = [.. modifying, .. additionalEffects ?? []],
        };

    /// <summary>What <see cref="ExecuteAsync"/> asks for the same operation, before it is run.</summary>
    internal static ApprovalRequest Describe(PackageOperationRequest request, IReadOnlyList<ApprovalEffect>? additionalEffects) =>
        Describe(request, ModifyingEffects(request), additionalEffects);

    /// <summary>
    /// Stops at <paramref name="failedIndex"/> and reports both sides of the boundary.
    /// </summary>
    /// <remarks>
    /// Reporting the incomplete steps is the part that is easy to omit and the part
    /// Rule 13 is about: a caller that knows only "it failed" cannot tell the user what
    /// state their environment is now in.
    /// </remarks>
    private static OperationResult Stop(
        PackageOperationRequest request,
        IReadOnlyList<ResolvedStep> steps,
        List<string> completed,
        int failedIndex,
        OperationStatus status,
        string component,
        IReadOnlyList<Problem>? problems,
        bool interrupted = false)
    {
        var incomplete = steps
            .Skip(failedIndex)
            .Select(step => step.Label)
            .ToArray();

        if (completed.Count == 0 && !interrupted)
        {
            // Nothing ran, so nothing was left behind. This is a clean failure and saying
            // "partial" would send the user looking for changes that do not exist.
            return status == OperationStatus.Cancelled
                ? OperationResult.Cancelled()
                : OperationResult.Failure([.. problems ?? []]);
        }

        var reported = problems is { Count: > 0 }
            ? problems
            : [Problem.Error(ProblemCodes.OperationStoppedPartway, component, request.Operation)];

        return OperationResult.Partial(completed, incomplete, [.. reported]);
    }

    /// <summary>Ensures a refusal always reports at least one condition.</summary>
    /// <remarks>
    /// A refusal with an empty problem list is a refusal the user cannot act on, and the
    /// capture contract is not obliged to explain itself in terms this pipeline uses.
    /// </remarks>
    private static IReadOnlyList<Problem> Explain(IReadOnlyList<Problem> problems, string component) =>
        problems.Count > 0
            ? problems
            : [Problem.Error(ProblemCodes.RestorePointCaptureFailed, component)];

    private static ApprovalEffectKind EffectOf(string stepKind) => stepKind switch
    {
        "ensureDirectory" or "extractArchive" or "runInstaller" or "placeArtifact" =>
            ApprovalEffectKind.Create,
        "renderTemplate" => ApprovalEffectKind.Overwrite,
        // Unreachable while a defineService step records a definition and changes nothing, so
        // it never appears among the modifying effects. Mapped anyway, and mapped to what a
        // declared service now leads to (CR-3): the day the step's own effect changes, the
        // wrong answer here would be a registration described to the user as a start.
        "defineService" => ApprovalEffectKind.RegisterService,
        "remove" => ApprovalEffectKind.Delete,
        _ => ApprovalEffectKind.ChangeConfiguration,
    };

    private static string Capitalize(string value) =>
        value.Length == 0 ? value : char.ToUpperInvariant(value[0]) + value[1..];
}
