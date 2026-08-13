using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.EnvironmentManager;
using DevServer.Core.Modules.EnvironmentManager.Workflow;
using DevServer.Core.Modules.PackageManager;
using DevServer.Core.Modules.PackageManager.Workflow;
using DevServer.Core.Modules.VersionManager.Workflow;
using DevServer.Core.Results;
using DevServer.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DevServer.Tests.Modules;

/// <summary>
/// The Environment Manager (T-304, T-309): what an Environment's status is, what a Project
/// may be assigned to, and what is refused while CR-46 is open.
/// </summary>
/// <remarks>
/// <para>
/// Driven through <see cref="IEnvironmentOperations"/> and through nothing else. The
/// workflows beneath it are internal, which is §6.14 rule 5a working as intended: a test that
/// reached past the boundary would keep passing after the boundary stopped holding, and would
/// then be the reason nobody noticed.
/// </para>
/// <para>
/// The Package Manager is the real module, not a stand-in for it. The single edge out of this
/// module is the one question it cannot answer itself, and a double answering that question
/// would let this suite agree with an implementation of `03`'s dependency rule that does not
/// exist — which is precisely the drift CR-15 exists to prevent.
/// </para>
/// </remarks>
public sealed class EnvironmentTests
{
    private static PackageId Package(string id)
    {
        Assert.True(PackageId.TryCreate(id, out var parsed));
        return parsed.Value;
    }

    private static PackageRequirement Requires(string id, string? minimum = null, string? maximum = null) =>
        new() { PackageId = Package(id), Minimum = minimum, Maximum = maximum };

    private static SuppliedPackage Supplies(string id, string version) =>
        new() { PackageId = Package(id), Version = version };

    private static ServiceState Service(string id, bool running) =>
        new() { PackageId = Package(id), IsRunning = running };

    /// <summary>
    /// Builds the two modules over one installed-package store.
    /// </summary>
    /// <remarks>
    /// The Package Manager is returned as well because two of these tests assert that the
    /// Environment Manager and it give the <em>same</em> answer, which cannot be asserted
    /// against only one of them.
    /// </remarks>
    private static (IEnvironmentOperations Environments, IPackageOperations Packages) Build(
        FakeInstalledPackageStore? installed = null,
        IEnvironmentStore? environments = null)
    {
        installed ??= new FakeInstalledPackageStore();
        environments ??= new FakeEnvironmentStore();

        IPackageOperations packages = new PackageManagerModule(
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
            installed,
            new VersionManagerModule(installed, new FakeDeclaredRequirementSource(), new FakeUserPathRegistry()),
            new FakeUserPathRegistry(),
            new FakeDeclaredServiceSource(),
            new FakeDeclaredDependencySource(),
            new FakeServiceRegistry(),
            new TestClock(),
            NullLogger<PackageManagerModule>.Instance);

        var module = new EnvironmentManagerModule(
            environments,
            packages,
            new TestClock(),
            NullLogger<EnvironmentManagerModule>.Instance);

        return (module, packages);
    }

    /// <summary>Defines an Environment and returns it, failing the test if it could not be.</summary>
    private static async Task<DevelopmentEnvironment> Define(
        IEnvironmentOperations environments,
        string name,
        params SuppliedPackage[] supplies)
    {
        var created = await environments.CreateAsync(new CreateEnvironmentRequest
        {
            Name = name,
            Supplies = supplies,
        });

        Assert.True(created.IsSuccess);
        Assert.NotNull(created.Value);

        return created.Value!;
    }

    // ---- definition (`05` Environment Definition) ----

    [Fact]
    public async Task An_environment_may_be_defined_before_anything_it_supplies_is_installed()
    {
        // The order of the work is the user's, not this application's. Refusing here would
        // mean installing everything before you could write down what you wanted, and `05`
        // has an Incomplete state precisely so that describing and satisfying can happen
        // either way round.
        var (environments, _) = Build();

        var created = await environments.CreateAsync(new CreateEnvironmentRequest
        {
            Name = "Legacy",
            Supplies = [Supplies("acme-runtime", "8.3.0")],
        });

        Assert.True(created.IsSuccess);

        var report = await environments.ValidateAsync(created.Value!.Id);

        Assert.Equal(EnvironmentStatus.Incomplete, report.Status);
    }

