using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.PackageManager;
using DevServer.Core.Modules.PackageManager.Workflow;
using DevServer.Core.Modules.VersionManager.Workflow;
using DevServer.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DevServer.Tests.Modules;

/// <summary>
/// Verifies discovery, dependency verification and status reporting through the module's
/// published contract.
/// </summary>
public sealed class PackageManagerModuleTests
{
    private static PackageId Id(string value)
    {
        Assert.True(PackageId.TryCreate(value, out var id));
        return id.Value;
    }

    private static IPackageOperations Build(
        FakeEnvironmentProbe? probe = null,
        FakeInstalledPackageStore? store = null,
        FakeRestorePointService? restorePoints = null,
        FakeOperationHistory? history = null,
        FakeInstallationRemover? remover = null,
        FakeInstallationVerifier? verifier = null,
        FakeApprovalService? approval = null,
        FakeDeclaredDependencySource? declaredDependencies = null) =>
        new PackageManagerModule(
            new FakeStepExecutor(),
            approval ?? FakeApprovalService.Approving(),
            probe ?? new FakeEnvironmentProbe(),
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
            declaredDependencies ?? new FakeDeclaredDependencySource(),
            new FakeServiceRegistry(),
            new TestClock(),
            NullLogger<PackageManagerModule>.Instance);

    private static LocatedCandidate Candidate(string root, string source = "path") => new()
    {
        Root = root,
        ExecutablePath = Path.Combine(root, "tool.exe"),
        Source = source,
    };

    private static VersionProbe Probe() => new()
    {
        Executable = "tool.exe",
        Argument = "--version",
        Pattern = @"v(\d+\.\d+\.\d+)",
    };

    // ---- Discovery (CR-17) ----

    [Fact]
    public async Task Discovery_confirms_the_version_of_what_it_located()
    {
        var probe = new FakeEnvironmentProbe
        {
            Candidates = [Candidate(@"C:\tools\sample")],
            Versions = new Dictionary<string, string> { [@"C:\tools\sample"] = "1.4.0" },
        };

        var outcome = await Build(probe).DiscoverAsync(new DiscoveryRequest
        {
            PackageId = Id("sample"),
            Plan = new DiscoveryPlan(),
            VersionProbe = Probe(),
        });

        Assert.Single(outcome.Found);
        Assert.Equal("1.4.0", outcome.Found[0].Version);
    }

    [Fact]
    public async Task A_candidate_whose_version_cannot_be_confirmed_is_reported_not_guessed()
    {
        // §13.1 rule 3. A guessed version would let a Project resolve against something
        // nobody confirmed, and the developer would meet the mismatch as a bug in their
        // own project rather than as a message from this application.
        var probe = new FakeEnvironmentProbe { Candidates = [Candidate(@"C:\tools\sample")] };

        var outcome = await Build(probe).DiscoverAsync(new DiscoveryRequest
        {
            PackageId = Id("sample"),
            Plan = new DiscoveryPlan(),
            VersionProbe = Probe(),
        });

        Assert.Single(outcome.Found);
        Assert.Null(outcome.Found[0].Version);
        Assert.Contains(outcome.Problems, p => p.Code == "DiscoveryVersionUnknown");
    }

    [Fact]
    public async Task A_failing_probe_is_reported_rather_than_thrown()
    {
        // §13.1 rule 4: a failing detector does not abort the run, and the failure is
        // itself reported. A registry that cannot be read is a machine condition, not a
        // defect in this application.
        var probe = new FakeEnvironmentProbe
        {
            LocateThrows = new UnauthorizedAccessException("registry"),
        };

        var outcome = await Build(probe).DiscoverAsync(new DiscoveryRequest
        {
            PackageId = Id("sample"),
            Plan = new DiscoveryPlan(),
        });

        Assert.Empty(outcome.Found);
        Assert.Contains(outcome.Problems, p => p.Code == "DiscoveryProbeFailed");
    }

    [Fact]
    public async Task Discovery_reports_which_source_found_each_candidate()
    {
        // The user needs to know whether this came from their PATH or from a folder the
        // application guessed at, because that decides whether they trust it.
        var probe = new FakeEnvironmentProbe
        {
            Candidates = [Candidate(@"C:\a", "path"), Candidate(@"C:\b", "registry")],
        };

        var outcome = await Build(probe).DiscoverAsync(new DiscoveryRequest
        {
            PackageId = Id("sample"),
            Plan = new DiscoveryPlan(),
        });

        Assert.Equal(["path", "registry"], outcome.Found.Select(f => f.Source));
    }

    // ---- Dependency verification (T-210) ----

    private static DependencyCheckRequest Check(
        PackageRequirement[] requires,
        PackageConflict[]? conflicts = null) => new()
        {
            PackageId = Id("sample"),
            Requires = requires,
            ConflictsWith = conflicts ?? [],
        };

    [Fact]
    public async Task A_satisfied_requirement_reports_nothing()
    {
        var store = new FakeInstalledPackageStore().With("runtime", "8.3.0");

        var report = await Build(store: store).VerifyDependenciesAsync(
            Check([new PackageRequirement { PackageId = Id("runtime"), Minimum = "8.0.0" }]));

        Assert.True(report.IsSatisfied);
    }

    [Fact]
    public async Task A_missing_dependency_is_reported_as_missing_not_as_the_wrong_version()
    {
        // The two demand different next actions from the user, and a report that
        // conflated them would send them round a loop.
        var report = await Build().VerifyDependenciesAsync(
            Check([new PackageRequirement { PackageId = Id("runtime") }]));

        Assert.False(report.IsSatisfied);
        Assert.Equal(UnmetReason.NotInstalled, report.Unmet[0].Reason);
    }

