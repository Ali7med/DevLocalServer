using DevServer.Core.Abstractions;
using DevServer.Core.Capabilities;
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
/// Verifies removal (CR-14) and repair, both through the module's published contract.
/// </summary>
public sealed class RemovalAndRepairTests
{
    private static PackageId Id(string value)
    {
        Assert.True(PackageId.TryCreate(value, out var id));
        return id.Value;
    }

    private static InstallationRecord Record(string? dataDirectory = null) => new()
    {
        PackageId = Id("sample"),
        Version = "1.0.0",
        InstallRoot = Path.Combine(Path.GetTempPath(), "sample", "1.0.0"),
        DataDirectory = dataDirectory,
        DeclarationRevision = "1",
        InstalledAt = DateTimeOffset.UnixEpoch,
        CreatedPaths = [Path.Combine(Path.GetTempPath(), "sample", "1.0.0", "tool.exe")],
    };

    private static ResolvedStep Step(string label) => new()
    {
        Kind = "invoke",
        Label = label,
        Parameters = new Dictionary<string, string>(),
        ModifiesEnvironment = true,
    };

    private static IPackageOperations Build(
        FakeInstallationRemover? remover = null,
        FakeInstallationVerifier? verifier = null,
        FakeRestorePointService? points = null,
        FakeOperationHistory? history = null,
        FakeInstalledPackageStore? store = null,
        FakeApprovalService? approval = null,
        FakeStepExecutor? executor = null,
        FakeRepositoryOperations? artifacts = null,
        FakeStepPlanResolver? resolver = null,
        FakePackageConfigurationStore? configuration = null,
        IPackageActivity? activity = null) =>
        new PackageManagerModule(
            executor ?? new FakeStepExecutor(),
            approval ?? FakeApprovalService.Approving(),
            new FakeEnvironmentProbe(),
            points ?? new FakeRestorePointService(),
            history ?? new FakeOperationHistory(),
            remover ?? new FakeInstallationRemover(),
            verifier ?? new FakeInstallationVerifier(),
            artifacts ?? new FakeRepositoryOperations(),
            resolver ?? new FakeStepPlanResolver(),
            configuration ?? new FakePackageConfigurationStore(),
            store ??= new FakeInstalledPackageStore(),
            new VersionManagerModule(store, new FakeDeclaredRequirementSource(), new FakeUserPathRegistry()),
            new FakeUserPathRegistry(),
            new FakeDeclaredServiceSource(),
            new FakeDeclaredDependencySource(),
            new FakeServiceRegistry(),
            new TestClock(),
            NullLogger<PackageManagerModule>.Instance,
            activity);

    // ---- removal (T-214) ----

    [Fact]
    public async Task Who_asks_is_told_what_is_being_done_and_can_stop_it()
    {
        // CR-87: the page that began it may be gone.
        var activity = new PackageActivity();
        var seen = new List<PackageWork>();
        activity.Changed += (_, _) =>
        {
            seen.AddRange(activity.Current);
            activity.Stop(Record().PackageId);
        };
        var remover = new FakeInstallationRemover();

        var report = await Build(remover, activity: activity).RemoveAsync(new RemovalRequest { InstallationRecord = Record(), Steps = [Step("uninstaller")] });

        Assert.Equal([new PackageWork(Record().PackageId, PackageWorkKind.Remove)], seen);
        Assert.Empty(activity.Current);
        Assert.True(report.Result.IsCancelled);
        Assert.Empty(remover.Deleted);
    }

    [Fact]
    public async Task A_removal_with_no_declared_steps_still_removes()
    {
        // The case that would have been broken by the pipeline's "an operation with no
        // steps does nothing" rule. Neither PHP nor MariaDB declares a remove operation —
        // the deletion is derived from the installation record — so treating an empty step
        // list as nothing to do would refuse to remove every Package that ships as an
        // archive, which is most of them.
        var remover = new FakeInstallationRemover();

        var report = await Build(remover).RemoveAsync(new RemovalRequest
        {
            InstallationRecord = Record(),
        });

        Assert.True(report.Result.IsSuccess);
        Assert.True(report.IsComplete);
        Assert.Single(remover.Deleted);
    }