    [Fact]
    public async Task An_environment_may_be_defined_supplying_nothing_at_all()
    {
        var (environments, _) = Build();

        var environment = await Define(environments, "Empty");

        // Ready, not Incomplete: nothing it supplies is missing, because it supplies nothing.
        // Incomplete would name a problem the user cannot fix, since there is no Package to
        // install.
        var report = await environments.ValidateAsync(environment.Id);

        Assert.Equal(EnvironmentStatus.Ready, report.Status);
        Assert.Empty(report.Unmet);
    }

    [Fact]
    public async Task A_blank_name_is_refused_and_nothing_is_stored()
    {
        // The identifier is never shown, so two blank rows are two things the user cannot
        // tell apart in the only place they will ever see them.
        var (environments, _) = Build();

        var created = await environments.CreateAsync(new CreateEnvironmentRequest { Name = "   " });

        Assert.False(created.IsSuccess);
        Assert.Contains(created.Problems, p => p.Code == "environment.name_missing");
        Assert.Empty(await environments.ListAsync());
    }

    [Fact]
    public async Task Two_environments_may_carry_the_same_name()
    {
        // `05` gives identity and name separately, and refusing a duplicate name would be
        // this application deciding what the user may call their own things.
        var (environments, _) = Build();

        var first = await Define(environments, "PHP");
        var second = await Define(environments, "PHP");

        Assert.NotEqual(first.Id, second.Id);
        Assert.Equal(2, (await environments.ListAsync()).Count);
    }

    // ---- validation and status (`05` Environment Validation, T-304 and T-309) ----

    [Fact]
    public async Task An_environment_whose_packages_are_all_installed_is_ready()
    {
        var installed = new FakeInstalledPackageStore()
            .With("acme-runtime", "8.3.0")
            .With("acme-database", "11.4.0");

        var (environments, _) = Build(installed);

        var environment = await Define(
            environments,
            "Current",
            Supplies("acme-runtime", "8.3.0"),
            Supplies("acme-database", "11.4.0"));

        var report = await environments.ValidateAsync(environment.Id);

        Assert.Equal(EnvironmentStatus.Ready, report.Status);
        Assert.Empty(report.Unmet);
        Assert.Empty(report.Problems);
    }

    [Fact]
    public async Task An_environment_missing_one_package_is_incomplete_and_says_which()
    {
        // `05` requires the detected problems to be reported, not merely counted: a status
        // with nothing behind it leaves the user knowing something is wrong and not what.
        var installed = new FakeInstalledPackageStore().With("acme-runtime", "8.3.0");
        var (environments, _) = Build(installed);

        var environment = await Define(
            environments,
            "Current",
            Supplies("acme-runtime", "8.3.0"),
            Supplies("acme-database", "11.4.0"));

        var report = await environments.ValidateAsync(environment.Id);

        Assert.Equal(EnvironmentStatus.Incomplete, report.Status);
        Assert.Single(report.Unmet);
        Assert.Equal(Package("acme-database"), report.Unmet[0].Requirement.PackageId);
        Assert.NotEmpty(report.Problems);
    }

    [Fact]
    public async Task An_environment_supplying_a_version_that_is_not_installed_is_incomplete()
    {
        // Installed, but not this one. An Environment names the version the Projects sharing
        // it will run against, so a different version on the machine does not satisfy it —
        // and reporting Ready would start those Projects against a version nobody chose.
        var installed = new FakeInstalledPackageStore().With("acme-runtime", "8.2.0");
        var (environments, _) = Build(installed);

        var environment = await Define(environments, "Current", Supplies("acme-runtime", "8.3.0"));

        var report = await environments.ValidateAsync(environment.Id);

        Assert.Equal(EnvironmentStatus.Incomplete, report.Status);
        Assert.Equal(UnmetReason.VersionOutOfRange, report.Unmet[0].Reason);
    }

    [Fact]
    public async Task An_environment_that_supplies_the_same_package_twice_is_invalid()
    {
        // Invalid rather than Incomplete, because the two are fixed differently (`05`): this
        // one is edited, an incomplete one is satisfied by installing something. Conflating
        // them would send the user to install a Package that is already there.
        var installed = new FakeInstalledPackageStore().With("acme-runtime", "8.3.0");
        var store = new StoreWithoutASuppliedPackageConstraint().With(
            "Contradictory",
            Supplies("acme-runtime", "8.3.0"),
            Supplies("acme-runtime", "8.2.0"));

        var (environments, _) = Build(installed, store);

        var report = await environments.ValidateAsync(store.Defined);

        Assert.Equal(EnvironmentStatus.Invalid, report.Status);
        Assert.Contains(report.Problems, p => p.Code == "environment.duplicate_supplied_package");
    }

