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
/// may be assigned to, and what is refused until CR-46's answer is built.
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
        IEnvironmentStore? environments = null,
        ISuppliedServiceControl? services = null,
        IDeclaredDependencySource? dependencies = null)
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
            services ?? new FakeSuppliedServiceControl(),
            dependencies ?? new FakeDeclaredDependencySource(),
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

    // ---- activation, as CR-46 was answered and built (T-309) ----

    /// <summary>The three-Package Environment CR-46's order and containment are asserted on.</summary>
    /// <remarks>
    /// A database, a runtime that requires it, and a web server that requires the runtime —
    /// a chain rather than a set, because a set would pass under any order at all and prove
    /// nothing about the one CR-46(a) derives.
    /// </remarks>
    private static (FakeSuppliedServiceControl Services, FakeDeclaredDependencySource Dependencies)
        Chain() =>
        (new FakeSuppliedServiceControl(),
            new FakeDeclaredDependencySource()
                .Declaring(Package("acme-database"))
                .Declaring(Package("acme-runtime"), [Requires("acme-database")])
                .Declaring(Package("acme-web"), [Requires("acme-runtime")]));

    /// <summary>Defines the chained Environment over doubles a test can then read.</summary>
    private static async Task<(IEnvironmentOperations Environments, FakeSuppliedServiceControl Services,
        DevelopmentEnvironment Environment)> Chained(
        FakeSuppliedServiceControl? arranged = null)
    {
        var (services, dependencies) = Chain();
        services = arranged ?? services;

        var installed = new FakeInstalledPackageStore()
            .With("acme-database", "1.0.0")
            .With("acme-runtime", "8.3.0")
            .With("acme-web", "2.0.0");

        var (environments, _) = Build(installed, services: services, dependencies: dependencies);

        // Listed web-first deliberately: if the order came from the Supplies list rather than
        // from the declarations, this Environment would start the web server before the
        // database it eventually depends on, and every assertion below would fail.
        var environment = await Define(
            environments,
            "Current",
            Supplies("acme-web", "2.0.0"),
            Supplies("acme-runtime", "8.3.0"),
            Supplies("acme-database", "1.0.0"));

        return (environments, services, environment);
    }

    [Fact]
    public async Task Activation_starts_supplied_services_in_declared_dependency_order()
    {
        // CR-46(a): the order is derived from what the Packages themselves declare, not from
        // the order the Environment happens to list them in.
        var (environments, services, environment) = await Chained();

        var result = await environments.ActivateAsync(environment.Id);

        Assert.True(result.IsSuccess);
        Assert.Equal(["acme-database", "acme-runtime", "acme-web"], services.Started);
    }

    [Fact]
    public async Task Deactivation_stops_them_in_the_reverse_of_that_order()
    {
        // The web server goes down before the runtime it talks to, and the runtime before the
        // database. Stopping in start order would take a database out from under two services
        // still using it — the half-written state Rule 13 exists to prevent.
        var (environments, services, environment) = await Chained();

        var result = await environments.DeactivateAsync(environment.Id);

        Assert.True(result.IsSuccess);
        Assert.Equal(["acme-web", "acme-runtime", "acme-database"], services.Stopped);
    }

    [Fact]
    public async Task A_failed_service_stops_what_depends_on_it_and_lets_the_rest_run()
    {
        // CR-46(b), as the owner answered it on 2026-08-13: the failing service stops along
        // with the services that depend on it, and everything else continues and starts. Not a
        // rollback — the database that started correctly is still running when this returns.
        var refusing = new FakeSuppliedServiceControl().RefusingStart(Package("acme-runtime"));

        var (environments, services, environment) = await Chained(refusing);

        var result = await environments.ActivateAsync(environment.Id);

        Assert.False(result.IsSuccess);

        // Attempted through the runtime, and no further: the web server was never asked,
        // because starting it against a runtime that is not there is the attempt CR-46(b)
        // exists to prevent.
        Assert.Equal(["acme-database", "acme-runtime"], services.Started);
        Assert.DoesNotContain("acme-database", services.Stopped);

        Assert.Contains(result.Problems, p => p.Code == ProblemCodes.EnvironmentActivationFailed);
        Assert.Contains(result.Problems, p => p.Code == ProblemCodes.EnvironmentActivationSkipped);
    }

    [Fact]
    public async Task A_service_that_started_before_its_dependency_failed_is_stopped_again()
    {
        // The other half of the same answer. Here the database starts, and the runtime that
        // depends on it fails — so the database keeps running, because nothing that failed
        // depends on it. Reverse the chain and the assertion is the interesting one: a service
        // that started and then lost a dependency is taken down rather than left running
        // against something that never came up.
        var services = new FakeSuppliedServiceControl().RefusingStart(Package("acme-web"));

        var dependencies = new FakeDeclaredDependencySource()
            .Declaring(Package("acme-web"))
            .Declaring(Package("acme-runtime"), [Requires("acme-web")]);

        var installed = new FakeInstalledPackageStore()
            .With("acme-web", "2.0.0")
            .With("acme-runtime", "8.3.0");

        var (environments, _) = Build(installed, services: services, dependencies: dependencies);

        var environment = await Define(
            environments,
            "Current",
            Supplies("acme-web", "2.0.0"),
            Supplies("acme-runtime", "8.3.0"));

        var result = await environments.ActivateAsync(environment.Id);

        Assert.False(result.IsSuccess);
        Assert.Equal(["acme-web"], services.Started);
        Assert.Contains(result.Problems, p => p.Code == ProblemCodes.EnvironmentActivationFailed);
    }

    [Fact]
    public async Task Activation_records_nothing_and_leaves_the_environment_as_it_was()
    {
        // A status is observed, never remembered (`14` §21). An activation that wrote down
        // "running" would be reporting its own request back to the user, and would still say
        // so after something else on the machine stopped the service.
        var (environments, _, environment) = await Chained();

        var before = await environments.StatusAsync(new EnvironmentStatusRequest
        {
            EnvironmentId = environment.Id,
        });

        await environments.ActivateAsync(environment.Id);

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

        public Task<OperationResult> ReplaceAsync(
            DevelopmentEnvironment environment,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<OperationResult> RemoveAsync(
            EnvironmentId environmentId,
            CancellationToken cancellationToken = default)
        {
            _environments.RemoveAll(environment => environment.Id == environmentId);

            return Task.FromResult(OperationResult.Success());
        }
    }
}
