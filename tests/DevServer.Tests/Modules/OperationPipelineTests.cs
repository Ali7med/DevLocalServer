using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.PackageManager;
using DevServer.Core.Modules.PackageManager.Workflow;
using DevServer.Core.Modules.VersionManager.Workflow;
using DevServer.Core.Results;
using DevServer.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DevServer.Tests.Modules;

/// <summary>
/// Verifies the Rule 6 pipeline, and in particular the behaviour that is hardest to
/// arrange against a real machine and therefore most often untested: what happens when
/// step four of six fails, and what happens when the user says no.
/// </summary>
public sealed class OperationPipelineTests
{
    private static PackageId Package()
    {
        Assert.True(PackageId.TryCreate("sample", out var id));
        return id.Value;
    }

    private static ResolvedStep Step(string label, bool modifies = true) => new()
    {
        Kind = "ensureDirectory",
        Label = label,
        Parameters = new Dictionary<string, string> { ["target"] = $"C:/root/{label}" },
        ModifiesEnvironment = modifies,
    };

    private static PackageOperationRequest Request(params ResolvedStep[] steps) => new()
    {
        PackageId = Package(),
        Operation = "install",
        Version = "1.0.0",
        Steps = steps,
    };

    /// <summary>
    /// Builds the module through its published contract rather than reaching for the
    /// pipeline directly.
    /// </summary>
    /// <remarks>
    /// The pipeline is internal to the module, which is §6.14 rule 5a working as intended:
    /// when these tests first tried to construct it they did not compile, and the fix was
    /// to test through the contract other code must use rather than to open the type up
    /// with InternalsVisibleTo. A test that reaches past a boundary is a test that stops
    /// protecting it.
    /// </remarks>
    private static IPackageOperations Build(
        FakeStepExecutor executor,
        FakeApprovalService approval,
        FakeRestorePointService? restorePoints = null,
        FakeOperationHistory? history = null,
        FakeInstallationRemover? remover = null,
        FakeInstallationVerifier? verifier = null,
        FakeInstalledPackageStore? store = null) =>
        new PackageManagerModule(
            executor,
            approval,
            new FakeEnvironmentProbe(),
            restorePoints ?? new FakeRestorePointService(),
            history ?? new FakeOperationHistory(),
            remover ?? new FakeInstallationRemover(),
            verifier ?? new FakeInstallationVerifier(),
            new FakeRepositoryOperations(),
            new FakeStepPlanResolver(),
            new FakePackageConfigurationStore(),
            store ??= new FakeInstalledPackageStore(),
            new VersionManagerModule(store, new FakeDeclaredRequirementSource(), new FakeUserPathRegistry()),
            new FakeUserPathRegistry(),
            new FakeDeclaredServiceSource(),
            new FakeDeclaredDependencySource(),
            new FakeServiceRegistry(),
            new TestClock(),
            NullLogger<PackageManagerModule>.Instance);

    [Fact]
    public async Task A_refused_approval_leaves_the_environment_untouched()
    {
        // The case C23 exists for, and the one that becomes untestable the moment a
        // ViewModel opens the dialog instead of the workflow requesting it.
        var executor = new FakeStepExecutor();
        var pipeline = Build(executor, FakeApprovalService.Refusing());

        var result = await pipeline.ExecuteAsync(Request(Step("one"), Step("two")));

        Assert.True(result.IsCancelled);
        Assert.Empty(executor.Executed);
    }

    [Fact]
    public async Task Approval_is_requested_before_any_step_runs()
    {
        var executor = new FakeStepExecutor();
        var approval = FakeApprovalService.Approving();

        await Build(executor, approval).ExecuteAsync(Request(Step("one")));

        Assert.Equal(1, approval.RequestCount);
        Assert.Equal(0, approval.StepsExecutedWhenAsked);
    }

    [Fact]
    public async Task The_approval_request_enumerates_every_modifying_step()
    {
        // `07` restricts a repair to the components related to the issue. A user can
        // check that against a list and cannot check it against a summary.
        var approval = FakeApprovalService.Approving();

        await Build(new FakeStepExecutor(), approval)
            .ExecuteAsync(Request(Step("one"), Step("two"), Step("read", modifies: false)));

        Assert.Equal(2, approval.LastRequest!.Effects.Count);
        Assert.All(approval.LastRequest.Effects, e => Assert.Equal(Package(), e.PackageId));
    }

    [Fact]
    public async Task A_read_only_operation_needs_no_approval()
    {
        // Approval is for changing things. Prompting to read would train the user to
        // dismiss the prompt that matters.
        var approval = FakeApprovalService.Refusing();
        var executor = new FakeStepExecutor();

        var result = await Build(executor, approval)
            .ExecuteAsync(Request(Step("probe", modifies: false)));

        Assert.True(result.IsSuccess);
        Assert.Equal(0, approval.RequestCount);
        Assert.Single(executor.Executed);
    }