    [Fact]
    public async Task Invalid_is_reported_even_when_one_of_the_two_versions_is_installed()
    {
        // Nothing about the machine can fix a definition that says two things. Reporting
        // Incomplete or Ready here would offer an action that does not address the fault.
        var installed = new FakeInstalledPackageStore()
            .With("acme-runtime", "8.3.0")
            .With("acme-runtime", "8.2.0");

        var store = new StoreWithoutASuppliedPackageConstraint().With(
            "Contradictory",
            Supplies("acme-runtime", "8.3.0"),
            Supplies("acme-runtime", "8.2.0"));

        var (environments, _) = Build(installed, store);

        Assert.Equal(EnvironmentStatus.Invalid, (await environments.ValidateAsync(store.Defined)).Status);
    }

    [Fact]
    public async Task Validation_never_answers_with_a_state_that_means_a_service_is_running()
    {
        // §6.10: nothing in this module observes a service, so nothing in it may report one.
        var installed = new FakeInstalledPackageStore().With("acme-runtime", "8.3.0");
        var (environments, _) = Build(installed);

        var environment = await Define(environments, "Current", Supplies("acme-runtime", "8.3.0"));

        var report = await environments.ValidateAsync(environment.Id);

        Assert.NotEqual(EnvironmentStatus.Running, report.Status);
        Assert.NotEqual(EnvironmentStatus.Stopped, report.Status);
    }

    // ---- status precedence and the two service states (T-309) ----

    [Fact]
    public async Task An_incomplete_environment_stays_incomplete_however_its_services_look()
    {
        // The precedence that matters. Reporting Running here would tell the user the
        // Environment is up while the Package their Project needs is not installed, and the
        // Project would then fail at the point of use rather than at the point of the check.
        var installed = new FakeInstalledPackageStore().With("acme-runtime", "8.3.0");
        var (environments, _) = Build(installed);

        var environment = await Define(
            environments,
            "Current",
            Supplies("acme-runtime", "8.3.0"),
            Supplies("acme-database", "11.4.0"));

        var report = await environments.StatusAsync(new EnvironmentStatusRequest
        {
            EnvironmentId = environment.Id,
            ServiceStates = [Service("acme-runtime", running: true), Service("acme-database", running: true)],
        });

        Assert.Equal(EnvironmentStatus.Incomplete, report.Status);
    }

    [Fact]
    public async Task An_environment_nobody_observed_is_ready_and_never_stopped()
    {
        // Not knowing and knowing-it-is-stopped are different, and only the second should
        // read as an Environment waiting to be started. Answering Stopped from an absence of
        // information would assert something nothing had looked at.
        var installed = new FakeInstalledPackageStore().With("acme-runtime", "8.3.0");
        var (environments, _) = Build(installed);

        var environment = await Define(environments, "Current", Supplies("acme-runtime", "8.3.0"));

        var report = await environments.StatusAsync(new EnvironmentStatusRequest
        {
            EnvironmentId = environment.Id,
        });

        Assert.Equal(EnvironmentStatus.Ready, report.Status);
    }

    [Fact]
    public async Task An_environment_whose_every_observed_service_is_running_is_running()
    {
        var installed = new FakeInstalledPackageStore()
            .With("acme-runtime", "8.3.0")
            .With("acme-database", "11.4.0");

        var (environments, _) = Build(installed);

        var environment = await Define(
            environments,
            "Current",
            Supplies("acme-runtime", "8.3.0"),
            Supplies("acme-database", "11.4.0"));

        var report = await environments.StatusAsync(new EnvironmentStatusRequest
        {
            EnvironmentId = environment.Id,
            ServiceStates = [Service("acme-runtime", running: true), Service("acme-database", running: true)],
        });

        Assert.Equal(EnvironmentStatus.Running, report.Status);
    }

    [Fact]
    public async Task An_environment_whose_services_were_observed_and_none_is_running_is_stopped()
    {
        var installed = new FakeInstalledPackageStore()
            .With("acme-runtime", "8.3.0")
            .With("acme-database", "11.4.0");

        var (environments, _) = Build(installed);

        var environment = await Define(
            environments,
            "Current",
            Supplies("acme-runtime", "8.3.0"),
            Supplies("acme-database", "11.4.0"));

        var report = await environments.StatusAsync(new EnvironmentStatusRequest
        {
            EnvironmentId = environment.Id,
            ServiceStates = [Service("acme-runtime", running: false), Service("acme-database", running: false)],
        });

        Assert.Equal(EnvironmentStatus.Stopped, report.Status);
    }

