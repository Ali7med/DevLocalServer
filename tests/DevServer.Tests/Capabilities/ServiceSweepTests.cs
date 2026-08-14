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

namespace DevServer.Tests.Capabilities;

/// <summary>
/// One sweep over the services an Environment supplies: the order, the containment, and the
/// four lists it is reported as.
/// </summary>
/// <remarks>
/// <para>
/// Driven through <see cref="IEnvironmentOperations"/>, because the sweep is internal to the
/// Core and reaching past that boundary would be a test that stops protecting it — the reason
/// <c>OperationPipelineTests</c> states for testing the pipeline through its module. The
/// Project Manager runs the identical sweep for a different requester, so what holds here holds
/// for a Project's start by construction rather than by a second suite agreeing.
/// </para>
/// <para>
/// What <c>EnvironmentTests</c> already covers — the derived order, the reverse order, a
/// contained failure — is not repeated here. What is here is the reporting the caller depends
/// on and the cases a well-formed catalog never produces: a cycle, a requirement pointing
/// outside the Environment, and a declaration that cannot be read at all. Those three are
/// exactly where an activation would hang or reorder itself, and none of them is reachable by
/// arranging a correct Environment.
/// </para>
/// </remarks>
public sealed class ServiceSweepTests
{
    private static PackageId Package(string id)
    {
        Assert.True(PackageId.TryCreate(id, out var parsed));
        return parsed.Value;
    }

    private static PackageRequirement Requires(string id) => new() { PackageId = Package(id) };

    /// <summary>What each supplied Package declares it requires.</summary>
    private static FakeDeclaredDependencySource Declaring(
        params (string Package, string[] Requires)[] declarations)
    {
        var dependencies = new FakeDeclaredDependencySource();

        foreach (var (package, requires) in declarations)
        {
            IReadOnlyList<PackageRequirement> required = [.. requires.Select(Requires)];

            dependencies.Declaring(Package(package), required);
        }

        return dependencies;
    }

    /// <summary>
    /// The Environment Manager over doubles, with the real Package Manager beneath it.
    /// </summary>
    /// <remarks>
    /// The Package Manager is the real module for the reason <c>EnvironmentTests</c> gives: an
    /// activation validates first, and a double answering "is this installed" would let this
    /// suite agree with an implementation of `03`'s rule that does not exist.
    /// </remarks>
    private static IEnvironmentOperations Build(
        FakeInstalledPackageStore installed,
        ISuppliedServiceControl services,
        IDeclaredDependencySource dependencies)
    {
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

        return new EnvironmentManagerModule(
            new FakeEnvironmentStore(),
            packages,
            services,
            dependencies,
            new TestClock(),
            NullLogger<EnvironmentManagerModule>.Instance);
    }

    /// <summary>
    /// Defines an Environment supplying exactly these Packages, each of them installed.
    /// </summary>
    /// <remarks>
    /// Installed, because an activation refuses anything that is not <c>Ready</c> and every
    /// case below is about what the sweep does — not about validation refusing before it runs.
    /// The order the Packages are stated in is the arrangement, so it is passed through
    /// untouched.
    /// </remarks>
    private static async Task<(IEnvironmentOperations Environments, DevelopmentEnvironment Defined)>
        Environments(
            IDeclaredDependencySource dependencies,
            ISuppliedServiceControl services,
            params (string Package, string Version)[] supplies)
    {
        var installed = new FakeInstalledPackageStore();

        foreach (var (package, version) in supplies)
        {
            installed.With(package, version);
        }

        var environments = Build(installed, services, dependencies);

        var created = await environments.CreateAsync(new CreateEnvironmentRequest
        {
            Name = "Current",
            Supplies =
            [
                .. supplies.Select(supplied => new SuppliedPackage
                {
                    PackageId = Package(supplied.Package),
                    Version = supplied.Version,
                }),
            ],
        });

        Assert.True(created.IsSuccess);
        Assert.NotNull(created.Value);

        return (environments, created.Value!);
    }

    /// <summary>
    /// The chain CR-46 is argued on: a database, a runtime that requires it, a web server that
    /// requires the runtime — stated in the reverse of the order it has to start in.
    /// </summary>
    private static FakeDeclaredDependencySource Chain() =>
        Declaring(
            ("acme-runtime", ["acme-database"]),
            ("acme-web", ["acme-runtime"]));