    [Fact]
    public async Task Steps_run_in_the_declared_order()
    {
        // Order is the whole point for a tool that must initialize itself before it will
        // start: the data directory exists, then the configuration names it, then the
        // tool runs.
        var executor = new FakeStepExecutor();

        await Build(executor, FakeApprovalService.Approving())
            .ExecuteAsync(Request(Step("one"), Step("two"), Step("three")));

        Assert.Equal(["one", "two", "three"], executor.Executed);
    }

    [Fact]
    public async Task A_failure_partway_stops_and_reports_both_sides_of_the_boundary()
    {
        // Rule 13 in one assertion. A caller that knows only "it failed" cannot tell the
        // user what state their environment is now in.
        var executor = new FakeStepExecutor { FailAt = "three" };

        var result = await Build(executor, FakeApprovalService.Approving())
            .ExecuteAsync(Request(Step("one"), Step("two"), Step("three"), Step("four")));

        Assert.True(result.IsPartial);
        Assert.Equal(["one", "two"], result.CompletedSteps);
        Assert.Equal(["three", "four"], result.IncompleteSteps);
    }

    [Fact]
    public async Task A_failure_on_the_first_step_is_a_clean_failure_not_a_partial_one()
    {
        // Nothing ran, so nothing was left behind. Reporting "partial" would send the
        // user looking for changes that do not exist.
        var executor = new FakeStepExecutor { FailAt = "one" };

        var result = await Build(executor, FakeApprovalService.Approving())
            .ExecuteAsync(Request(Step("one"), Step("two")));

        Assert.False(result.IsPartial);
        Assert.Equal(OperationStatus.Failed, result.Status);
        Assert.Empty(result.CompletedSteps);
    }

    [Fact]
    public async Task An_operation_with_no_steps_is_refused_rather_than_reported_as_success()
    {
        // An empty operation reporting success is indistinguishable from having done the
        // work, which is the worst of the available answers.
        var result = await Build(new FakeStepExecutor(), FakeApprovalService.Approving())
            .ExecuteAsync(Request());

        Assert.False(result.IsSuccess);
        Assert.Contains(result.Problems, p => p.Code == "OperationHasNoSteps");
    }

    // ---- restore points (CR-23) ----
    //
    // The blanket refusal that used to live here is gone, and these replaced it. It was
    // right while CR-23 was open and would be wrong now: the constraint was never "refuse
    // these three operations", it was "do not change existing state unprotected". These
    // tests assert the constraint rather than the stand-in.

    private static InstallationRecord Record() => new()
    {
        PackageId = Package(),
        Version = "1.0.0",
        InstallRoot = Path.Combine(Path.GetTempPath(), "sample", "1.0.0"),
        DeclarationRevision = "1",
        InstalledAt = DateTimeOffset.UnixEpoch,
        CreatedPaths = [],
    };

    private static PackageOperationRequest Protected(string operation, params ResolvedStep[] steps) =>
        Request(steps) with { Operation = operation, InstallationRecord = Record() };

    [Theory]
    [InlineData("repair")]
    [InlineData("remove")]
    public async Task A_protected_operation_captures_the_prior_state_before_it_runs(string operation)
    {
        var executor = new FakeStepExecutor();
        var points = new FakeRestorePointService();

        var result = await Build(executor, FakeApprovalService.Approving(), points)
            .ExecuteAsync(Protected(operation, Step("one")));

        Assert.True(result.IsSuccess);
        Assert.Single(points.CaptureRequests);
        Assert.Equal(["one"], executor.Executed);
    }

    [Fact]
    public async Task An_install_captures_nothing()
    {
        // CR-23's actual distinction. Install creates a root that did not exist, so its
        // undo is deleting that derived root; capturing the absence of a thing would be
        // ceremony, and paying for it on every install is how a safety mechanism becomes
        // the thing people turn off.
        var points = new FakeRestorePointService();

        await Build(new FakeStepExecutor(), FakeApprovalService.Approving(), points)
            .ExecuteAsync(Request(Step("one")));

        Assert.Empty(points.CaptureRequests);
    }

    [Fact]
    public async Task A_protected_operation_with_no_installation_record_is_refused()
    {
        // Nothing to capture from and nothing to restore to. C43 is a constraint, so the
        // operation does not run — this is the narrow refusal that replaced the blanket one.
        var executor = new FakeStepExecutor();

        var result = await Build(executor, FakeApprovalService.Approving())
            .ExecuteAsync(Request(Step("one")) with { Operation = "repair" });

        Assert.False(result.IsSuccess);
        Assert.Contains(result.Problems, p => p.Code == "OperationRecordMissing");
        Assert.Empty(executor.Executed);
    }

    [Fact]
    public async Task An_operation_whose_prior_state_cannot_be_captured_does_not_run()
    {
        var executor = new FakeStepExecutor();
        var points = new FakeRestorePointService { FailCapture = true };

        var result = await Build(executor, FakeApprovalService.Approving(), points)
            .ExecuteAsync(Protected("repair", Step("one")));

        Assert.False(result.IsSuccess);
        Assert.Empty(executor.Executed);
    }