    [Fact]
    public async Task Declared_removal_steps_run_before_the_deletion()
    {
        // A vendor uninstaller has to run while its files are still present. The reverse
        // order leaves an uninstaller pointed at a directory that no longer exists — and it
        // would work in testing, where the uninstaller is a stub that never reads anything.
        var executor = new FakeStepExecutor();
        var remover = new FakeInstallationRemover();

        await Build(remover, executor: executor).RemoveAsync(new RemovalRequest
        {
            InstallationRecord = Record(),
            Steps = [Step("uninstaller")],
        });

        Assert.Equal(["uninstaller"], executor.Executed);
        Assert.Single(remover.Deleted);
    }

    [Fact]
    public async Task A_removal_that_retained_something_does_not_report_completion()
    {
        // CR-14 rule 3. The user who removed a database server and finds its data
        // directory still on disk needs to be told this was a decision — otherwise they
        // delete it by hand without knowing what it was.
        var remover = new FakeInstallationRemover
        {
            Retained = [new RetainedPath { Path = "data", Reason = RetentionReason.DataDirectory }],
        };

        var report = await Build(remover).RemoveAsync(new RemovalRequest
        {
            InstallationRecord = Record(dataDirectory: Path.Combine(Path.GetTempPath(), "data")),
        });

        Assert.False(report.IsComplete);
        Assert.Contains(report.Retained, r => r.Reason == RetentionReason.DataDirectory);
    }

    [Fact]
    public async Task A_failed_deletion_leaves_the_installation_record_in_place()
    {
        // Forgetting the record first would strand the files: unreachable by removal,
        // unreachable by repair, and invisible until the user finds the directory by hand.
        var store = new FakeInstalledPackageStore().With("sample", "1.0.0");
        var remover = new FakeInstallationRemover
        {
            Fails = Problem.Error("RemovalPathNotDeleted", "sample"),
        };

        var report = await Build(remover, store: store).RemoveAsync(new RemovalRequest
        {
            InstallationRecord = Record(),
        });

        Assert.False(report.Result.IsSuccess);

        var remaining = await new VersionManagerModule(store, new FakeDeclaredRequirementSource(), new FakeUserPathRegistry()).InstalledAsync(Id("sample"));
        Assert.Single(remaining);
    }

    [Fact]
    public async Task A_successful_removal_forgets_the_version_it_removed()
    {
        var store = new FakeInstalledPackageStore().With("sample", "1.0.0").With("sample", "2.0.0");

        await Build(store: store).RemoveAsync(new RemovalRequest
        {
            InstallationRecord = Record(),
        });

        // The other version is untouched: `03` requires removing one not to disturb
        // another, and this is that requirement at the record level.
        var remaining = await new VersionManagerModule(store, new FakeDeclaredRequirementSource(), new FakeUserPathRegistry()).InstalledAsync(Id("sample"));
        Assert.Equal(["2.0.0"], remaining.Select(r => r.Version));
    }

    [Fact]
    public async Task Dependants_are_named_in_the_approval_and_do_not_block_the_removal()
    {
        // CR-14 rule 5. It is the user's machine; what they may not have is a removal that
        // happens without saying what it breaks.
        var approval = FakeApprovalService.Approving();
        var remover = new FakeInstallationRemover();

        var report = await Build(remover, approval: approval).RemoveAsync(new RemovalRequest
        {
            InstallationRecord = Record(),
            Dependants = [Id("dependent")],
        });

        Assert.True(report.Result.IsSuccess);
        Assert.Equal([Id("dependent")], report.Dependants);
        Assert.Equal(1, approval.RequestCount);
    }

    [Fact]
    public async Task A_declined_removal_deletes_nothing()
    {
        var remover = new FakeInstallationRemover();

        var report = await Build(remover, approval: FakeApprovalService.Refusing())
            .RemoveAsync(new RemovalRequest { InstallationRecord = Record() });

        Assert.True(report.Result.IsCancelled);
        Assert.Empty(remover.Deleted);
    }

    [Fact]
    public async Task A_removal_captures_a_restore_point_first()
    {
        // Restoring a removal means installing again from a verified source, not
        // un-deleting the payload — which is why the point holds the record and the
        // rendered configuration and nothing else (CR-23).
        var points = new FakeRestorePointService();

        await Build(points: points).RemoveAsync(new RemovalRequest
        {
            InstallationRecord = Record(),
        });

        Assert.Single(points.CaptureRequests);
        Assert.Equal(ProtectedOperation.Remove, points.CaptureRequests[0].Operation);
    }

    // ---- repair (T-213) ----