    [Fact]
    public async Task A_half_running_environment_is_stopped_rather_than_running()
    {
        // The contract does not settle this one, so it is settled here and asserted rather
        // than left to whichever branch happened to be written first.
        //
        // Running means every observed service is running. A Project that relied on a
        // half-running Environment would start against a database that is not there, which is
        // the exact failure the check before a Project starts exists to prevent — so Running
        // is out.
        //
        // Of what remains, Stopped is the answer whose next action is the right one: the user
        // activates, and activation starts what is not up. Ready would be the other candidate
        // and it is worse, because it is also the answer for an Environment nobody looked at
        // — so a caller could not tell "observed, and half of it is up" from "nothing was
        // observed", and the observation would have been taken and thrown away.
        var installed = new FakeInstalledPackageStore()
            .With("acme-runtime", "8.3.0")
            .With("acme-database", "11.4.0");

        var (environments, _) = Build(installed);

        var environment = await Define(
            environments,
            "Current",
            Supplies("acme-runtime", "8.3.0"),
            Supplies("acme-database", "11.4.0"));

        var report = await environments.StatusAsync(new EnvironmentStatusRequest
        {
            EnvironmentId = environment.Id,
            ServiceStates = [Service("acme-runtime", running: true), Service("acme-database", running: false)],
        });

        Assert.Equal(EnvironmentStatus.Stopped, report.Status);
    }

    // ---- compatibility (CR-15, `05` Environment Assignment) ----

    [Fact]
    public async Task A_requirement_the_environment_does_not_supply_is_unmet_as_not_installed()
    {
        var (environments, _) = Build();

        var environment = await Define(environments, "Current", Supplies("acme-runtime", "8.3.0"));

        var report = await environments.CanAssignAsync(environment.Id, [Requires("acme-database")]);

        Assert.False(report.IsCompatible);
        Assert.Equal(UnmetReason.NotInstalled, report.Unmet[0].Reason);
        Assert.Equal(Package("acme-database"), report.Unmet[0].Requirement.PackageId);
    }

    [Fact]
    public async Task A_requirement_supplied_outside_its_range_is_unmet_as_version_out_of_range()
    {
        var (environments, _) = Build();

        var environment = await Define(environments, "Current", Supplies("acme-runtime", "8.3.0"));

        var report = await environments.CanAssignAsync(
            environment.Id,
            [Requires("acme-runtime", minimum: "8.4.0")]);

        Assert.False(report.IsCompatible);
        Assert.Equal(UnmetReason.VersionOutOfRange, report.Unmet[0].Reason);

        // The versions it was compared against travel with the reason: without them the user
        // is told the version is wrong and not what it is.
        Assert.Equal(["8.3.0"], report.Unmet[0].InstalledVersions);
    }

    [Fact]
    public async Task A_requirement_supplied_inside_its_range_is_compatible()
    {
        var (environments, _) = Build();

        var environment = await Define(environments, "Current", Supplies("acme-runtime", "8.3.4"));

        var report = await environments.CanAssignAsync(
            environment.Id,
            [Requires("acme-runtime", minimum: "8.3.0", maximum: "8.4.0")]);

        Assert.True(report.IsCompatible);
        Assert.Empty(report.Unmet);
    }

    [Fact]
    public async Task An_environment_meets_a_requirement_with_no_bounds_at_all()
    {
        // An unbounded requirement asks only that the Package be supplied. Treating a missing
        // bound as a bound nothing satisfies would make "any version" the strictest request a
        // Project could make.
        var (environments, _) = Build();

        var environment = await Define(environments, "Current", Supplies("acme-runtime", "8.3.4"));

        var report = await environments.CanAssignAsync(environment.Id, [Requires("acme-runtime")]);

        Assert.True(report.IsCompatible);
    }

    [Theory]
    [InlineData("8.3.0", null)]
    [InlineData(null, "8.3.0")]
    [InlineData("8.3.0", "8.3.0")]
    public async Task Compatibility_bounds_are_inclusive_at_both_ends(string? minimum, string? maximum)
    {
        // The same bounds `03` uses, because CR-15 says this is that check aimed at another
        // set. An exclusive bound here would make a Project incompatible with the exact
        // version it asked for, and only when it was assigned to an Environment.
        var (environments, _) = Build();

        var environment = await Define(environments, "Current", Supplies("acme-runtime", "8.3.0"));

        var report = await environments.CanAssignAsync(
            environment.Id,
            [Requires("acme-runtime", minimum, maximum)]);

        Assert.True(report.IsCompatible);
    }

