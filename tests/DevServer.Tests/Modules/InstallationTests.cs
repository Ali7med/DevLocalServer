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
/// Verifies installation (T-209) through the module's published contract.
/// </summary>
/// <remarks>
/// The ordering assertions are the ones worth having. Every step of an installation is
/// individually obvious; what makes it correct is that consent comes before cost,
/// verification comes before extraction, and the record comes after the work.
/// </remarks>
public sealed class InstallationTests
{
    private static PackageId Id(string value)
    {
        Assert.True(PackageId.TryCreate(value, out var id));
        return id.Value;
    }

    /// <summary>
    /// One step of the plan an install carries.
    /// </summary>
    /// <remarks>
    /// A <see cref="PlannedStep"/> rather than a <see cref="ResolvedStep"/>, because an
    /// install cannot carry resolved steps: two of the six declared kinds resolve against
    /// the retrieved artifact, and §12.5 puts retrieval after the user's approval. The
    /// resolver double turns these into steps at the moment the workflow reaches them.
    /// </remarks>
    private static PlannedStep Step(string label) => new()
    {
        Kind = "extractArchive",
        Label = label,
        ModifiesEnvironment = true,
    };

    private static InstallRequest Request(params PlannedStep[] steps) => new()
    {
        PackageId = Id("sample"),
        Version = "1.0.0",
        PackagesRoot = Path.Combine(Path.GetTempPath(), "devserver-packages"),
        Location = "https://vendor.example/sample-1.0.0.zip",
        IntegrityReference = "sample/1.0.0",
        Plan = new StepPlan
        {
            PackageId = Id("sample"),
            Operation = "install",
            DeclarationRevision = "1",
            Steps = steps.Length > 0 ? steps : [Step("extract")],
        },
        DeclarationRevision = "1",
        ConfigurationDefaults = new Dictionary<string, string> { ["port"] = "8080" },
    };

    private static IPackageOperations Build(
        FakeRepositoryOperations? artifacts = null,
        FakePackageConfigurationStore? configuration = null,
        FakeInstalledPackageStore? store = null,
        FakeApprovalService? approval = null,
        FakeStepExecutor? executor = null,
        FakeOperationHistory? history = null,
        FakeStepPlanResolver? resolver = null) =>
        new PackageManagerModule(
            executor ?? new FakeStepExecutor(),
            approval ?? FakeApprovalService.Approving(),
            new FakeEnvironmentProbe(),
            new FakeRestorePointService(),
            history ?? new FakeOperationHistory(),
            new FakeInstallationRemover(),
            new FakeInstallationVerifier(),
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
            NullLogger<PackageManagerModule>.Instance);

    [Fact]
    public async Task An_installation_passes_the_alternative_addresses_to_retrieval()
    {
        var artifacts = new FakeRepositoryOperations();

        await Build(artifacts: artifacts).InstallAsync(
            Request() with { AlternativeLocations = ["https://mirror.example/sample-1.0.0.zip"] });

        Assert.Equal(["https://mirror.example/sample-1.0.0.zip"], artifacts.Requests[0].AlternativeLocations);
    }

    [Fact]
    public async Task An_installation_runs_its_steps_and_records_what_it_did()
    {
        var executor = new FakeStepExecutor();
        var store = new FakeInstalledPackageStore();

        var report = await Build(store: store, executor: executor)
            .InstallAsync(Request(Step("extract"), Step("configure")));

        Assert.True(report.Result.IsSuccess);
        Assert.Equal(["extract", "configure"], executor.Executed);

        var installed = await new VersionManagerModule(store, new FakeDeclaredRequirementSource(), new FakeUserPathRegistry()).InstalledAsync(Id("sample"));
        Assert.Equal(["1.0.0"], installed.Select(record => record.Version));
    }

    [Fact]
    public async Task The_versioned_root_is_derived_and_is_what_gets_recorded()
    {
        // `03`'s isolation requirement, at the point it is decided. A caller-supplied
        // destination would put two versions in one directory the first time someone
        // composed the path differently.
        var report = await Build().InstallAsync(Request());

        Assert.NotNull(report.InstalledRoot);
        Assert.Contains("sample", report.InstalledRoot);
        Assert.Contains("1.0.0", report.InstalledRoot);
        Assert.Equal(report.InstalledRoot, report.Record!.InstallRoot);
    }