    [Fact]
    public async Task A_failed_operation_puts_the_prior_state_back()
    {
        // The whole point of the mechanism. Without this the restore point is a backup
        // nobody restores — which is the state most backup systems are actually in.
        var executor = new FakeStepExecutor { FailAt = "two" };
        var points = new FakeRestorePointService();

        var result = await Build(executor, FakeApprovalService.Approving(), points)
            .ExecuteAsync(Protected("repair", Step("one"), Step("two")));

        Assert.False(result.IsSuccess);
        Assert.Single(points.RestoreAttempts);
    }

    [Fact]
    public async Task A_failed_restore_is_reported_as_critical_and_keeps_the_point()
    {
        // CR-23: fatal and reported, never logged and carried past. Releasing the point
        // here would remove the only means of trying again, at the exact moment the
        // Package is in a state neither the user nor the application chose.
        var executor = new FakeStepExecutor { FailAt = "one" };
        var points = new FakeRestorePointService { FailRestore = true };

        var result = await Build(executor, FakeApprovalService.Approving(), points)
            .ExecuteAsync(Protected("repair", Step("one")));

        Assert.Contains(
            result.Problems,
            p => p.Code == ProblemCodes.RestorePointRestoreFailed && p.Severity == ProblemSeverity.Critical);
        Assert.Empty(points.Released);
    }

    [Fact]
    public async Task A_successful_operation_releases_its_point()
    {
        // Otherwise five successful updates exhaust the per-package bound and the sixth
        // silently discards the point protecting the operation that is running.
        var points = new FakeRestorePointService();

        await Build(new FakeStepExecutor(), FakeApprovalService.Approving(), points)
            .ExecuteAsync(Protected("remove", Step("one")));

        Assert.Single(points.Released);
    }

    [Theory]
    [InlineData("install")]
    [InlineData("update")]
    public async Task Neither_install_nor_update_captures_anything(string operation)
    {
        // CR-23 as corrected. Both create a versioned root that did not exist and modify
        // nothing prior, so the undo for both is removing what they created. A point here
        // would protect the *previous* installation, which neither operation touches, while
        // leaving the root actually created covered by nothing — ceremony that looks like
        // safety, which is worse than none because it stops anyone asking.
        var points = new FakeRestorePointService();

        await Build(new FakeStepExecutor(), FakeApprovalService.Approving(), points)
            .ExecuteAsync(Protected(operation, Step("one")));

        Assert.Empty(points.CaptureRequests);
    }

    // ---- history (CR-12) ----

    [Theory]
    [InlineData(true, OperationOutcome.Succeeded)]
    [InlineData(false, OperationOutcome.Declined)]
    public async Task Every_attempt_is_recorded_exactly_once_with_its_outcome(
        bool approves,
        OperationOutcome expected)
    {
        // Declined is not Failed. An application that recorded the user's "no" as a failure
        // would fill the history with incidents that need investigating and bury the ones
        // that do.
        var history = new FakeOperationHistory();

        await Build(
            new FakeStepExecutor(),
            approves ? FakeApprovalService.Approving() : FakeApprovalService.Refusing(),
            history: history)
            .ExecuteAsync(Request(Step("one")));

        Assert.Single(history.Entries);
        Assert.Equal(expected, history.Entries[0].Outcome);
        Assert.Equal(1, history.Entries[0].StepsTotal);
    }

    [Fact]
    public async Task A_refusal_is_recorded_as_refused_rather_than_declined()
    {
        // The two look alike in a list and mean opposite things: one is the user changing
        // their mind, the other is the application stopping itself. Only the second is
        // worth investigating.
        var history = new FakeOperationHistory();

        await Build(new FakeStepExecutor(), FakeApprovalService.Approving(), history: history)
            .ExecuteAsync(Request(Step("one")) with { Operation = "repair" });

        Assert.Equal(OperationOutcome.Refused, history.Entries[0].Outcome);
    }

    [Fact]
    public async Task An_operation_that_could_not_be_recorded_is_not_reported_as_success()
    {
        // CR-12: the state changed and the record of it did not, after which the
        // application can no longer answer what it did to the machine. It is not rolled
        // back either — undoing working software to punish a bookkeeping failure would be
        // the larger harm.
        var history = new FakeOperationHistory { FailWrites = true };

        var result = await Build(new FakeStepExecutor(), FakeApprovalService.Approving(), history: history)
            .ExecuteAsync(Request(Step("one")));

        Assert.False(result.IsSuccess);
        Assert.True(result.IsPartial);
    }

    [Fact]
    public async Task Cancellation_partway_reports_what_had_already_been_done()
    {
        // Cancellation is not failure, but it still leaves a partial environment when
        // steps have run — and describing that as a clean stop would be a lie of the kind
        // Rule 13 exists to prevent.
        using var cancellation = new CancellationTokenSource();
        var executor = new FakeStepExecutor { OnExecuted = label => { if (label == "two") cancellation.Cancel(); } };

        var result = await Build(executor, FakeApprovalService.Approving())
            .ExecuteAsync(Request(Step("one"), Step("two"), Step("three")), cancellation.Token);

        Assert.True(result.IsPartial);
        Assert.Equal(["one", "two"], result.CompletedSteps);
        Assert.Contains("three", result.IncompleteSteps);
    }
}