    private static (string Package, string Version)[] Supplied() =>
        [("acme-web", "2.0.0"), ("acme-runtime", "8.3.0"), ("acme-database", "1.0.0")];

    // ---- what the sweep is reported as (`07`, Rule 13) ----

    [Fact]
    public async Task An_environment_that_supplies_nothing_activates_without_asking_for_anything()
    {
        // A sweep over nothing succeeds. An Environment supplying no Package is a definition
        // `05` allows the user to create, and failing an operation on it would be this
        // application objecting to something it permitted.
        var services = new FakeSuppliedServiceControl();

        var (environments, defined) = await Environments(Declaring(), services);

        var result = await environments.ActivateAsync(defined.Id);

        Assert.True(result.IsSuccess);
        Assert.Empty(services.Operations);
    }

    [Fact]
    public async Task A_contained_failure_is_partial_and_says_how_far_the_activation_got()
    {
        // Rule 13: a state-modifying operation must be able to describe how far it got, and
        // after CR-46(b) "how far" is no longer a prefix — the database is running, the runtime
        // is not, and the web server was never attempted. Reported as a plain failure, the user
        // would have no way to know a database was left up.
        var services = new FakeSuppliedServiceControl().RefusingStart(Package("acme-runtime"));

        var (environments, defined) = await Environments(Chain(), services, Supplied());

        var result = await environments.ActivateAsync(defined.Id);

        Assert.True(result.IsPartial);
        Assert.Equal(["acme-database"], result.CompletedSteps);
        Assert.Equal(["acme-runtime", "acme-web"], result.IncompleteSteps);
        Assert.Equal(["acme-database", "acme-runtime"], services.Started);
    }

    [Fact]
    public async Task What_was_skipped_is_reported_as_a_warning_and_only_the_refusal_as_an_error()
    {
        // Nothing went wrong with the web server. Reporting the consequences of one failure as
        // errors too would tell the user that two things are broken when one is, and the one
        // they can act on would be the harder of the two to find.
        var services = new FakeSuppliedServiceControl().RefusingStart(Package("acme-runtime"));

        var (environments, defined) = await Environments(Chain(), services, Supplied());

        var result = await environments.ActivateAsync(defined.Id);

        var failed = Assert.Single(
            result.Problems,
            problem => problem.Code == ProblemCodes.EnvironmentActivationFailed);

        var skipped = Assert.Single(
            result.Problems,
            problem => problem.Code == ProblemCodes.EnvironmentActivationSkipped);

        Assert.Equal(ProblemSeverity.Error, failed.Severity);
        Assert.Equal("acme-runtime", failed.Detail);

        Assert.Equal(ProblemSeverity.Warning, skipped.Severity);
        Assert.Equal("acme-web", skipped.Detail);
    }

    [Fact]
    public async Task An_activation_where_nothing_started_is_a_failure_rather_than_a_partial_result()
    {
        // A partial result with an empty completed list would report "some of it worked" about
        // an activation where none of it did — and Partial is the status that tells a caller
        // the environment may have been left half-changed.
        var services = new FakeSuppliedServiceControl().RefusingStart(Package("acme-database"));

        var (environments, defined) = await Environments(Chain(), services, Supplied());

        var result = await environments.ActivateAsync(defined.Id);

        Assert.False(result.IsSuccess);
        Assert.False(result.IsPartial);
        Assert.Empty(result.CompletedSteps);

        // The database was attempted and nothing after it: both of the others reach the failure
        // through the declarations, so neither was going to work.
        Assert.Equal(["acme-database"], services.Started);
    }

    // ---- catalogs that are not well formed, which the sweep still has to survive ----