    [Fact]
    public async Task A_repair_that_left_recorded_paths_missing_is_not_verified()
    {
        // The failure `07` exists to prevent: a user told the problem is fixed stops
        // investigating, meets it again later, and has one less reason to believe the next
        // report this application makes.
        var verifier = new FakeInstallationVerifier { Missing = ["bin/tool.exe"] };

        var report = await Build(verifier: verifier).RepairAsync(new RepairRequest
        {
            InstallationRecord = Record(),
            Steps = [Step("re-extract")],
        });

        Assert.True(report.Result.IsSuccess);
        Assert.False(report.IsVerified);
        Assert.Equal(["bin/tool.exe"], report.StillMissing);
    }

    [Fact]
    public async Task A_repair_whose_steps_all_ran_and_left_nothing_missing_is_verified()
    {
        var report = await Build().RepairAsync(new RepairRequest
        {
            InstallationRecord = Record(),
            Steps = [Step("re-extract")],
        });

        Assert.True(report.IsVerified);
    }

    [Fact]
    public async Task A_repair_saves_the_settings_it_applied_and_keeps_the_rest()
    {
        // The service's port is read back from here, so a repair that moved it and did not
        // say so leaves the application watching a port nothing listens on.
        var record = Record();
        var configuration = Saved(record);

        var report = await Build(configuration: configuration).RepairAsync(new RepairRequest
        {
            InstallationRecord = record,
            Steps = [Step("render")],
            ConfigurationValues = new Dictionary<string, string> { ["port"] = "9090" },
        });

        Assert.True(report.Result.IsSuccess);

        var written = Assert.Single(configuration.Writes);
        Assert.Equal("9090", written.Values["port"]);
        Assert.Equal("the user's own", written.Values["note"]);
    }

    [Fact]
    public async Task A_declined_repair_leaves_the_saved_settings_alone()
    {
        var record = Record();
        var configuration = Saved(record);

        await Build(approval: FakeApprovalService.Refusing(), configuration: configuration).RepairAsync(new RepairRequest
        {
            InstallationRecord = record,
            Steps = [Step("render")],
            ConfigurationValues = new Dictionary<string, string> { ["port"] = "9090" },
        });

        Assert.Empty(configuration.Writes);
    }

    private static FakePackageConfigurationStore Saved(InstallationRecord record) =>
        new FakePackageConfigurationStore().With(
            new PackageConfiguration
            {
                PackageId = record.PackageId,
                Version = record.Version,
                Values = new Dictionary<string, string> { ["port"] = "8080", ["note"] = "the user's own" },
                DeclarationRevision = record.DeclarationRevision,
            },
            record.InstallRoot);

    [Fact]
    public async Task A_declined_repair_still_reports_what_is_missing()
    {
        // The damage is still there and the list of it is exactly what the user needs in
        // order to decide differently. Withholding it because the operation "did not run"
        // answers a question nobody asked.
        var verifier = new FakeInstallationVerifier { Missing = ["bin/tool.exe"] };

        var report = await Build(verifier: verifier, approval: FakeApprovalService.Refusing())
            .RepairAsync(new RepairRequest
            {
                InstallationRecord = Record(),
                Steps = [Step("re-extract")],
            });

        Assert.True(report.Result.IsCancelled);
        Assert.Equal(["bin/tool.exe"], report.StillMissing);
    }

    [Fact]
    public async Task A_repair_is_protected_by_a_restore_point()
    {
        var points = new FakeRestorePointService();

        await Build(points: points).RepairAsync(new RepairRequest
        {
            InstallationRecord = Record(),
            Steps = [Step("re-extract")],
        });

        Assert.Single(points.CaptureRequests);
        Assert.Equal(ProtectedOperation.Repair, points.CaptureRequests[0].Operation);
    }

    // ---- repair that retrieves (CR-28) ----

    /// <summary>The artifact a declaration would name for the installed version.</summary>
    private static DeclaredArtifact Artifact() => new()
    {
        Location = "sample-1.0.0.zip",
        IntegrityReference = "sample/1.0.0",
    };

    /// <summary>
    /// A repair plan, as the Package Definition layer projects one.
    /// </summary>
    /// <remarks>
    /// <see cref="FakeStepPlanResolver"/> derives its resolved steps from the plan, so the
    /// labels agree the way the real resolver makes them agree — one rule, in one place.
    /// A plan whose labels the resolution did not reproduce would be refused by the
    /// pipeline at stage 3b, which is a different property with its own test.
    /// </remarks>
    private static StepPlan Plan(string kind = "extractArchive", string label = "1:extractArchive") => new()
    {
        PackageId = Id("sample"),
        Operation = "repair",
        DeclarationRevision = "1",
        Steps = [new PlannedStep { Kind = kind, Label = label }],
    };