    [Fact]
    public async Task Configuration_is_written_into_the_versioned_root_and_not_into_the_record()
    {
        // CR-5. `10` forbids human-editable configuration in SQLite, and the installation
        // record is SQLite. A record carrying the port would be the duplication that
        // storage rule 4 prohibits — and the copy the user edited would be the one that
        // lost.
        var configuration = new FakePackageConfigurationStore();

        var report = await Build(configuration: configuration).InstallAsync(Request());

        Assert.Single(configuration.Writes);
        Assert.Equal("8080", configuration.Writes[0].Values["port"]);
        Assert.Equal("1.0.0", configuration.Writes[0].Version);

        // The record carries where, not what. That the file lands inside the versioned
        // root is asserted against a real file system in PackageConfigurationStoreTests.
        Assert.NotNull(report.Record);
        Assert.DoesNotContain("8080", report.Record!.CreatedPaths);
    }

    [Fact]
    public async Task Approval_comes_before_retrieval_so_a_declined_install_downloads_nothing()
    {
        // The user's bandwidth is the user's. Retrieving first and asking afterwards spends
        // it on a question that had not been answered yet.
        var artifacts = new FakeRepositoryOperations();

        var report = await Build(artifacts: artifacts, approval: FakeApprovalService.Refusing())
            .InstallAsync(Request());

        Assert.True(report.Result.IsCancelled);
        Assert.Empty(artifacts.Requests);
    }

    [Fact]
    public async Task A_failed_retrieval_runs_no_steps_at_all()
    {
        // Verification lives inside retrieval, so this is also the assertion that nothing
        // unverified is ever unpacked (§12.5 rule 3). The environment is exactly as it was.
        var artifacts = new FakeRepositoryOperations { Fails = true };
        var executor = new FakeStepExecutor();

        var report = await Build(artifacts: artifacts, executor: executor).InstallAsync(Request());

        Assert.False(report.Result.IsSuccess);
        Assert.Empty(executor.Executed);
    }

    [Fact]
    public async Task Nothing_is_recorded_when_the_steps_fail()
    {
        // A record written before the steps describes an installation that may not exist,
        // and every later operation — resolve, repair, remove — would act on it.
        var store = new FakeInstalledPackageStore();
        var executor = new FakeStepExecutor { FailAt = "extract" };

        var report = await Build(store: store, executor: executor).InstallAsync(Request());

        Assert.False(report.Result.IsSuccess);
        Assert.Null(report.Record);
        Assert.Empty(await new VersionManagerModule(store, new FakeDeclaredRequirementSource(), new FakeUserPathRegistry()).InstalledAsync(Id("sample")));
    }

    [Fact]
    public async Task Installing_a_version_that_is_already_installed_is_refused()
    {
        // Installation captures no restore point, correctly — it normally creates a root
        // that did not exist (CR-23). Overwriting an existing version would therefore
        // replace an installation a Project may be resolving to right now, with nothing to
        // put back. Replacing something is what update is for.
        var artifacts = new FakeRepositoryOperations();
        var store = new FakeInstalledPackageStore().With("sample", "1.0.0");

        var report = await Build(artifacts: artifacts, store: store).InstallAsync(Request());

        Assert.False(report.Result.IsSuccess);
        Assert.Contains(
            report.Result.Problems,
            problem => problem.Code == ProblemCodes.PackageVersionAlreadyInstalled);

        // And it costs nothing: the refusal happens before anything is retrieved.
        Assert.Empty(artifacts.Requests);
    }

    [Fact]
    public async Task A_second_version_installs_alongside_the_first()
    {
        var store = new FakeInstalledPackageStore().With("sample", "1.0.0");

        var report = await Build(store: store)
            .InstallAsync(Request() with { Version = "2.0.0" });

        Assert.True(report.Result.IsSuccess);

        var installed = await new VersionManagerModule(store, new FakeDeclaredRequirementSource(), new FakeUserPathRegistry()).InstalledAsync(Id("sample"));
        Assert.Equal(["2.0.0", "1.0.0"], installed.Select(record => record.Version));
    }

    [Fact]
    public async Task The_attempt_is_recorded_in_history_with_the_declaration_revision()
    {
        // The revision is what lets a later reader tell that the declaration has changed
        // since — and report that, rather than assume the entry describes today's layout.
        var history = new FakeOperationHistory();

        await Build(history: history).InstallAsync(Request());

        Assert.Single(history.Entries);
        Assert.Equal("install", history.Entries[0].Operation);
        Assert.Equal("1", history.Entries[0].DeclarationRevision);
        Assert.Null(history.Entries[0].RestorePointId);
    }

    // ---- late resolution (§12.5) ----

    [Fact]
    public async Task The_steps_are_resolved_after_retrieval_and_against_what_it_retrieved()
    {
        // The ordering the whole plan shape exists to preserve. Resolution needs the
        // artifact path; the artifact is retrieved after approval; so resolution has to
        // happen inside the operation, between consent and the first change. Asserted on
        // what resolution was handed rather than on a call order, because the artifact path
        // is the thing that could only have come from a retrieval that already happened.
        var resolver = new FakeStepPlanResolver();

        var report = await Build(resolver: resolver).InstallAsync(Request());

        Assert.True(report.Result.IsSuccess);
        Assert.Single(resolver.Requests);
        Assert.NotNull(resolver.Requests[0].ArtifactPath);

        // And against the derived root, not one a caller chose: version isolation holds by
        // construction (`03`) only while one place composes that path.
        Assert.Equal(report.InstalledRoot, resolver.Requests[0].VersionedRoot);
    }

