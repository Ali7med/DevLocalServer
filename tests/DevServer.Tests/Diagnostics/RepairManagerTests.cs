using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.HealthManager;
using DevServer.Core.Modules.RepairManager;
using DevServer.Core.Modules.RepairManager.Workflow;
using DevServer.Core.Results;
using DevServer.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DevServer.Tests.Diagnostics;

/// <summary>
/// The Repair Manager, `07` and `14` §13.4 (T-503).
/// </summary>
/// <remarks>
/// <para>
/// One section per property, because the five steps `07` requires are one contract rather
/// than five features. A repair delivered without any one of them is the dangerous
/// version: without approval it modifies the environment on its own authority; without a
/// capture it has no way back; without verification it tells the user to stop investigating
/// a problem that is still there; without the restore a failure leaves the machine in a
/// state nobody chose.
/// </para>
/// <para>
/// Every one of the five is invisible from the outside of a repair that happens to work,
/// which is why each is asserted through what the collaborators were asked to do rather
/// than through the outcome alone. A module that skipped the capture and the verification
/// entirely would return exactly the same successful <see cref="RepairOutcome"/>.
/// </para>
/// </remarks>
public sealed class RepairManagerTests
{
    private static IRepairOperations Build(
        FakeHealthMonitor? health = null,
        FakePackageOperations? packages = null,
        FakeApprovalService? approval = null,
        FakeRestorePointService? points = null,
        FakeInstalledPackageStore? installed = null,
        FakePackageConfigurationStore? configuration = null,
        FakeDiagnosticsHistory? history = null,
        FakeServiceOperations? services = null) =>
        new RepairManagerModule(
            health ?? new FakeHealthMonitor(),
            packages ?? new FakePackageOperations(),
            approval ?? FakeApprovalService.Approving(),
            points ?? new FakeRestorePointService(),
            installed ?? new FakeInstalledPackageStore().With("alpha", "1.0.0"),
            configuration ?? new FakePackageConfigurationStore(),
            history ?? new FakeDiagnosticsHistory(),
            services ?? new FakeServiceOperations(),
            new TestClock(),
            NullLogger<RepairManagerModule>.Instance);

    /// <summary>The finding a repair acts on: recorded files gone, repairable.</summary>
    private static DiagnosticFinding Finding(
        RepairAction action = RepairAction.RepairInstallation,
        string target = "alpha",
        string? version = "1.0.0") => new()
        {
            Category = action == RepairAction.ResetPackageConfiguration
                ? DiagnosticCategory.InvalidConfiguration
                : DiagnosticCategory.MissingPackage,
            Code = action == RepairAction.ResetPackageConfiguration
                ? ProblemCodes.DiagnosticConfigurationUnreadable
                : ProblemCodes.DiagnosticInstallationFilesMissing,
            Severity = ProblemSeverity.Error,
            Component = "alpha",
            Repair = new RecommendedRepair { Action = action, Target = target, Version = version },
        };

    /// <summary>A finding `07` offers nothing for — a port somebody else is holding.</summary>
    private static DiagnosticFinding UnrepairableFinding() => new()
    {
        Category = DiagnosticCategory.PortConflict,
        Code = ProblemCodes.DiagnosticPortInUse,
        Severity = ProblemSeverity.Warning,
        Component = "3306",
    };

    private static ResolvedStep Step(string label) => new()
    {
        Kind = "invoke",
        Label = label,
        Parameters = new Dictionary<string, string>(),
        ModifiesEnvironment = true,
    };

    private static RepairCommand Command(DiagnosticFinding? finding = null) => new()
    {
        Finding = finding ?? Finding(),
        Steps = [Step("re-extract")],
        ConfigurationDefaults = new Dictionary<string, string> { ["port"] = "3306" },
        DeclarationRevision = "2",
        ConfigurationFiles = ["php.ini"],
    };

    [Fact]
    public async Task A_repair_that_is_stopped_and_fails_is_still_put_back_and_recorded()
    {
        using var stop = new CancellationTokenSource();
        var packages = new FakePackageOperations { Fails = Problem.Error(ProblemCodes.OperationStoppedPartway), OnRepair = stop.Cancel };
        var points = new FakeRestorePointService();
        var history = new FakeDiagnosticsHistory();

        var outcome = await Build(packages: packages, points: points, history: history).RepairAsync(Command(), stop.Token);

        Assert.True(outcome.RolledBack);
        Assert.Single(points.RestoreAttempts);
        Assert.Single(history.Runs);
    }