    [Fact]
    public async Task An_installed_dependency_below_the_minimum_is_out_of_range()
    {
        var store = new FakeInstalledPackageStore().With("runtime", "7.4.0");

        var report = await Build(store: store).VerifyDependenciesAsync(
            Check([new PackageRequirement { PackageId = Id("runtime"), Minimum = "8.0.0" }]));

        Assert.Equal(UnmetReason.VersionOutOfRange, report.Unmet[0].Reason);
        Assert.Equal(["7.4.0"], report.Unmet[0].InstalledVersions);
    }

    [Fact]
    public async Task A_range_is_inclusive_at_both_ends()
    {
        var store = new FakeInstalledPackageStore().With("runtime", "8.0.0").With("runtime", "9.0.0");

        var report = await Build(store: store).VerifyDependenciesAsync(
            Check([new PackageRequirement
            {
                PackageId = Id("runtime"),
                Minimum = "8.0.0",
                Maximum = "9.0.0",
            }]));

        Assert.True(report.IsSatisfied);
    }

    [Fact]
    public async Task Any_installed_version_inside_the_range_satisfies_it()
    {
        // A developer with three versions installed satisfies a requirement if one of
        // them fits. Requiring the newest to fit would fail on a machine that is more
        // equipped than the minimum, which is the wrong direction to be strict in.
        var store = new FakeInstalledPackageStore()
            .With("runtime", "7.0.0")
            .With("runtime", "8.3.0")
            .With("runtime", "9.9.9");

        var report = await Build(store: store).VerifyDependenciesAsync(
            Check([new PackageRequirement
            {
                PackageId = Id("runtime"),
                Minimum = "8.0.0",
                Maximum = "8.9.9",
            }]));

        Assert.True(report.IsSatisfied);
    }

    [Fact]
    public async Task A_declared_conflict_only_matters_when_the_other_package_is_present()
    {
        // Warning about an incompatibility the user is not in would train them to ignore
        // the warning that matters.
        var conflict = new PackageConflict { PackageId = Id("other"), ReasonCode = "PortClash" };

        var absent = await Build().VerifyDependenciesAsync(Check([], [conflict]));
        Assert.True(absent.IsSatisfied);

        var present = await Build(store: new FakeInstalledPackageStore().With("other", "1.0.0"))
            .VerifyDependenciesAsync(Check([], [conflict]));

        Assert.False(present.IsSatisfied);
        Assert.Equal("PortClash", present.Conflicts[0].ReasonCode);
    }

    // ---- Own dependency verification (T-210) ----
    //
    // VerifyDependenciesAsync above takes the request as given; these compose it from a
    // Package's own declaration first (IDeclaredDependencySource), which is the half
    // InstallAsync's pre-approval check actually calls. apache/php is the real shape this
    // guards -- DeclaredDependencySourceTests proves the shipped declaration projects the
    // same way; this proves the module composes that answer with what is installed.

    [Fact]
    public async Task A_declared_dependency_that_is_installed_is_satisfied()
    {
        var declared = new FakeDeclaredDependencySource()
            .Declaring(Id("apache"), requires: [new PackageRequirement { PackageId = Id("php") }]);
        var store = new FakeInstalledPackageStore().With("php", "8.3.0");

        var result = await Build(store: store, declaredDependencies: declared)
            .VerifyOwnDependenciesAsync(Id("apache"));

        Assert.True(result.Value is { IsSatisfied: true });
    }

    [Fact]
    public async Task A_declared_dependency_that_is_not_installed_is_reported_unmet()
    {
        var declared = new FakeDeclaredDependencySource()
            .Declaring(Id("apache"), requires: [new PackageRequirement { PackageId = Id("php") }]);

        var result = await Build(declaredDependencies: declared).VerifyOwnDependenciesAsync(Id("apache"));

        Assert.True(result.IsSuccess);
        var report = result.Value!;
        Assert.False(report.IsSatisfied);
        Assert.Equal(UnmetReason.NotInstalled, report.Unmet[0].Reason);
        Assert.Equal("php", report.Unmet[0].Requirement.PackageId.Value);
    }

    [Fact]
    public async Task A_package_with_no_declared_dependencies_is_always_satisfied()
    {
        var result = await Build().VerifyOwnDependenciesAsync(Id("standalone"));

        Assert.True(result.Value is { IsSatisfied: true });
    }

    // ---- Status reporting (T-212) ----

    [Fact]
    public async Task A_package_that_was_never_installed_is_available_not_removed()
    {
        // Removed is a recorded outcome (`03`). Reporting it for something never
        // installed would invent history the store does not contain.
        var status = await Build().StatusAsync(Id("sample"));

        Assert.Equal(PackageState.Available, status.State);
        Assert.Null(status.ResolvedVersion);
        Assert.Empty(status.InstalledVersions);
    }

    [Fact]
    public async Task Status_reports_the_resolved_version_and_every_installed_one()
    {
        var store = new FakeInstalledPackageStore()
            .With("sample", "1.0.0")
            .With("sample", "1.2.0");

        var status = await Build(store: store).StatusAsync(Id("sample"));

        Assert.Equal(PackageState.Ready, status.State);
        Assert.Equal("1.2.0", status.ResolvedVersion);
        Assert.Equal(["1.2.0", "1.0.0"], status.InstalledVersions);
    }

    [Fact]
    public async Task Status_never_claims_running()
    {
        // This module knows what is installed, not what is executing. Running belongs to
        // the Service Manager in Phase 3, and claiming it here would report a state
        // nothing had observed.
        var store = new FakeInstalledPackageStore().With("sample", "1.0.0");

        var status = await Build(store: store).StatusAsync(Id("sample"));

        Assert.NotEqual(PackageState.Running, status.State);
    }
}