    [Fact]
    public async Task A_declined_install_resolves_nothing_because_it_retrieves_nothing()
    {
        // Resolution sits behind approval as surely as retrieval does. A workflow that
        // resolved first would be reaching for the artifact path before the user had
        // answered, which is the arrangement this shape exists to make impossible.
        var resolver = new FakeStepPlanResolver();
        var artifacts = new FakeRepositoryOperations();

        var report = await Build(artifacts: artifacts, approval: FakeApprovalService.Refusing(), resolver: resolver)
            .InstallAsync(Request());

        Assert.True(report.Result.IsCancelled);
        Assert.Empty(artifacts.Requests);
        Assert.Empty(resolver.Requests);
    }

    [Fact]
    public async Task A_download_the_user_stopped_ends_the_install_without_a_failure()
    {
        // On the Downloads page, so nothing cancelled the install itself (CR-85).
        var resolver = new FakeStepPlanResolver();
        var store = new FakeInstalledPackageStore();

        var report = await Build(artifacts: new FakeRepositoryOperations { IsStopped = true }, store: store, resolver: resolver)
            .InstallAsync(Request());

        Assert.True(report.Result.IsCancelled);
        Assert.Empty(report.Result.Problems);
        Assert.Empty(resolver.Requests);
        Assert.Empty(await store.GetAllAsync());
    }

    [Fact]
    public async Task A_plan_that_cannot_be_resolved_runs_no_steps_and_records_nothing()
    {
        // The state the shipped catalog is in whenever an artifact is missing, and the
        // state it must stay in: a refusal, reported, with the environment untouched. The
        // steps could not be built, so none of them ran and there is nothing to put back.
        var executor = new FakeStepExecutor();
        var store = new FakeInstalledPackageStore();

        var resolver = new FakeStepPlanResolver
        {
            Fails = Problem.Error(ProblemCodes.StepArtifactMissing, "sample", "extractArchive"),
        };

        var report = await Build(store: store, executor: executor, resolver: resolver)
            .InstallAsync(Request());

        Assert.False(report.Result.IsSuccess);
        Assert.Contains(report.Result.Problems, problem => problem.Code == ProblemCodes.StepArtifactMissing);
        Assert.Empty(executor.Executed);
        Assert.Null(report.Record);
    }

    [Fact]
    public async Task Steps_that_are_not_the_ones_approved_do_not_run()
    {
        // The last check between consent and execution. Approval necessarily precedes
        // resolution — the artifact does not exist until the user has said yes — so the two
        // descriptions are produced at two moments, and their agreement has to be a fact
        // rather than an assumption. It fires before the first step, so nothing changed.
        var executor = new FakeStepExecutor();

        var resolver = new FakeStepPlanResolver
        {
            Steps =
            [
                new ResolvedStep
                {
                    Kind = "extractArchive",
                    Label = "something-else",
                    Parameters = new Dictionary<string, string>(),
                },
            ],
        };

        var report = await Build(executor: executor, resolver: resolver).InstallAsync(Request());

        Assert.False(report.Result.IsSuccess);
        Assert.Contains(
            report.Result.Problems,
            problem => problem.Code == ProblemCodes.PlanStepsNotAsApproved);
        Assert.Empty(executor.Executed);
    }

    [Fact]
    public async Task The_approval_describes_the_plan_before_anything_is_retrieved()
    {
        // What the user is shown comes from the plan, because at that moment the plan is the
        // only description that exists. An approval built from resolved steps would have to
        // wait for the download, and by then the user's bandwidth is already spent.
        var approval = FakeApprovalService.Approving();
        var artifacts = new FakeRepositoryOperations();

        await Build(artifacts: artifacts, approval: approval)
            .InstallAsync(Request(Step("extract"), Step("configure")));

        Assert.Equal(1, approval.RequestCount);
        Assert.Equal(2, approval.LastRequest!.Effects.Count);
    }

    [Fact]
    public async Task An_installation_from_the_cache_says_so()
    {
        // Reported because it explains an installation that finished suspiciously fast, and
        // because a cache that is never hit is a cache that is not working. It carries no
        // weaker guarantee: both paths verify (§12.6).
        var artifacts = new FakeRepositoryOperations { ServesFromCache = true };

        var report = await Build(artifacts: artifacts).InstallAsync(Request());

        Assert.True(report.Result.IsSuccess);
        Assert.True(report.FromCache);
    }

