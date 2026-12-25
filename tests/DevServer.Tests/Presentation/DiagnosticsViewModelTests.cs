using DevServer.App.Resources;
using DevServer.App.Services;
using DevServer.App.ViewModels;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.HealthManager;
using DevServer.Core.Modules.RepairManager;
using DevServer.Core.Modules.ServiceManager;
using DevServer.Core.Results;
using DevServer.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DevServer.Tests.Presentation;

/// <summary>
/// The Diagnostics screen: run the five categories of `07`, show findings and what was not
/// assessed, repair one finding through the same approve-capture-repair-verify-restore
/// contract the Packages screen's own repair reaches, and record every run (T-501/T-502/T-503).
/// </summary>
public sealed class DiagnosticsViewModelTests
{
    private static PackageId Id(string value)
    {
        Assert.True(PackageId.TryCreate(value, out var id));
        return id!.Value;
    }

    private static DiagnosticFinding Finding(
        DiagnosticCategory category = DiagnosticCategory.MissingPackage,
        string code = "DiagnosticInstallationFilesMissing",
        ProblemSeverity severity = ProblemSeverity.Error,
        string component = "alpha",
        RecommendedRepair? repair = null) => new()
        {
            Category = category,
            Code = code,
            Severity = severity,
            Component = component,
            Repair = repair,
        };

    private static InstallationRecord Record(string packageId = "alpha", string version = "1.0.0") => new()
    {
        PackageId = Id(packageId),
        Version = version,
        InstallRoot = $"packages/{packageId}/{version}",
        DeclarationRevision = "1",
        InstalledAt = DateTimeOffset.UnixEpoch,
        CreatedPaths = [],
    };

    private static DiagnosticsViewModel Screen(
        FakeHealthMonitor? health = null,
        FakeRepairOperations? repair = null,
        FakeDiagnosticsHistory? history = null,
        FakePackageOperationPlanner? planner = null,
        FakeVersionManager? versions = null,
        FakePackageConfigurationStore? configuration = null,
        FakeFixes? fixes = null,
        FakeProblemReports? reports = null,
        FakeDialogService? dialogs = null,
        ProblemsWatch? watch = null) =>
        new(
            health ?? new FakeHealthMonitor(),
            repair ?? new FakeRepairOperations(),
            history ?? new FakeDiagnosticsHistory(),
            planner ?? new FakePackageOperationPlanner(),
            versions ?? new FakeVersionManager(),
            configuration ?? new FakePackageConfigurationStore(),
            new ScreenPaths(),
            fixes ?? new FakeFixes(),
            reports ?? new FakeProblemReports(),
            dialogs ?? new FakeDialogService(),
            NullLogger<DiagnosticsViewModel>.Instance,
            watch);

    // ==========================================================================
    // Running.
    // ==========================================================================

    [Fact]
    public async Task Running_diagnostics_lists_what_was_found()
    {
        var finding = Finding();
        var screen = Screen(new FakeHealthMonitor { Findings = [finding] });

        await screen.RunCommand.ExecuteAsync(null);

        var row = Assert.Single(screen.Findings);
        Assert.Equal(DiagnosticCategory.MissingPackage, row.Category);
        Assert.Equal(ProblemSeverity.Error, row.Severity);
        Assert.Equal("alpha", row.Component);
        Assert.False(row.HasRepair);
        Assert.True(screen.HasRun);
        Assert.False(screen.IsClean);
    }

    /// <remarks>
    /// Counted as well, it stayed in the menu after the server was started again on another page, until somebody thought
    /// of checking everything once more.
    /// </remarks>
    [Fact]
    public async Task A_server_that_is_not_well_is_left_to_the_mark_that_sees_it_by_itself()
    {
        using var watch = new ProblemsWatch(new MenuTests.Health());
        var screen = Screen(new FakeHealthMonitor { Findings = [Finding(DiagnosticCategory.UnavailableService), Finding()] }, watch: watch);

        await screen.RunCommand.ExecuteAsync(null);
        Assert.Equal(2, screen.Findings.Count);
        Assert.Equal(Strings.Format(nameof(Strings.Nav_Problems_Found), 1), watch.Text);
    }