    [Fact]
    public async Task An_environment_with_no_requirements_to_meet_is_compatible()
    {
        var (environments, _) = Build();

        var environment = await Define(environments, "Current");

        Assert.True((await environments.CanAssignAsync(environment.Id, [])).IsCompatible);
    }

    [Fact]
    public async Task A_requirement_the_environment_does_not_supply_reads_as_an_uninstalled_one()
    {
        // CR-15 in one assertion: compatibility is `03`'s dependency check aimed at the
        // Environment's package set instead of at the machine. Two reasons for one meaning is
        // how the shell comes to describe the same Project as "missing PHP" against the
        // machine and as something else against the Environment.
        var (environments, packages) = Build();

        var environment = await Define(environments, "Empty");

        var compatibility = await environments.CanAssignAsync(
            environment.Id,
            [Requires("acme-runtime")]);

        var dependencies = await packages.VerifyDependenciesAsync(new DependencyCheckRequest
        {
            PackageId = Package("acme-database"),
            Requires = [Requires("acme-runtime")],
        });

        Assert.Equal(dependencies.Unmet[0].Reason, compatibility.Unmet[0].Reason);
    }

    [Fact]
    public async Task A_version_outside_the_range_reads_the_same_from_either_set()
    {
        // The other half of CR-15, and the half that would drift first: a bound is a rule
        // with edges, and two copies of it disagree about the edges long before they disagree
        // about the middle.
        var installed = new FakeInstalledPackageStore().With("acme-runtime", "8.3.0");
        var (environments, packages) = Build(installed);

        var environment = await Define(environments, "Current", Supplies("acme-runtime", "8.3.0"));

        var compatibility = await environments.CanAssignAsync(
            environment.Id,
            [Requires("acme-runtime", minimum: "8.4.0")]);

        var dependencies = await packages.VerifyDependenciesAsync(new DependencyCheckRequest
        {
            PackageId = Package("acme-database"),
            Requires = [Requires("acme-runtime", minimum: "8.4.0")],
        });

        Assert.Equal(dependencies.Unmet[0].Reason, compatibility.Unmet[0].Reason);
        Assert.Equal(dependencies.Unmet[0].InstalledVersions, compatibility.Unmet[0].InstalledVersions);
    }

    // ---- activation, refused while CR-46 is open (T-309) ----

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Activation_is_refused_while_CR46_is_open(bool activate)
    {
        // A refusal is visible; an assumption is not. The mechanism is decided — CR-3 answered
        // it, a registered Windows service — but an Environment supplies several Packages and
        // nothing states the start order, what is reported when the third of four fails, or
        // whether the two that started are stopped again. That is CR-46, and this is the shape
        // the operation pipeline used while CR-23 was open.
        var installed = new FakeInstalledPackageStore().With("acme-runtime", "8.3.0");
        var (environments, _) = Build(installed);

        var environment = await Define(environments, "Current", Supplies("acme-runtime", "8.3.0"));

        var result = activate
            ? await environments.ActivateAsync(environment.Id)
            : await environments.DeactivateAsync(environment.Id);

        Assert.False(result.IsSuccess);
        Assert.Contains(result.Problems, p => p.Code == "environment.activation_unavailable");
    }

    [Fact]
    public async Task A_refused_activation_changes_nothing()
    {
        // The part of a refusal a caller reading the returned result cannot see. An
        // activation that quietly recorded something, or that moved the reported status,
        // would be the assumption this refusal exists to avoid.
        var installed = new FakeInstalledPackageStore().With("acme-runtime", "8.3.0");
        var (environments, _) = Build(installed);

        var environment = await Define(environments, "Current", Supplies("acme-runtime", "8.3.0"));

        var before = await environments.StatusAsync(new EnvironmentStatusRequest
        {
            EnvironmentId = environment.Id,
        });

        await environments.ActivateAsync(environment.Id);
        await environments.DeactivateAsync(environment.Id);

        var after = await environments.StatusAsync(new EnvironmentStatusRequest
        {
            EnvironmentId = environment.Id,
        });

        Assert.Equal(before.Status, after.Status);
        Assert.Equal(environment, (await environments.GetAsync(environment.Id)).Value);
    }

    // ---- an identifier nothing answers to ----