    [Fact]
    public async Task A_repair_whose_steps_act_on_the_artifact_retrieves_it_and_resolves_afterwards()
    {
        // The thing that was impossible. A repair used to arrive with resolved steps and
        // retrieve nothing, so a declaration that re-extracts its archive — which is what
        // every shipped one does — could not be repaired at all. CR-28 makes a repair
        // retrieve by the same path an installation uses, so the ordering §12.5 fixes is
        // asserted here in the only place it is visible: what resolution was handed.
        var artifacts = new FakeRepositoryOperations();
        var resolver = new FakeStepPlanResolver();
        var executor = new FakeStepExecutor();

        var report = await Build(artifacts: artifacts, resolver: resolver, executor: executor)
            .RepairAsync(new RepairRequest
            {
                InstallationRecord = Record(),
                Plan = Plan(),
                Artifact = Artifact(),
            });

        Assert.True(report.Result.IsSuccess);
        Assert.Single(artifacts.Requests);

        // Resolution happened after retrieval — a resolution carrying an artifact path is
        // one that could not have run before the artifact existed.
        var resolution = Assert.Single(resolver.Requests);
        Assert.NotNull(resolution.ArtifactPath);

        // And against the root the record names, never a root re-derived from today's
        // packages directory (`14` §10.4).
        Assert.Equal(Record().InstallRoot, resolution.VersionedRoot);

        Assert.Equal(["1:extractArchive"], executor.Executed);
    }

    private static StepPlan Adding() => Plan("placeArtifact", "1:placeArtifact") with
    {
        SettingsOnly = true,
        Additions =
        [
            new PlannedAddition
            {
                Name = "debugger",
                PackageId = Id("debugger"),
                Version = "8.5.1.0",
                ShownVersion = "1.0",
                Target = "ext/debugger.dll",
                Artifact = new DeclaredArtifact { Location = "https://vendor.example/debugger.dll", IntegrityReference = "debugger/8.5.1.0" },
            },
        ],
    };

    [Fact]
    public async Task A_module_is_approved_downloaded_and_verified_like_every_other_file()
    {
        var artifacts = new FakeRepositoryOperations();
        var resolver = new FakeStepPlanResolver();
        var approval = FakeApprovalService.Approving();

        var report = await Build(artifacts: artifacts, resolver: resolver, approval: approval)
            .RepairAsync(new RepairRequest { InstallationRecord = Record(), Plan = Adding() });

        Assert.True(report.Result.IsSuccess);

        var request = Assert.Single(artifacts.Requests);
        Assert.Equal("debugger/8.5.1.0", request.IntegrityReference);
        Assert.Equal(["debugger/8.5.1.0"], Assert.Single(resolver.Requests).AdditionPaths.Keys);

        Assert.Contains(
            approval.LastRequest!.Effects,
            effect => effect.Kind == ApprovalEffectKind.Retrieve && effect.Target == "https://vendor.example/debugger.dll");
    }

    [Fact]
    public async Task A_module_that_cannot_be_downloaded_changes_nothing()
    {
        var executor = new FakeStepExecutor();

        var report = await Build(artifacts: new FakeRepositoryOperations { Fails = true }, executor: executor)
            .RepairAsync(new RepairRequest { InstallationRecord = Record(), Plan = Adding() });

        Assert.False(report.Result.IsSuccess);
        Assert.Empty(executor.Executed);
    }

    [Fact]
    public async Task A_repair_passes_the_alternative_addresses_to_retrieval()
    {
        var artifacts = new FakeRepositoryOperations();

        await Build(artifacts: artifacts).RepairAsync(new RepairRequest
        {
            InstallationRecord = Record(),
            Plan = Plan(),
            Artifact = Artifact() with { AlternativeLocations = ["https://mirror.example/sample-1.0.0.zip"] },
        });

        Assert.Equal(["https://mirror.example/sample-1.0.0.zip"], artifacts.Requests[0].AlternativeLocations);
    }

    [Fact]
    public async Task A_repair_retrieves_the_version_on_the_record_and_no_other()
    {
        // §10.4 and CR-14: the record decides, not today's declaration. Retrieving the
        // newest declared version instead would extract different content into the
        // installed root — an update carried out under the name of a repair.
        var artifacts = new FakeRepositoryOperations();

        await Build(artifacts: artifacts).RepairAsync(new RepairRequest
        {
            InstallationRecord = Record(),
            Plan = Plan(),
            Artifact = Artifact(),
        });

        Assert.Equal("1.0.0", artifacts.Requests[0].Version);
        Assert.Equal("sample-1.0.0.zip", artifacts.Requests[0].Location);
        Assert.Equal("sample/1.0.0", artifacts.Requests[0].IntegrityReference);
    }