    [Fact]
    public async Task A_clean_run_is_reported_as_clean()
    {
        var screen = Screen();

        await screen.RunCommand.ExecuteAsync(null);

        Assert.Empty(screen.Findings);
        Assert.True(screen.HasRun);
        Assert.True(screen.IsClean);
    }

    [Fact]
    public async Task Categories_not_assessed_are_shown_apart_from_findings()
    {
        var health = new FakeHealthMonitor
        {
            NotAssessed =
            [
                new UnassessedCategory
                {
                    Category = DiagnosticCategory.MissingProjectDependency,
                    ReasonCode = ProblemCodes.DiagnosticProjectSystemUnavailable,
                },
            ],
        };

        var screen = Screen(health);

        await screen.RunCommand.ExecuteAsync(null);

        var row = Assert.Single(screen.NotAssessed);
        Assert.Equal(DiagnosticCategory.MissingProjectDependency, row.Category.Category);
        Assert.Empty(screen.Findings);

        // Not the same as a clean run — a category nobody looked at is a partial answer,
        // not a healthy one (`14` §13.1 rule 3), and the screen must not conflate the two.
        Assert.False(screen.IsClean);
    }

    [Fact]
    public async Task A_finding_with_no_declared_repair_offers_none()
    {
        // Port Conflict and (now) Unavailable Service both raise findings this build has no
        // action for — the screen must not invent a button a repair cannot honour.
        var finding = Finding(category: DiagnosticCategory.PortConflict, severity: ProblemSeverity.Warning);
        var screen = Screen(new FakeHealthMonitor { Findings = [finding] });

        await screen.RunCommand.ExecuteAsync(null);

        Assert.False(Assert.Single(screen.Findings).HasRepair);
    }

    [Fact]
    public async Task Every_run_is_recorded_in_history()
    {
        var history = new FakeDiagnosticsHistory();
        var screen = Screen(history: history);

        await screen.RunCommand.ExecuteAsync(null);

        Assert.Single(history.Runs);
    }

    [Fact]
    public async Task Recent_runs_are_read_back_after_running()
    {
        var history = new FakeDiagnosticsHistory();
        var screen = Screen(history: history);

        await screen.RunCommand.ExecuteAsync(null);

        Assert.Single(screen.RecentRuns);
    }

    // ==========================================================================
    // Repair — installation.
    // ==========================================================================

    [Fact]
    public async Task Repairing_an_installation_plans_through_the_planner_using_current_configuration()
    {
        var record = Record();
        var finding = Finding(repair: new RecommendedRepair
        {
            Action = RepairAction.RepairInstallation,
            Target = "alpha",
            Version = "1.0.0",
        });

        var versions = new FakeVersionManager
        {
            Installed = new Dictionary<PackageId, IReadOnlyList<InstallationRecord>>
            {
                [Id("alpha")] = [record],
            },
        };

        var configuration = new FakePackageConfigurationStore().With(
            new PackageConfiguration
            {
                PackageId = Id("alpha"),
                Version = "1.0.0",
                Values = new Dictionary<string, string> { ["port"] = "3306" },
                DeclarationRevision = "1",
            },
            record.InstallRoot);

        var repair = new FakeRepairOperations();
        var health = new FakeHealthMonitor { Findings = [finding] };

        var planner = new FakePackageOperationPlanner();
        var screen = Screen(health, repair, planner: planner, versions: versions, configuration: configuration);
        await screen.RunCommand.ExecuteAsync(null);

        await screen.RepairCommand.ExecuteAsync(screen.Findings[0]);

        var planned = Assert.Single(planner.Repairs);
        Assert.Equal("3306", planned.SuppliedValues["port"]);

        var command = Assert.Single(repair.Commands);
        Assert.Equal("DiagnosticInstallationFilesMissing", command.Finding.Code);
        Assert.Equal(Strings.Diagnostics_Repair_Succeeded, screen.StatusMessage);
    }