    // ---- the server the repair had to stop ----

    private static readonly InstallationRecord Alpha = new FakeInstalledPackageStore().With("alpha", "1.0.0").GetAllAsync().Result[0];

    /// <summary>A repair stops the server through the registry, which this stands for.</summary>
    private static (FakeServiceOperations Services, FakePackageOperations Packages) Server(ServiceRunState state, Problem? refusal = null)
    {
        var services = new FakeServiceOperations { Startable = true, StartRefusal = refusal }.Declaring(Alpha, state);
        return (services, new FakePackageOperations { OnRepair = () => services.Declaring(Alpha, ServiceRunState.Stopped) });
    }

    [Theory]
    [InlineData(ServiceRunState.Running, 1)]
    [InlineData(ServiceRunState.Stopped, 0)]
    public async Task A_server_that_ran_before_a_repair_runs_after_it_and_no_other_does(ServiceRunState before, int starts)
    {
        var (services, packages) = Server(before);
        var configuration = new FakePackageConfigurationStore().With(
            new PackageConfiguration
            {
                PackageId = Alpha.PackageId, Version = "1.0.0", DeclarationRevision = "1",
                Values = new Dictionary<string, string> { ["port"] = "3306" },
            },
            Alpha.InstallRoot);

        var outcome = await Build(packages: packages, configuration: configuration, services: services).RepairAsync(Command());

        Assert.True(outcome.Verified);
        Assert.Equal(starts, services.Starts.Count);
        Assert.Equal(starts > 0, outcome.Restarted is { IsRunning: true });
        Assert.All(services.Starts, start => Assert.Equal("3306", start.Subject.ConfigurationValues["port"]));
    }

    [Fact]
    public async Task A_server_that_does_not_start_again_after_a_repair_is_reported()
    {
        var (services, packages) = Server(ServiceRunState.Running, Problem.Error(ProblemCodes.ServiceStartFailed));

        var outcome = await Build(packages: packages, services: services).RepairAsync(Command());

        Assert.True(outcome.Verified);
        Assert.False(outcome.Restarted!.IsRunning);
    }

    [Fact]
    public async Task A_repair_that_fails_leaves_starting_the_server_to_the_package_manager()
    {
        var (services, _) = Server(ServiceRunState.Running);

        var outcome = await Build(packages: new FakePackageOperations { Fails = Problem.Error(ProblemCodes.StepExtractFailed) }, services: services).RepairAsync(Command());

        Assert.False(outcome.Result.IsSuccess);
        Assert.Empty(services.Starts);
    }

    [Fact]
    public async Task A_repair_that_failed_half_way_is_not_called_put_back_as_it_was()
    {
        var packages = new FakePackageOperations { Fails = Problem.Error(ProblemCodes.StepExtractFailed), FailsHalfWay = true };

        var outcome = await Build(packages: packages).RepairAsync(Command());

        Assert.True(outcome.Result.IsPartial);
        Assert.Equal(ProblemCodes.StepExtractFailed, outcome.Result.Problems[0].Code);
        Assert.DoesNotContain(outcome.Result.Problems, problem => problem.Code == ProblemCodes.RepairRolledBack);
    }

    // ---------------------------------------------------------------------------------
    // Property 1 — approval, before anything is touched.
    // ---------------------------------------------------------------------------------

    [Fact]
    public async Task A_repair_asks_for_approval_and_a_refusal_stops_it_before_anything_changes()
    {
        var approval = FakeApprovalService.Refusing();
        var packages = new FakePackageOperations();
        var points = new FakeRestorePointService();
        var configuration = new FakePackageConfigurationStore();
        var health = new FakeHealthMonitor();

        var outcome = await Build(
                health: health,
                packages: packages,
                approval: approval,
                points: points,
                configuration: configuration)
            .RepairAsync(Command());

        // `07` Repair Approval: an operation that modifies the development environment
        // requires explicit approval. The assertion that matters is not that the outcome
        // says no — it is that every collaborator capable of changing the machine was left
        // untouched. A module that asked, ignored the answer and repaired anyway would
        // still be able to report Approved = false.
        Assert.Equal(1, approval.RequestCount);
        Assert.False(outcome.Approved);
        Assert.Contains(outcome.Result.Problems, p => p.Code == ProblemCodes.RepairNotApproved);

        Assert.Empty(packages.Repairs);
        Assert.Empty(configuration.Writes);
        Assert.Empty(points.CaptureRequests);
        Assert.Empty(health.Runs);
        Assert.Null(outcome.RestorePoint);
        Assert.False(outcome.Verified);
    }