    [Fact]
    public async Task A_service_that_had_started_before_its_dependency_failed_is_stopped_again()
    {
        // Reachable only through a declaration that is already wrong — here a cycle, and an
        // unreadable declaration does it too — which is exactly why the sweep may not treat it
        // as impossible. A database left running against a runtime that never came up is the
        // half-started state the containment exists to prevent, and it would be reported as a
        // success of the database's own.
        var services = new FakeSuppliedServiceControl().RefusingStart(Package("acme-runtime"));

        var cycle = Declaring(
            ("acme-database", ["acme-runtime"]),
            ("acme-runtime", ["acme-database"]));

        var (environments, defined) = await Environments(
            cycle,
            services,
            ("acme-database", "1.0.0"),
            ("acme-runtime", "8.3.0"));

        var result = await environments.ActivateAsync(defined.Id);

        // It did not hang, which is the first thing a cycle threatens.
        Assert.False(result.IsSuccess);
        Assert.Equal(["acme-database", "acme-runtime"], services.Started);
        Assert.Equal(["acme-database"], services.Stopped);

        var stopped = Assert.Single(
            result.Problems,
            problem => problem.Code == ProblemCodes.EnvironmentActivationStopped);

        Assert.Equal(ProblemSeverity.Warning, stopped.Severity);
        Assert.Equal("acme-database", stopped.Detail);
    }

    [Fact]
    public async Task A_requirement_on_a_package_the_environment_does_not_supply_does_not_reorder_the_rest()
    {
        // Only edges between supplied Packages order anything. Whether acme-absent is installed
        // is EnvironmentValidator's question, and treating the requirement as an edge here would
        // let a Package nobody supplied push the web server behind two it has nothing to do with.
        var services = new FakeSuppliedServiceControl();

        var (environments, defined) = await Environments(
            Declaring(("acme-web", ["acme-absent"])),
            services,
            Supplied());

        var result = await environments.ActivateAsync(defined.Id);

        Assert.True(result.IsSuccess);
        Assert.Equal(["acme-web", "acme-runtime", "acme-database"], services.Started);
    }

    [Fact]
    public async Task A_declaration_that_cannot_be_read_leaves_the_environments_own_order_standing()
    {
        // A catalog defect is not an Environment the user may not activate: there is no repair
        // they could carry out, and refusing would be this application blaming them for shipped
        // content. So the Packages fall back to the position they were supplied in — the same
        // tie-break CR-46(a) already names for a Package that declares nothing.
        var services = new FakeSuppliedServiceControl();

        var (environments, defined) = await Environments(
            new UnreadableDeclarations(),
            services,
            Supplied());

        var result = await environments.ActivateAsync(defined.Id);

        Assert.True(result.IsSuccess);
        Assert.Equal(["acme-web", "acme-runtime", "acme-database"], services.Started);
    }

    // ---- stopping ----

    [Fact]
    public async Task A_deactivation_carries_on_past_a_service_that_would_not_stop()
    {
        // Nothing is contained on the way down. Leaving the database running because the runtime
        // above it would not stop is the opposite of what the user asked for, and unlike a start
        // there is no state a later stop could corrupt. It is still partial: one service is up
        // that the user asked to be down, and Rule 13 requires that to be visible.
        var services = new FakeSuppliedServiceControl().RefusingStop(Package("acme-runtime"));

        var (environments, defined) = await Environments(Chain(), services, Supplied());

        var result = await environments.DeactivateAsync(defined.Id);

        Assert.Equal(["acme-web", "acme-runtime", "acme-database"], services.Stopped);
        Assert.True(result.IsPartial);
        Assert.Equal(["acme-runtime"], result.IncompleteSteps);
        Assert.Contains(result.Problems, problem => problem.Code == ProblemCodes.EnvironmentDeactivationFailed);
    }

    /// <summary>A declaration source that can answer nothing at all.</summary>
    /// <remarks>
    /// Local to this file rather than added to <c>Support</c>, and distinct from
    /// <see cref="FakeDeclaredDependencySource"/> in the one way that matters here: that double
    /// answers "nothing declared" successfully, which is a Package with no requirements. This
    /// answers "this application cannot say", which is a catalog that could not be read — and
    /// the two lead somewhere different for every caller that has to decide what to do next.
    /// </remarks>
    private sealed class UnreadableDeclarations : IDeclaredDependencySource
    {
        public OperationResult<DeclaredDependencies> Own(PackageId packageId) =>
            OperationResult<DeclaredDependencies>.Failure(Problem.Error(
                ProblemCodes.DeclarationMalformed,
                component: nameof(UnreadableDeclarations),
                detail: packageId.Value));
    }
}
