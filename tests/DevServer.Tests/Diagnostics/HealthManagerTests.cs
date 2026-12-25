using DevServer.Core.Abstractions;
using DevServer.Core.Capabilities;
using DevServer.Core.Domain;
using DevServer.Core.Modules.HealthManager;
using DevServer.Core.Modules.HealthManager.Workflow;
using DevServer.Core.Modules.ServiceManager;
using DevServer.Core.Modules.VersionManager.Workflow;
using DevServer.Core.Results;
using DevServer.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DevServer.Tests.Diagnostics;

/// <summary>
/// The Health Manager, `07` and `14` §13.1–13.2.
/// </summary>
/// <remarks>
/// The behaviours worth holding are the ones a later simplification would quietly take
/// away: that a category nobody looked at is never reported as clean, that one failing rule
/// does not cost the other four, and that detection changes nothing.
/// </remarks>
public sealed class HealthManagerTests
{
    private const string Root = @"C:\packages\alpha\1.0.0";

    /// <summary>The revision <see cref="FakeInstalledPackageStore"/> records against.</summary>
    private const string RecordedRevision = "1";

    private static PackageId Id(string value)
    {
        Assert.True(PackageId.TryCreate(value, out var id));
        return id!.Value;
    }

    private static PackageConfiguration Configuration(
        string packageId = "alpha",
        string version = "1.0.0",
        string revision = RecordedRevision) =>
        new()
        {
            PackageId = Id(packageId),
            Version = version,
            Values = new Dictionary<string, string> { ["port"] = "3306" },
            DeclarationRevision = revision,
        };