    [Fact]
    public async Task The_approval_for_a_configuration_reset_names_what_it_discards()
    {
        var approval = FakeApprovalService.Approving();

        await Build(approval: approval)
            .RepairAsync(Command(Finding(RepairAction.ResetPackageConfiguration)));

        // The one repair in this wave that destroys work the developer did. An approval
        // that named only "configuration will change" would describe an edit, and the user
        // would agree to something other than what happens: their values are replaced by
        // the declared defaults and are not recoverable from the file afterwards.
        Assert.Contains(approval.LastRequest!.Effects, e =>
            e.Kind == ApprovalEffectKind.DiscardConfiguration);
    }

    [Fact]
    public async Task A_finding_with_no_repair_action_is_reported_unsupported_and_asks_nobody()
    {
        var approval = FakeApprovalService.Approving();
        var points = new FakeRestorePointService();

        var outcome = await Build(approval: approval, points: points)
            .RepairAsync(Command(UnrepairableFinding()));

        // `07` says the application *may* provide a repair, not that every finding has one.
        // Asking for approval here would offer the user a decision this build cannot carry
        // out, and an approved repair that then does nothing is worse than no offer at all.
        Assert.Equal(0, approval.RequestCount);
        Assert.False(outcome.Approved);
        Assert.Contains(outcome.Result.Problems, p => p.Code == ProblemCodes.RepairNotSupported);
        Assert.Empty(points.CaptureRequests);
    }

    [Fact]
    public async Task A_finding_naming_an_installation_that_is_gone_is_not_repaired()
    {
        var approval = FakeApprovalService.Approving();
        var packages = new FakePackageOperations();

        // Removed since the run that raised the finding. Repairing anyway would act on a
        // machine that no longer matches the report the user is looking at — and the record
        // is what the restore point would have been captured from.
        var outcome = await Build(
                packages: packages,
                approval: approval,
                installed: new FakeInstalledPackageStore())
            .RepairAsync(Command());

        Assert.Contains(outcome.Result.Problems, p => p.Code == ProblemCodes.RepairNotSupported);
        Assert.Equal(0, approval.RequestCount);
        Assert.Empty(packages.Repairs);
    }

    // ---------------------------------------------------------------------------------
    // Property 2 — a restore point, captured before the first change.
    // ---------------------------------------------------------------------------------

    [Fact]
    public async Task A_restore_point_is_captured_before_the_repair_changes_anything()
    {
        var points = new FakeRestorePointService();

        var outcome = await Build(points: points).RepairAsync(Command());

        var request = Assert.Single(points.CaptureRequests);

        // CR-23: the point holds the installation record and the rendered configuration,
        // which is what a repair overwrites. Captured under the Repair operation so a
        // point offered back to the user can say which operation it protects.
        Assert.Equal(ProtectedOperation.Repair, request.Operation);
        Assert.Equal("1.0.0", request.InstallationRecord.Version);
        Assert.Equal(new[] { "php.ini" }, request.ConfigurationFiles);
        Assert.NotNull(outcome.RestorePoint);
    }

    [Fact]
    public async Task A_repair_whose_restore_point_cannot_be_captured_does_not_run()
    {
        var packages = new FakePackageOperations();
        var configuration = new FakePackageConfigurationStore();
        var health = new FakeHealthMonitor();

        var outcome = await Build(
                health: health,
                packages: packages,
                points: new FakeRestorePointService { FailCapture = true },
                configuration: configuration)
            .RepairAsync(Command());

        // The sharp end of property 2. Running without a point means the failure path has
        // nothing to put back, which is the exact situation the capture exists to prevent
        // (CR-23) — so an approved repair is refused rather than attempted unprotected.
        Assert.True(outcome.Approved);
        Assert.False(outcome.Verified);
        Assert.Null(outcome.RestorePoint);
        Assert.Contains(outcome.Result.Problems, p => p.Code == ProblemCodes.RestorePointCaptureFailed);

        Assert.Empty(packages.Repairs);
        Assert.Empty(configuration.Writes);
        Assert.Empty(health.Runs);
    }

    // ---------------------------------------------------------------------------------
    // Property 3 — the repair runs.
    // ---------------------------------------------------------------------------------