    [Fact]
    public async Task Repairing_refuses_cleanly_when_the_installation_is_not_recorded()
    {
        var finding = Finding(repair: new RecommendedRepair
        {
            Action = RepairAction.RepairInstallation,
            Target = "alpha",
            Version = "1.0.0",
        });

        var repair = new FakeRepairOperations();
        var health = new FakeHealthMonitor { Findings = [finding] };

        var screen = Screen(health, repair);
        await screen.RunCommand.ExecuteAsync(null);

        await screen.RepairCommand.ExecuteAsync(screen.Findings[0]);

        Assert.Empty(repair.Commands);
        Assert.NotEqual(string.Empty, screen.StatusMessage);
    }

    // ==========================================================================
    // Repair — configuration reset.
    // ==========================================================================

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task What_a_repair_could_not_do_is_said(bool halfWay)
    {
        var finding = Finding(repair: new RecommendedRepair { Action = RepairAction.RepairInstallation, Target = "alpha", Version = "1.0.0" });
        var versions = new FakeVersionManager { Installed = new Dictionary<PackageId, IReadOnlyList<InstallationRecord>> { [Id("alpha")] = [Record()] } };
        var down = await new FakeServiceOperations().Declaring(Record(), ServiceRunState.Stopped).StatusAsync(new ServiceSubject { Installation = Record() });
        var repair = new FakeRepairOperations
        {
            Outcome = new RepairOutcome
            {
                Finding = finding,
                Approved = true,
                Verified = !halfWay,
                RolledBack = halfWay,
                Restarted = halfWay ? null : down,
                Result = halfWay ? OperationResult.Partial([], ["1:extractArchive"], Problem.Error(ProblemCodes.StepExtractFailed)) : OperationResult.Success(),
            },
        };
        var screen = Screen(new FakeHealthMonitor { Findings = [finding] }, repair, versions: versions);
        await screen.RunCommand.ExecuteAsync(null);

        await screen.RepairCommand.ExecuteAsync(screen.Findings[0]);

        Assert.Contains(
            halfWay ? Strings.Get("Packages_Outcome_Partial") : Strings.Packages_Outcome_Repaired_NotRestarted,
            screen.StatusMessage, StringComparison.Ordinal);
        Assert.DoesNotContain(Strings.Diagnostics_Repair_RolledBack, screen.StatusMessage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Repairing_a_configuration_reset_plans_through_install_for_the_declared_defaults()
    {
        var record = Record();
        var finding = Finding(
            category: DiagnosticCategory.InvalidConfiguration,
            code: "DiagnosticConfigurationUnreadable",
            repair: new RecommendedRepair
            {
                Action = RepairAction.ResetPackageConfiguration,
                Target = "alpha",
                Version = "1.0.0",
            });

        var versions = new FakeVersionManager
        {
            Installed = new Dictionary<PackageId, IReadOnlyList<InstallationRecord>>
            {
                [Id("alpha")] = [record],
            },
        };

        var repair = new FakeRepairOperations();
        var health = new FakeHealthMonitor { Findings = [finding] };

        var screen = Screen(health, repair, versions: versions);
        await screen.RunCommand.ExecuteAsync(null);

        await screen.RepairCommand.ExecuteAsync(screen.Findings[0]);

        var command = Assert.Single(repair.Commands);
        Assert.Equal(RepairAction.ResetPackageConfiguration, command.Finding.Repair!.Action);
    }

    [Fact]
    public async Task A_configuration_reset_is_refused_when_the_declaration_needs_a_value_this_screen_cannot_supply()
    {
        var record = Record();
        var finding = Finding(
            category: DiagnosticCategory.InvalidConfiguration,
            code: "DiagnosticConfigurationUnreadable",
            repair: new RecommendedRepair
            {
                Action = RepairAction.ResetPackageConfiguration,
                Target = "alpha",
                Version = "1.0.0",
            });

        var versions = new FakeVersionManager
        {
            Installed = new Dictionary<PackageId, IReadOnlyList<InstallationRecord>>
            {
                [Id("alpha")] = [record],
            },
        };

        var planner = new FakePackageOperationPlanner
        {
            Requires = new DeclaredValues
            {
                Values = [FakeDeclaredValueSource.Value("port", null)],
                RequiresDataDirectory = false,
            },
        };

        var repair = new FakeRepairOperations();
        var health = new FakeHealthMonitor { Findings = [finding] };

        var screen = Screen(health, repair, planner: planner, versions: versions);
        await screen.RunCommand.ExecuteAsync(null);

        await screen.RepairCommand.ExecuteAsync(screen.Findings[0]);

        Assert.Empty(repair.Commands);
        Assert.NotEqual(string.Empty, screen.StatusMessage);
    }

    // ---- the problem report ----

    [Fact]
    public async Task A_problem_report_is_shown_whole_before_anything_is_saved()
    {
        var reports = new FakeProblemReports();
        var dialogs = new FakeDialogService { PickedFolder = @"D:\help" };
        var screen = Screen(reports: reports, dialogs: dialogs);

        await screen.ShowReportCommand.ExecuteAsync(null);

        Assert.True(screen.HasReport);
        Assert.All(reports.Report.Parts, part =>
        {
            Assert.Contains(part.Name, screen.ReportText, StringComparison.Ordinal);
            Assert.Contains(part.Text, screen.ReportText, StringComparison.Ordinal);
        });
        Assert.Empty(reports.Saved);

        await screen.SaveReportCommand.ExecuteAsync(null);

        // The very one that was shown, not another one put together meanwhile.
        Assert.Equal([(reports.Report, @"D:\help")], reports.Saved);
        Assert.False(screen.HasReport);
        Assert.Contains(@"D:\help\report.zip", screen.StatusMessage, StringComparison.Ordinal);
        Assert.Equal([@"D:\help"], dialogs.OpenedFolders);
    }

    [Fact]
    public async Task A_report_that_is_closed_or_has_no_folder_is_not_saved()
    {
        var reports = new FakeProblemReports();
        var screen = Screen(reports: reports);

        await screen.ShowReportCommand.ExecuteAsync(null);
        await screen.SaveReportCommand.ExecuteAsync(null);
        Assert.True(screen.HasReport);

        screen.CloseReportCommand.Execute(null);
        await screen.SaveReportCommand.ExecuteAsync(null);

        Assert.False(screen.HasReport);
        Assert.Empty(reports.Saved);
    }

    [Fact]
    public async Task A_report_that_cannot_be_saved_stays_and_says_so()
    {
        var reports = new FakeProblemReports { Refusal = Problem.Error(ProblemCodes.ReportNotSaved) };
        var screen = Screen(reports: reports, dialogs: new FakeDialogService { PickedFolder = @"D:\help" });

        await screen.ShowReportCommand.ExecuteAsync(null);
        await screen.SaveReportCommand.ExecuteAsync(null);

        Assert.True(screen.HasReport);
        Assert.Equal(Strings.Get("Problem_ReportNotSaved"), screen.StatusMessage);
    }

    private sealed class ScreenPaths : IAppPaths
    {
        private const string Unreached = "The Diagnostics screen reads only the packages root.";

        public string PackagesDirectory => "packages";

        public string PackageDataDirectory => throw new NotSupportedException(Unreached);

        public string SharedProgramsDirectory => throw new NotSupportedException(Unreached);

        public string ConfigurationDirectory => throw new NotSupportedException(Unreached);

        public string DataDirectory => throw new NotSupportedException(Unreached);

        public string LogDirectory => throw new NotSupportedException(Unreached);

        public string DefaultDownloadDirectory => throw new NotSupportedException(Unreached);

        public string ApplicationSettingsFile => throw new NotSupportedException(Unreached);

        public string OperationalStoreFile => throw new NotSupportedException(Unreached);

        public string InstallationContentDirectory => throw new NotSupportedException(Unreached);

        public OperationResult EnsureDirectories() => throw new NotSupportedException(Unreached);
    }
}