    /// <summary>The record <see cref="FakeInstalledPackageStore.With"/> builds for "alpha" 1.0.0.</summary>
    /// <remarks>
    /// Built directly rather than read back from the store: a <c>ServiceSubject</c> needs
    /// the record itself, and reading it back through the store's own async contract for a
    /// value this file already knows would only add an await with nothing to verify.
    /// </remarks>
    private static InstallationRecord Record() => new()
    {
        PackageId = Id("alpha"),
        Version = "1.0.0",
        InstallRoot = Root,
        DeclarationRevision = RecordedRevision,
        InstalledAt = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero),
        CreatedPaths = [],
    };

    /// <summary>One installed Package whose configuration reads cleanly.</summary>
    private static (FakeInstalledPackageStore Installed, FakePackageConfigurationStore Configuration) Healthy()
    {
        var installed = new FakeInstalledPackageStore().With("alpha", "1.0.0", Root);
        var configuration = new FakePackageConfigurationStore().With(Configuration(), Root);

        return (installed, configuration);
    }

    private static IHealthMonitor Monitor(
        IInstalledPackageStore? installed = null,
        FakeInstallationVerifier? verifier = null,
        IPackageConfigurationStore? configuration = null,
        FakeServiceEndpointSource? endpoints = null,
        FakePortProbe? ports = null,
        IServiceOperations? services = null) =>
        Monitor(installed ?? new FakeInstalledPackageStore(), verifier, configuration, endpoints, ports, services, new TestClock());

    private static HealthManagerModule Monitor(
        IInstalledPackageStore installed,
        FakeInstallationVerifier? verifier,
        IPackageConfigurationStore? configuration,
        FakeServiceEndpointSource? endpoints,
        FakePortProbe? ports,
        IServiceOperations? services,
        TestClock clock) =>
        new(
            installed,
            new InstalledServices(
                new FakePackageIndexSource(),
                new VersionManagerModule(installed, new FakeDeclaredRequirementSource(), new FakeUserPathRegistry()),
                configuration ?? new FakePackageConfigurationStore()),
            verifier ?? new FakeInstallationVerifier(),
            endpoints ?? new FakeServiceEndpointSource(),
            ports ?? new FakePortProbe(),
            services ?? new FakeServiceOperations(),
            clock,
            NullLogger<HealthManagerModule>.Instance);

    // ---------------------------------------------------------------------------------
    // What a run reports about itself.
    // ---------------------------------------------------------------------------------

    [Fact]
    public async Task A_run_with_nothing_installed_is_not_reported_as_clean()
    {
        // The heart of §13.1 rule 3. Four categories genuinely found nothing — Unavailable
        // Service among them now that it runs for real (T-501) — and one was never looked
        // at. Calling that "clean" would tell a developer their projects are healthy on the
        // strength of nothing having examined them.
        var report = await Monitor().RunAsync();

        Assert.Empty(report.Findings);
        Assert.Single(report.NotAssessed);
        Assert.False(report.IsClean);
    }

    [Fact]
    public async Task The_category_without_a_subject_names_why_it_was_not_assessed()
    {
        var report = await Monitor().RunAsync();

        Assert.Contains(report.NotAssessed, c =>
            c.Category == DiagnosticCategory.MissingProjectDependency &&
            c.ReasonCode == ProblemCodes.DiagnosticProjectSystemUnavailable);
    }

    [Fact]
    public async Task One_category_can_be_run_on_its_own()
    {
        // What verification depends on (§13.4): a repair is checked by re-running the rule
        // that produced the finding, which requires the rule to be runnable alone.
        var (installed, configuration) = Healthy();
        var verifier = new FakeInstallationVerifier { Missing = ["bin/alpha.exe"] };

        var report = await Monitor(installed, verifier, configuration)
            .RunAsync(DiagnosticCategory.MissingPackage);

        Assert.Single(report.Findings);
        Assert.Empty(report.NotAssessed);
    }

    // ---------------------------------------------------------------------------------
    // Missing Packages.
    // ---------------------------------------------------------------------------------

    [Fact]
    public async Task An_installation_missing_recorded_files_is_an_error_with_a_repair()
    {
        var (installed, configuration) = Healthy();
        var verifier = new FakeInstallationVerifier { Missing = ["bin/alpha.exe"] };

        var report = await Monitor(installed, verifier, configuration).RunAsync();

        var finding = Assert.Single(report.Findings, f => f.Category == DiagnosticCategory.MissingPackage);

        Assert.Equal(ProblemCodes.DiagnosticInstallationFilesMissing, finding.Code);
        Assert.Equal(ProblemSeverity.Error, finding.Severity);
        Assert.Equal("alpha", finding.Component);
        Assert.Equal(RepairAction.RepairInstallation, finding.Repair!.Action);
        Assert.Equal("1.0.0", finding.Repair.Version);
    }

    [Fact]
    public async Task An_intact_installation_produces_no_finding()
    {
        var (installed, configuration) = Healthy();

        var report = await Monitor(installed, configuration: configuration).RunAsync();

        Assert.Empty(report.Findings);
    }

    // ---------------------------------------------------------------------------------
    // Invalid Configuration.
    // ---------------------------------------------------------------------------------

    [Fact]
    public async Task Unreadable_configuration_is_an_error_whose_repair_resets_it()
    {
        var installed = new FakeInstalledPackageStore().With("alpha", "1.0.0", Root);
        var configuration = new FakePackageConfigurationStore { FailReads = true };

        var report = await Monitor(installed, configuration: configuration).RunAsync();

        var finding = Assert.Single(report.Findings, f => f.Category == DiagnosticCategory.InvalidConfiguration);

        Assert.Equal(ProblemCodes.DiagnosticConfigurationUnreadable, finding.Code);
        Assert.Equal(ProblemSeverity.Error, finding.Severity);
        Assert.Equal(RepairAction.ResetPackageConfiguration, finding.Repair!.Action);
    }

    [Fact]
    public async Task An_absent_configuration_is_reported_the_same_way()
    {
        // Nothing arranged, so the store reports it missing. An installation whose
        // configuration has gone is damaged (`07`) — answering with defaults instead would
        // repair it silently and leave no trace anything was wrong.
        var installed = new FakeInstalledPackageStore().With("alpha", "1.0.0", Root);

        var report = await Monitor(installed).RunAsync();

        Assert.Contains(
            report.Findings,
            f => f.Code == ProblemCodes.DiagnosticConfigurationUnreadable);
    }

    [Fact]
    public async Task A_configuration_from_an_older_revision_is_a_warning_with_no_repair()
    {
        // Deliberately unrepairable. The file works and the values are the developer's; an
        // action here would overwrite settings that are doing their job because a revision
        // string moved.
        var installed = new FakeInstalledPackageStore().With("alpha", "1.0.0", Root);
        var configuration = new FakePackageConfigurationStore()
            .With(Configuration(revision: "0"), Root);

        var report = await Monitor(installed, configuration: configuration).RunAsync();

        var finding = Assert.Single(report.Findings, f => f.Category == DiagnosticCategory.InvalidConfiguration);

        Assert.Equal(ProblemCodes.DiagnosticConfigurationRevisionChanged, finding.Code);
        Assert.Equal(ProblemSeverity.Warning, finding.Severity);
        Assert.Null(finding.Repair);
    }

    // ---------------------------------------------------------------------------------
    // Port conflicts.
    // ---------------------------------------------------------------------------------

    [Fact]
    public async Task A_port_that_is_held_is_reported_as_a_warning_with_no_repair()
    {
        var (installed, configuration) = Healthy();
        var endpoints = new FakeServiceEndpointSource { Ports = [3306] };
        var ports = new FakePortProbe { InUse = [3306] };

        var report = await Monitor(installed, configuration: configuration, endpoints: endpoints, ports: ports)
            .RunAsync();

        var finding = Assert.Single(report.Findings, f => f.Category == DiagnosticCategory.PortConflict);

        Assert.Equal(ProblemCodes.DiagnosticPortInUse, finding.Code);

        // A held port is an ordinary state of a working machine — often the developer's own
        // server. Grading it an error would make a healthy environment look broken.
        Assert.Equal(ProblemSeverity.Warning, finding.Severity);
        Assert.Null(finding.Repair);
    }

    [Theory]
    [InlineData(ServiceRunState.Running, 0)]
    [InlineData(ServiceRunState.Stopped, 1)]
    public async Task A_server_that_holds_its_own_port_is_no_conflict(ServiceRunState state, int findings)
    {
        // Every healthy server was reported, with a button that would have moved it to another port.
        var (installed, configuration) = Healthy();
        var endpoints = new FakeServiceEndpointSource { Ports = [3306] };
        var ports = new FakePortProbe { InUse = [3306] };
        var services = new FakeServiceOperations().Declaring(Record(), state);

        var report = await Monitor(installed, configuration: configuration, endpoints: endpoints, ports: ports, services: services).RunAsync();

        Assert.Equal(findings, report.Findings.Count(finding => finding.Category == DiagnosticCategory.PortConflict));
    }

    [Fact]
    public async Task A_free_port_produces_no_finding()
    {
        var (installed, configuration) = Healthy();
        var endpoints = new FakeServiceEndpointSource { Ports = [3306] };

        var report = await Monitor(installed, configuration: configuration, endpoints: endpoints)
            .RunAsync();

        Assert.DoesNotContain(report.Findings, f => f.Category == DiagnosticCategory.PortConflict);
    }

    [Fact]
    public async Task Two_installations_declaring_one_port_report_one_conflict()
    {
        // One port on the machine is one problem to solve. Reporting it per installation
        // would suggest two.
        const string SecondRoot = @"C:\packages\alpha\2.0.0";

        var installed = new FakeInstalledPackageStore()
            .With("alpha", "1.0.0", Root)
            .With("alpha", "2.0.0", SecondRoot);

        var configuration = new FakePackageConfigurationStore()
            .With(Configuration(), Root)
            .With(Configuration(version: "2.0.0"), SecondRoot);

        var endpoints = new FakeServiceEndpointSource { Ports = [3306] };
        var ports = new FakePortProbe { InUse = [3306] };

        var report = await Monitor(installed, configuration: configuration, endpoints: endpoints, ports: ports)
            .RunAsync();

        Assert.Single(report.Findings, f => f.Category == DiagnosticCategory.PortConflict);
    }

    [Fact]
    public async Task An_unreadable_configuration_does_not_also_raise_a_port_finding()
    {
        // One broken file is one problem. A second finding would carry an action that does
        // not address it.
        var installed = new FakeInstalledPackageStore().With("alpha", "1.0.0", Root);
        var configuration = new FakePackageConfigurationStore { FailReads = true };
        var ports = new FakePortProbe { InUse = [3306] };

        var report = await Monitor(installed, configuration: configuration, ports: ports).RunAsync();

        Assert.DoesNotContain(report.Findings, f => f.Category == DiagnosticCategory.PortConflict);
    }

    // ---------------------------------------------------------------------------------
    // Unavailable Service.
    // ---------------------------------------------------------------------------------

    [Fact]
    public async Task A_service_this_application_started_that_stopped_on_its_own_is_an_error_with_no_repair()
    {
        var installed = new FakeInstalledPackageStore().With("alpha", "1.0.0", Root);

        var services = new FakeServiceOperations()
            .Declaring(Record(), ServiceRunState.Stopped, terminatedUnexpectedly: true);

        var report = await Monitor(installed, services: services).RunAsync();

        var finding = Assert.Single(report.Findings, f => f.Category == DiagnosticCategory.UnavailableService);

        Assert.Equal(ProblemCodes.DiagnosticServiceTerminatedUnexpectedly, finding.Code);
        Assert.Equal(ProblemSeverity.Error, finding.Severity);
        Assert.Equal("alpha", finding.Component);
        Assert.Null(finding.Repair);
    }

    [Fact]
    public async Task A_running_service_whose_requirement_is_not_running_is_a_warning()
    {
        // CR-40 consequence 1. Half of what a Project needs is up, which is progress, not
        // damage — the reason this is a warning and not an error.
        var installed = new FakeInstalledPackageStore().With("alpha", "1.0.0", Root);

        var services = new FakeServiceOperations()
            .Declaring(Record(), ServiceRunState.Running, requirementNotRunning: true);

        var report = await Monitor(installed, services: services).RunAsync();

        var finding = Assert.Single(report.Findings, f => f.Category == DiagnosticCategory.UnavailableService);

        Assert.Equal(ProblemCodes.DiagnosticServiceRequirementNotRunning, finding.Code);
        Assert.Equal(ProblemSeverity.Warning, finding.Severity);
    }

    [Fact]
    public async Task A_service_that_is_simply_not_running_is_not_a_finding()
    {
        // CR-16: nothing starts implicitly, so a declared, registered, stopped service is
        // the ordinary state of nearly every installation. Flagging it would fill the
        // report with findings that mean nothing is wrong.
        var installed = new FakeInstalledPackageStore().With("alpha", "1.0.0", Root);

        var services = new FakeServiceOperations().Declaring(Record(), ServiceRunState.Stopped);

        var report = await Monitor(installed, services: services).RunAsync();

        Assert.DoesNotContain(report.Findings, f => f.Category == DiagnosticCategory.UnavailableService);
    }

    [Fact]
    public async Task A_declared_service_that_was_never_registered_is_not_a_finding()
    {
        // A Package that declares a service but has never been started has an entry to
        // make, not damage to repair — this build's own FakeServiceOperations default.
        var installed = new FakeInstalledPackageStore().With("alpha", "1.0.0", Root);

        var report = await Monitor(installed, services: new FakeServiceOperations()).RunAsync();

        Assert.DoesNotContain(report.Findings, f => f.Category == DiagnosticCategory.UnavailableService);
        Assert.DoesNotContain(report.NotAssessed, c => c.Category == DiagnosticCategory.UnavailableService);
    }

    // ---------------------------------------------------------------------------------
    // A failing rule.
    // ---------------------------------------------------------------------------------

    [Fact]
    public async Task A_rule_that_throws_does_not_stop_the_others()
    {
        // §13.1 rule 4. The store is read by three rules; failing it fails those three and
        // must still leave the run reporting the other two.
        var report = await Monitor(new ThrowingInstalledPackageStore()).RunAsync();

        Assert.Contains(report.Problems, p => p.Code == ProblemCodes.DiagnosticRuleFailed);
        Assert.Contains(report.NotAssessed, c => c.Category == DiagnosticCategory.MissingProjectDependency);
    }

    [Fact]
    public async Task A_rule_that_throws_is_reported_as_not_assessed_rather_than_clean()
    {
        var report = await Monitor(new ThrowingInstalledPackageStore()).RunAsync();

        Assert.Contains(report.NotAssessed, c =>
            c.Category == DiagnosticCategory.MissingPackage &&
            c.ReasonCode == ProblemCodes.DiagnosticRuleFailed);

        Assert.False(report.IsClean);
    }

    // ---------------------------------------------------------------------------------
    // Detection never modifies.
    // ---------------------------------------------------------------------------------

    [Fact]
    public async Task A_run_writes_nothing()
    {
        // §13.1 rule 1. A detector that fixed what it found would have taken the approval
        // `07` requires out of the user's hands.
        var installed = new FakeInstalledPackageStore().With("alpha", "1.0.0", Root);
        var configuration = new FakePackageConfigurationStore { FailReads = true };

        await Monitor(installed, configuration: configuration).RunAsync();

        Assert.Empty(configuration.Writes);
    }

    [Fact]
    public async Task The_report_carries_the_worst_severity_it_found()
    {
        var (installed, configuration) = Healthy();
        var verifier = new FakeInstallationVerifier { Missing = ["bin/alpha.exe"] };
        var endpoints = new FakeServiceEndpointSource { Ports = [3306] };
        var ports = new FakePortProbe { InUse = [3306] };

        var report = await Monitor(installed, verifier, configuration, endpoints, ports).RunAsync();

        Assert.Equal(ProblemSeverity.Error, report.WorstSeverity);
    }

    [Fact]
    public async Task A_run_is_stamped_from_the_injected_clock()
    {
        // Rule 12. A run timed from the wall clock could not be asserted about at all, and
        // the history entry T-502 writes carries these timestamps.
        var report = await Monitor().RunAsync();

        Assert.Equal(new TestClock().UtcNow, report.StartedAt);
        Assert.Equal(report.StartedAt, report.CompletedAt);
    }

    /// <summary>A store whose every read fails, standing in for a machine that refuses.</summary>
    /// <remarks>
    /// Local to this file rather than added to the shared doubles: it is useful to exactly
    /// one behaviour, and a shared double that can be told to throw invites tests to
    /// arrange failures the real store would never produce.
    /// </remarks>
    private sealed class ThrowingInstalledPackageStore : IInstalledPackageStore
    {
        public Task<IReadOnlyList<InstallationRecord>> GetAsync(
            PackageId packageId,
            CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("the operational store is unavailable");

        public Task<IReadOnlyList<InstallationRecord>> GetAllAsync(
            CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("the operational store is unavailable");

        public Task<OperationResult> AddAsync(
            InstallationRecord record,
            CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("the operational store is unavailable");

        public Task<OperationResult> RemoveAsync(
            PackageId packageId,
            string version,
            CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("the operational store is unavailable");
    }
}