    [Fact]
    public async Task An_approved_repair_runs_the_declared_steps_through_the_package_manager()
    {
        var packages = new FakePackageOperations();

        var outcome = await Build(packages: packages).RepairAsync(Command());

        var request = Assert.Single(packages.Repairs);

        // Through the Package Manager's own repair rather than by executing steps here, so
        // the operation passes the one pipeline every state-modifying operation passes and
        // is recorded like any other. A Repair Manager that ran the steps itself would have
        // a second, unrecorded route into the environment.
        Assert.Equal(new[] { "re-extract" }, request.Steps.Select(s => s.Label));
        Assert.Equal("1.0.0", request.InstallationRecord.Version);
        Assert.True(outcome.Result.IsSuccess);
    }

    [Fact]
    public async Task A_configuration_reset_writes_the_defaults_at_the_revision_they_came_from()
    {
        var configuration = new FakePackageConfigurationStore();

        await Build(configuration: configuration)
            .RepairAsync(Command(Finding(RepairAction.ResetPackageConfiguration)));

        var written = Assert.Single(configuration.Writes);

        Assert.Equal("3306", written.Values["port"]);

        // The revision the defaults came from, not the one the installation was recorded
        // at. Writing the older revision would leave the file claiming to have been seeded
        // by a declaration it was not, and the next diagnostic run would report a
        // revision-drift problem this repair had just created.
        Assert.Equal("2", written.DeclarationRevision);
    }

    [Fact]
    public async Task A_finding_that_named_a_version_is_repaired_at_that_version_and_no_other()
    {
        var packages = new FakePackageOperations();

        var installed = new FakeInstalledPackageStore()
            .With("alpha", "1.0.0")
            .With("alpha", "2.0.0");

        await Build(packages: packages, installed: installed)
            .RepairAsync(Command(Finding(version: "2.0.0")));

        // `03` requires versions to stay isolated. Falling back to "any installed version"
        // would repair a copy the user never saw reported, while the damaged one stays
        // damaged and the report says it was fixed.
        Assert.Equal("2.0.0", Assert.Single(packages.Repairs).InstallationRecord.Version);
    }

    // ---------------------------------------------------------------------------------
    // Property 4 — verification re-runs the rule, never the repair's own report.
    // ---------------------------------------------------------------------------------

    [Fact]
    public async Task Verification_re_runs_the_rule_that_raised_the_finding()
    {
        var health = new FakeHealthMonitor();
        var packages = new FakePackageOperations();

        var outcome = await Build(health: health, packages: packages).RepairAsync(Command());

        // `14` §13.4 rule 2. Exactly one run, of exactly the category that produced the
        // finding — not the whole set, which would grade the repair on categories it never
        // touched, and not zero runs, which is what "the repair said it worked" looks like
        // from the outside. A repair that reports its own success proves nothing.
        DiagnosticCategory? verified = Assert.Single(health.Runs);

        Assert.Equal(DiagnosticCategory.MissingPackage, verified);
        Assert.True(outcome.Verified);
        Assert.NotNull(outcome.Verification);
    }

    [Fact]
    public async Task A_repair_that_reported_success_but_left_the_finding_present_is_not_verified()
    {
        var finding = Finding();

        // The Package Manager says the steps ran. The rule says the problem is still there.
        // `14` §13.4 rule 3: the rule wins, and the outcome is reported as unresolved
        // rather than as success — the failure `07` exists to prevent is a user who is told
        // it is fixed, stops investigating, and meets it again later.
        var health = new FakeHealthMonitor { Findings = [finding] };
        var packages = new FakePackageOperations();

        var outcome = await Build(health: health, packages: packages)
            .RepairAsync(Command(finding));

        Assert.Single(packages.Repairs);
        Assert.False(outcome.Verified);
        Assert.False(outcome.Result.IsSuccess);
        Assert.Contains(outcome.Result.Problems, p => p.Code == ProblemCodes.RepairDidNotResolve);
    }

    [Fact]
    public async Task A_repair_that_ran_and_did_not_resolve_the_finding_is_not_rolled_back()
    {
        var finding = Finding();
        var health = new FakeHealthMonitor { Findings = [finding] };
        var points = new FakeRestorePointService();

        var outcome = await Build(health: health, points: points).RepairAsync(Command(finding));

        // Two different failures, reported differently because the user's next action
        // differs. The steps did what the declaration says they do; undoing them would
        // discard that work while the user still has the same problem.
        Assert.False(outcome.RolledBack);
        Assert.Empty(points.RestoreAttempts);
        Assert.Single(points.Released);
    }