    // ==========================================================================
    // A shared tool is run by name, and so is what it starts
    // ==========================================================================

    private static InstallRequest SharedTool() => Request() with
    {
        PackageId = Id("composer"),
        Placement = PackagePlacement.Shared,
        SharedProgramsRoot = Path.Combine(Path.GetTempPath(), "devserver-shared"),
    };

    private static IPackageOperations BuildShared(FakeInstalledPackageStore store, FakeUserPathRegistry path) =>
        new PackageManagerModule(
            new FakeStepExecutor(),
            FakeApprovalService.Approving(),
            new FakeEnvironmentProbe(),
            new FakeRestorePointService(),
            new FakeOperationHistory(),
            new FakeInstallationRemover(),
            new FakeInstallationVerifier(),
            new FakeRepositoryOperations(),
            new FakeStepPlanResolver(),
            new FakePackageConfigurationStore(),
            store,
            new VersionManagerModule(store, new FakeDeclaredRequirementSource(), path),
            path,
            new FakeDeclaredServiceSource(),
            new FakeDeclaredDependencySource().Declaring(
                Id("composer"),
                requires: [new PackageRequirement { PackageId = Id("php"), Minimum = "7.2.5" }]),
            new FakeServiceRegistry(),
            new TestClock(),
            NullLogger<PackageManagerModule>.Instance);

    [Fact]
    public async Task Installing_a_shared_tool_puts_what_it_runs_on_the_search_path()
    {
        // Composer's launcher calls `php`. Installed beside a PHP nothing had put on the path,
        // it reported success and then failed on its first use.
        var store = new FakeInstalledPackageStore()
            .With("php", "8.4.24", @"C:\packages\php\8.4.24")
            .With("php", "8.5.9", @"C:\packages\php\8.5.9");
        var path = new FakeUserPathRegistry();

        var report = await BuildShared(store, path).InstallAsync(SharedTool());

        Assert.True(report.Result.IsSuccess);
        Assert.Contains(@"C:\packages\php\8.5.9", path.Entries);
        Assert.DoesNotContain(@"C:\packages\php\8.4.24", path.Entries);
        Assert.Contains(report.InstalledRoot, path.Entries);
    }

    [Theory]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]     // another version is the default already
    [InlineData(false, false, false)]   // one that is not typed
    public async Task The_first_version_of_what_is_typed_can_be_typed_right_away(bool typed, bool hasDefault, bool expected)
    {
        var store = new FakeInstalledPackageStore().With("node", "22.23.2", @"C:\packages\node\22.23.2");
        var path = new FakeUserPathRegistry();

        if (hasDefault)
        {
            path.Register(@"C:\packages\node\22.23.2");
        }

        var report = await BuildShared(store, path).InstallAsync(Request() with { PackageId = Id("node"), Version = "24.18.1", OnPath = typed });

        Assert.True(report.Result.IsSuccess);
        Assert.Equal(expected, path.Entries.Contains(report.InstalledRoot!));
        Assert.Equal(hasDefault, path.Entries.Contains(@"C:\packages\node\22.23.2"));
    }

    [Fact]
    public async Task A_default_the_user_already_chose_is_kept()
    {
        var store = new FakeInstalledPackageStore()
            .With("php", "8.4.24", @"C:\packages\php\8.4.24")
            .With("php", "8.5.9", @"C:\packages\php\8.5.9");
        var path = new FakeUserPathRegistry();
        path.Register(@"C:\packages\php\8.4.24");

        await BuildShared(store, path).InstallAsync(SharedTool());

        Assert.Contains(@"C:\packages\php\8.4.24", path.Entries);
        Assert.DoesNotContain(@"C:\packages\php\8.5.9", path.Entries);
    }

    [Fact]
    public async Task A_copy_of_the_users_own_that_already_answers_is_left_in_charge()
    {
        var store = new FakeInstalledPackageStore().With("php", "8.5.9", @"C:\packages\php\8.5.9");
        var path = new FakeUserPathRegistry { Shadow = new ShadowedCommand("php.exe", @"C:\xampp\php", false) };

        await BuildShared(store, path).InstallAsync(SharedTool());

        Assert.DoesNotContain(@"C:\packages\php\8.5.9", path.Entries);
    }

    [Fact]
    public async Task A_version_too_old_for_the_tool_is_not_made_the_default()
    {
        var store = new FakeInstalledPackageStore().With("php", "7.1.0", @"C:\packages\php\7.1.0");
        var path = new FakeUserPathRegistry();

        await BuildShared(store, path).InstallAsync(SharedTool());

        Assert.DoesNotContain(@"C:\packages\php\7.1.0", path.Entries);
    }
}