    [Fact]
    public async Task The_approval_for_a_repair_that_retrieves_names_the_retrieval()
    {
        // CR-28 answer 3: one approval, with the retrieval named among its effects. `07`
        // requires approval "before execution", singular, and a second prompt mid-flight
        // would teach the user to dismiss prompts. So the download has to appear in the
        // list they are shown — a repair that silently downloaded would be an operation
        // consented to under a different description.
        var approval = FakeApprovalService.Approving();

        await Build(approval: approval).RepairAsync(new RepairRequest
        {
            InstallationRecord = Record(),
            Plan = Plan(),
            Artifact = Artifact(),
        });

        var asked = approval.LastRequest;

        Assert.NotNull(asked);
        Assert.Contains(asked.Effects, effect => effect.Target == "sample-1.0.0.zip");
    }

    [Fact]
    public async Task A_declined_repair_retrieves_nothing()
    {
        // Approval precedes retrieval, and this is the assertion that proves it: a
        // declined repair costs the user the question and nothing else — no bandwidth, no
        // step, and no restore point left behind.
        var artifacts = new FakeRepositoryOperations();
        var executor = new FakeStepExecutor();
        var points = new FakeRestorePointService();

        var report = await Build(
                approval: FakeApprovalService.Refusing(),
                artifacts: artifacts,
                executor: executor,
                points: points)
            .RepairAsync(new RepairRequest
            {
                InstallationRecord = Record(),
                Plan = Plan(),
                Artifact = Artifact(),
            });

        Assert.True(report.Result.IsCancelled);
        Assert.Empty(artifacts.Requests);
        Assert.Empty(executor.Executed);
        Assert.Single(points.Released);
    }

    [Fact]
    public async Task A_repair_whose_declared_steps_need_no_artifact_retrieves_nothing()
    {
        // The half of CR-28 that is easy to lose. "A repair retrieves" is not "every repair
        // downloads": a declaration whose repair only re-renders a configuration file needs
        // no archive, and fetching one anyway would spend a user's bandwidth on work no
        // declared step consumes and put a network failure in the path of a repair that
        // never needed the network — on a machine whose network is often part of what is
        // wrong.
        var artifacts = new FakeRepositoryOperations();
        var resolver = new FakeStepPlanResolver();
        var executor = new FakeStepExecutor();

        var report = await Build(artifacts: artifacts, resolver: resolver, executor: executor)
            .RepairAsync(new RepairRequest
            {
                InstallationRecord = Record(),
                Plan = Plan("renderTemplate", "1:renderTemplate"),

                // Null because nothing declared consumes one. The workflow retrieves
                // exactly when this is present.
                Artifact = null,
            });

        Assert.True(report.Result.IsSuccess);
        Assert.Empty(artifacts.Requests);

        // Still resolved, because a plan is not a list of steps until something resolves
        // it. What is absent is only the artifact there was no reason to fetch.
        var resolution = Assert.Single(resolver.Requests);
        Assert.Null(resolution.ArtifactPath);

        Assert.Equal(["1:renderTemplate"], executor.Executed);
    }

    [Fact]
    public async Task A_repair_whose_retrieval_fails_runs_no_step_and_leaves_the_environment_as_it_was()
    {
        // Where the shipped catalog stops today, in miniature: the integrity index carries
        // placeholders, so retrieval refuses and the repair ends before its first step.
        // That is the correct outcome and the assertion is about the environment, not the
        // message — the restore point was taken, was never needed, and was released.
        var artifacts = new FakeRepositoryOperations { Fails = true };
        var executor = new FakeStepExecutor();
        var points = new FakeRestorePointService();

        var report = await Build(artifacts: artifacts, executor: executor, points: points)
            .RepairAsync(new RepairRequest
            {
                InstallationRecord = Record(),
                Plan = Plan(),
                Artifact = Artifact(),
            });

        Assert.False(report.Result.IsSuccess);
        Assert.False(report.Result.IsPartial);
        Assert.Empty(executor.Executed);

        Assert.Single(points.CaptureRequests);
        Assert.Single(points.Released);
        Assert.Empty(points.RestoreAttempts);
    }
}