    [Fact]
    public async Task A_finding_whose_detail_changed_between_runs_is_still_the_same_finding()
    {
        var finding = Finding();

        // Matched on code and component, not on the whole record. The detail text
        // legitimately changes between runs — a different count of missing files — and a
        // verification that compared everything would call a persisting problem resolved
        // the moment its description moved.
        var health = new FakeHealthMonitor
        {
            Findings = [finding with { Detail = "1 recorded path is absent" }],
        };

        var outcome = await Build(health: health).RepairAsync(Command(finding));

        Assert.False(outcome.Verified);
    }

    [Fact]
    public async Task The_verification_run_is_recorded_in_the_diagnostics_history()
    {
        var finding = Finding();
        var health = new FakeHealthMonitor { Findings = [finding] };
        var history = new FakeDiagnosticsHistory();

        await Build(health: health, history: history).RepairAsync(Command(finding));

        // `14` §13.4 rule 4: the verification outcome is recorded. It is what makes the
        // state after a repair reviewable a month later, and the run a developer compares
        // against the one taken before it (T-502).
        var recorded = Assert.Single(history.Runs);

        Assert.Equal(finding.Code, Assert.Single(recorded.Findings).Code);
    }

    [Fact]
    public async Task A_history_write_that_failed_does_not_turn_a_working_repair_into_a_failed_one()
    {
        var history = new FakeDiagnosticsHistory { FailWrites = true };

        var outcome = await Build(history: history).RepairAsync(Command());

        // The repair has already happened and the user is looking at its result. Reporting
        // a lost history row as a failed repair would say the wrong thing about the
        // machine, and the wrong thing is the one that gets acted on.
        Assert.True(outcome.Result.IsSuccess);
        Assert.True(outcome.Verified);
        Assert.Empty(history.Runs);
    }

    // ---------------------------------------------------------------------------------
    // Property 5 — a failed repair puts back what it captured.
    // ---------------------------------------------------------------------------------

    [Fact]
    public async Task A_failed_repair_restores_the_point_it_captured()
    {
        var points = new FakeRestorePointService();

        var packages = new FakePackageOperations
        {
            Fails = Problem.Error(ProblemCodes.RepairNotSupported, "alpha"),
        };

        var outcome = await Build(packages: packages, points: points).RepairAsync(Command());

        // Rule 13: a failure must not leave the machine in a state nobody chose. The point
        // that was captured before the first change is exactly what puts it back, and this
        // is the only path on which it is used — so a capture nothing ever restores from
        // would look identical in every other test.
        Assert.True(outcome.RolledBack);
        Assert.Equal(outcome.RestorePoint, Assert.Single(points.RestoreAttempts));
        Assert.False(outcome.Verified);
        Assert.Contains(outcome.Result.Problems, p => p.Code == ProblemCodes.RepairRolledBack);

        // The problem that caused the rollback is kept alongside the rollback itself. A
        // report that said only "rolled back" would leave the user without the one fact
        // that explains why, which is what they need in order to decide differently.
        Assert.Contains(outcome.Result.Problems, p => p.Code == ProblemCodes.RepairNotSupported);
    }

    [Fact]
    public async Task A_failed_repair_whose_restore_also_failed_is_reported_as_critical()
    {
        var points = new FakeRestorePointService { FailRestore = true };

        var packages = new FakePackageOperations
        {
            Fails = Problem.Error(ProblemCodes.RepairNotSupported, "alpha"),
        };

        var outcome = await Build(packages: packages, points: points).RepairAsync(Command());

        // The worst outcome the chain can produce, and it is said plainly rather than
        // folded into a generic failure: the environment is now in a state neither the
        // developer nor this application chose. Reporting it as an ordinary failure would
        // leave the user believing the machine is as it was.
        Assert.False(outcome.RolledBack);
        Assert.Single(points.RestoreAttempts);
        Assert.Contains(outcome.Result.Problems, p =>
            p.Code == ProblemCodes.RepairRollbackFailed && p.Severity == ProblemSeverity.Critical);
    }

    [Fact]
    public async Task A_repair_that_worked_releases_the_point_it_no_longer_needs()
    {
        var points = new FakeRestorePointService();

        var outcome = await Build(points: points).RepairAsync(Command());

        // A point kept after a repair that worked protects nothing and costs disk. Released
        // rather than left, and the released identifier is the one reported — so a caller
        // can tell a point that was taken and released from one that was never taken.
        Assert.True(outcome.Verified);
        Assert.Equal(outcome.RestorePoint, Assert.Single(points.Released));
        Assert.Empty(points.RestoreAttempts);
    }
}