    [Fact]
    public async Task An_unknown_identifier_is_a_reported_absence_when_the_environment_is_asked_for()
    {
        var (environments, _) = Build();

        var result = await environments.GetAsync(EnvironmentId.New());

        Assert.False(result.IsSuccess);
        Assert.NotEmpty(result.Problems);
        Assert.Null(result.Value);
    }

    [Fact]
    public async Task An_unknown_identifier_validates_as_invalid_and_says_why()
    {
        // Invalid rather than Incomplete: Incomplete would invite the user to install a
        // Package for an Environment that nothing holds, and the reason they actually need is
        // in the problem rather than in the state.
        var (environments, _) = Build();

        var report = await environments.ValidateAsync(EnvironmentId.New());

        Assert.Equal(EnvironmentStatus.Invalid, report.Status);
        Assert.NotEmpty(report.Problems);
    }

    [Fact]
    public async Task An_unknown_identifier_reports_a_status_rather_than_throwing()
    {
        var (environments, _) = Build();

        var report = await environments.StatusAsync(new EnvironmentStatusRequest
        {
            EnvironmentId = EnvironmentId.New(),
            ServiceStates = [Service("acme-runtime", running: true)],
        });

        // The observation cannot promote a missing Environment to Running. Validation runs
        // first, and there is nothing to validate.
        Assert.Equal(EnvironmentStatus.Invalid, report.Status);
    }

    [Fact]
    public async Task An_unknown_identifier_is_not_compatible_and_names_no_unmet_requirement()
    {
        // Listing every requirement as unmet would tell the user to add Packages to an
        // Environment that is not there — an action that cannot be carried out.
        var (environments, _) = Build();

        var report = await environments.CanAssignAsync(
            EnvironmentId.New(),
            [Requires("acme-runtime")]);

        Assert.False(report.IsCompatible);
        Assert.Empty(report.Unmet);
        Assert.NotEmpty(report.Problems);
    }

    /// <summary>
    /// An Environment store with no uniqueness constraint on what an Environment supplies.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <see cref="FakeEnvironmentStore"/> refuses a duplicate supply because
    /// <c>SqliteEnvironmentStore</c> refuses it, and that is right for every other test here.
    /// It also puts <see cref="EnvironmentStatus.Invalid"/> out of reach through the
    /// contract, and Invalid is a state `05` defines and this module has to report: a
    /// definition that reached storage before the constraint existed, or through a store
    /// that has not got one, still has to read as Invalid rather than as Ready. This double
    /// exists for that one question and answers nothing else.
    /// </para>
    /// <para>
    /// It is a store, not a workflow. The rule under test is the module's own — it does not
    /// borrow the store's refusal, and would report Invalid even against a store that
    /// happily accepted the definition.
    /// </para>
    /// </remarks>
    private sealed class StoreWithoutASuppliedPackageConstraint : IEnvironmentStore
    {
        private readonly List<DevelopmentEnvironment> _environments = [];

        /// <summary>The identity of the Environment the test arranged.</summary>
        public EnvironmentId Defined { get; private set; }

        public StoreWithoutASuppliedPackageConstraint With(string name, params SuppliedPackage[] supplies)
        {
            Defined = EnvironmentId.New();

            _environments.Add(new DevelopmentEnvironment
            {
                Id = Defined,
                Name = name,
                Supplies = supplies,
                CreatedAt = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero),
            });

            return this;
        }

        public Task<OperationResult<DevelopmentEnvironment>> GetAsync(
            EnvironmentId environmentId,
            CancellationToken cancellationToken = default)
        {
            var found = _environments.Find(environment => environment.Id == environmentId);

            return Task.FromResult(found is null
                ? OperationResult<DevelopmentEnvironment>.Failure(
                    Problem.Error("environment.not_found", detail: environmentId.Value))
                : OperationResult<DevelopmentEnvironment>.Success(found));
        }

        public Task<IReadOnlyList<DevelopmentEnvironment>> GetAllAsync(
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<DevelopmentEnvironment>>([.. _environments]);

        public Task<OperationResult> AddAsync(
            DevelopmentEnvironment environment,
            CancellationToken cancellationToken = default)
        {
            _environments.Add(environment);

            return Task.FromResult(OperationResult.Success());
        }

        public Task<OperationResult> RemoveAsync(
            EnvironmentId environmentId,
            CancellationToken cancellationToken = default)
        {
            _environments.RemoveAll(environment => environment.Id == environmentId);

            return Task.FromResult(OperationResult.Success());
        }
    }
}
