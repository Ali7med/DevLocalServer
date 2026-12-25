using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevServer.App.Presentation;
using DevServer.App.Resources;
using DevServer.App.Services;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.HealthManager;
using DevServer.Core.Modules.RepairManager;
using DevServer.Core.Modules.VersionManager;
using DevServer.Core.Results;
using Microsoft.Extensions.Logging;

namespace DevServer.App.ViewModels;

/// <summary>
/// Runs the five diagnostic categories of `07`, shows what they found, and repairs one
/// finding at a time through the same approve-capture-repair-verify-restore contract
/// <see cref="IRepairOperations"/> publishes (T-501, T-502, T-503; `14` §13).
/// </summary>
/// <remarks>
/// <para>
/// <b>Detection changes nothing; repair changes one thing, once approved.</b>
/// <see cref="IHealthMonitor"/> carries no method that could modify the environment, so
/// running it needs no confirmation and no restore point. <see cref="IRepairOperations"/>
/// is the only member on this screen that touches the machine, and it asks its own
/// approval before it does — this ViewModel never shows a confirmation of its own, the
/// same separation the Packages screen keeps for repair and removal.
/// </para>
/// <para>
/// <b>A repair is verified by re-running the rule that raised it</b> (`14` §13.4), inside
/// <see cref="IRepairOperations.RepairAsync"/> itself — never by asking whether the repair
/// reported success. This screen re-reads the whole list after a repair rather than
/// patching one row, because the machine may have changed in ways the single finding does
/// not describe.
/// </para>
/// </remarks>
public sealed partial class DiagnosticsViewModel : ObservableObject, ITabPage
{
    private readonly IHealthMonitor _health;
    private readonly IRepairOperations _repair;
    private readonly IDiagnosticsHistory _history;
    private readonly IPackageOperationPlanner _planner;
    private readonly IVersionManager _versions;
    private readonly IPackageConfigurationStore _configuration;
    private readonly IAppPaths _paths;
    private readonly IFixes _fixes;
    private readonly IProblemReports _reports;
    private readonly IDialogService _dialogs;
    private readonly ILogger<DiagnosticsViewModel> _log;

    public DiagnosticsViewModel(
        IHealthMonitor health,
        IRepairOperations repair,
        IDiagnosticsHistory history,
        IPackageOperationPlanner planner,
        IVersionManager versions,
        IPackageConfigurationStore configuration,
        IAppPaths paths,
        IFixes fixes,
        IProblemReports reports,
        IDialogService dialogs,
        ILogger<DiagnosticsViewModel> log,
        ProblemsWatch? watch = null)
    {
        _watch = watch;
        _health = health;
        _repair = repair;
        _history = history;
        _planner = planner;
        _versions = versions;
        _configuration = configuration;
        _paths = paths;
        _fixes = fixes;
        _reports = reports;
        _dialogs = dialogs;
        _log = log;

        Title = Strings.Diagnostics_Title;
        Description = Strings.Diagnostics_Description;
    }

    private readonly ProblemsWatch? _watch;

    public string Title { get; }

    public string Description { get; }

    public ObservableCollection<DiagnosticFindingItem> Findings { get; } = [];

    public ObservableCollection<UnassessedCategoryItem> NotAssessed { get; } = [];

    /// <summary>The most recent runs, newest first (T-502).</summary>
    public ObservableCollection<DiagnosticRunSummaryItem> RecentRuns { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    [NotifyCanExecuteChangedFor(nameof(RunCommand))]
    [NotifyCanExecuteChangedFor(nameof(RepairCommand))]
    [NotifyCanExecuteChangedFor(nameof(FixCommand))]
    [NotifyCanExecuteChangedFor(nameof(ShowReportCommand))]
    [NotifyCanExecuteChangedFor(nameof(SaveReportCommand))]
    private bool isLoading;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    [NotifyCanExecuteChangedFor(nameof(RunCommand))]
    [NotifyCanExecuteChangedFor(nameof(RepairCommand))]
    [NotifyCanExecuteChangedFor(nameof(FixCommand))]
    [NotifyCanExecuteChangedFor(nameof(ShowReportCommand))]
    [NotifyCanExecuteChangedFor(nameof(SaveReportCommand))]
    private bool isBusy;

    [ObservableProperty]
    private bool hasRun;

    [ObservableProperty]
    private bool isClean;

    [ObservableProperty]
    private string statusMessage = string.Empty;

    /// <summary>All of the problem report, to be read before it is saved. Empty when none is shown.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasReport))]
    private string reportText = string.Empty;

    /// <summary>What <see cref="ReportText"/> shows, and what is saved.</summary>
    private ProblemReport? _report;

    public bool HasReport => ReportText.Length > 0;

    public bool IsIdle => !IsLoading && !IsBusy;

    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(IsIdle))]
    private async Task RunAsync(CancellationToken cancellationToken)
    {
        IsLoading = true;
        StatusMessage = string.Empty;

        try
        {
            await RefreshAsync(cancellationToken).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            // The user stopped it.
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Diagnostics could not be run");
            StatusMessage = Strings.Diagnostics_RunFailed;
        }
        finally
        {
            IsLoading = false;
        }
    }

    /// <summary>
    /// Runs the monitor, publishes what it found, and records the run — the work
    /// <see cref="RunAsync"/> and a post-repair refresh both need, without either of them
    /// clearing a status message the other just set.
    /// </summary>
    /// <remarks>
    /// <see cref="StatusMessage"/> is left alone here except when the run itself reports a
    /// problem: <see cref="RepairAsync"/> calls this after setting its own outcome message,
    /// and a refresh that reset it unconditionally would erase "repaired, and confirmed"
    /// the instant the screen re-reads the list to show it.
    /// </remarks>
    private async Task RefreshAsync(CancellationToken cancellationToken)
    {
        var report = await _health.RunAsync(cancellationToken).ConfigureAwait(true);

        Findings.Clear();
        foreach (var finding in report.Findings)
        {
            // One the Repair Manager has no work for can still have something to be done about it.
            var fix = finding.Repair is null
                ? await _fixes
                    .ForAsync([new Problem { Code = finding.Code, Severity = finding.Severity, Component = finding.Component }], new ProblemContext())
                    .ConfigureAwait(true)
                : null;

            Findings.Add(new DiagnosticFindingItem(finding) { Fix = fix });
        }

        NotAssessed.Clear();
        foreach (var category in report.NotAssessed)
        {
            NotAssessed.Add(new UnassessedCategoryItem(category));
        }

        // Without the servers that are not well: the mark knows of those by itself, and at once when they are again.
        _watch?.Checked(Findings.Count(item => item.Category != DiagnosticCategory.UnavailableService));
        IsClean = report.IsClean;
        HasRun = true;

        if (report.Problems.Count > 0)
        {
            // A rule that failed, not a finding — shown so the developer knows the run is
            // partial, never folded into Findings (`14` §13.1 rule 4).
            StatusMessage = ProblemText.Describe(report.Problems[0]);
        }

        // T-502: every run this screen produces is recorded, the same way the Repair
        // Manager records its own verification pass — a history a user never triggered a
        // repair from would otherwise hold only "after" runs and no "before".
        var recorded = await _history
            .RecordAsync(DiagnosticRunRecord.From(Guid.NewGuid(), report), cancellationToken)
            .ConfigureAwait(true);

        if (!recorded.IsSuccess)
        {
            _log.LogWarning("The diagnostic run could not be recorded in history");
        }

        await ReadRecentRunsAsync(cancellationToken).ConfigureAwait(true);
    }

    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(IsIdle))]
    private async Task RepairAsync(DiagnosticFindingItem? item, CancellationToken cancellationToken)
    {
        if (item?.Finding.Repair is null)
        {
            return;
        }

        IsBusy = true;
        StatusMessage = string.Empty;

        try
        {
            var planned = await ResolveRepairCommandAsync(item.Finding, cancellationToken).ConfigureAwait(true);

            if (planned.Value is not { } command)
            {
                StatusMessage = planned.Problems.Count > 0
                    ? ProblemText.Describe(planned.Problems[0])
                    : Strings.Diagnostics_Repair_Refused;

                return;
            }

            var outcome = await _repair.RepairAsync(command, cancellationToken).ConfigureAwait(true);

            StatusMessage = Describe(outcome);

            // Re-read the whole list rather than patch one row (see the remarks on this
            // type): the machine after a repair is read the same way it is read after any
            // other operation on this application's other screens. RefreshAsync, not
            // RunAsync — the command wrapper clears StatusMessage unconditionally, which
            // would erase the outcome this method just set.
            await RefreshAsync(cancellationToken).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            // The user stopped it.
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Repair could not be attempted for {Code}", item.Finding.Code);
            StatusMessage = Strings.Diagnostics_Repair_Failed;
        }
        finally
        {
            IsBusy = false;
        }
    }

    // Whether there is a fix is not asked: without one the button is not shown, and a fix that is found while
    // or after something else was done would leave its button grey, because nothing asks again (CR-68).
    private bool CanFix(DiagnosticFindingItem? item) => IsIdle && item is not null;

    /// <summary>Does what the button beside a finding says, and looks again (CR-68).</summary>
    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanFix))]
    private async Task FixAsync(DiagnosticFindingItem? item, CancellationToken cancellationToken)
    {
        if (item?.Fix is not { } fix)
        {
            return;
        }

        string? reason;
        IsBusy = true;
        StatusMessage = fix.Doing;

        try
        {
            reason = await _fixes.ApplyAsync(fix, activity => StatusMessage = activity, cancellationToken).ConfigureAwait(true);
        }
        finally
        {
            IsBusy = false;
        }

        await RunAsync(CancellationToken.None).ConfigureAwait(true);

        if (reason is { Length: > 0 })
        {
            StatusMessage = reason;
        }
    }

    /// <summary>Puts a problem report together and shows it. Nothing is written yet.</summary>
    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(IsIdle))]
    private async Task ShowReportAsync(CancellationToken cancellationToken)
    {
        IsBusy = true;
        StatusMessage = string.Empty;

        try
        {
            _report = await _reports.CollectAsync(cancellationToken).ConfigureAwait(true);
            ReportText = string.Join(
                Environment.NewLine, _report.Parts.Select(part => $"===== {part.Name} ====={Environment.NewLine}{part.Text}"));
        }
        catch (OperationCanceledException)
        {
            // The user stopped it.
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "The problem report could not be put together");
            StatusMessage = Strings.Diagnostics_Report_Failed;
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private async Task SaveReportAsync()
    {
        if (_report is not { } report || _dialogs.PickFolder(Strings.Diagnostics_Report_Folder) is not { } folder)
        {
            return;
        }

        var saved = await _reports.SaveAsync(report, folder).ConfigureAwait(true);

        if (saved.Value is not { } path)
        {
            StatusMessage = ProblemText.Describe(saved.Problems[0]);
            return;
        }

        CloseReport();
        StatusMessage = Strings.Format("Diagnostics_Report_Saved", path);
        _dialogs.OpenFolder(folder);
    }

    [RelayCommand]
    private void CloseReport()
    {
        _report = null;
        ReportText = string.Empty;
    }

    /// <summary>
    /// Builds the resolved <see cref="RepairCommand"/> a finding's recommendation needs,
    /// the same way <c>PackagesViewModel.RepairAsync</c> composes one through
    /// <see cref="IPackageOperationPlanner"/> rather than by hand (Rule 3 — only the
    /// Package Definition layer reads a declaration).
    /// </summary>
    /// <remarks>
    /// <para>
    /// For <see cref="RepairAction.RepairInstallation"/>, the installation's own current
    /// configuration values are read and passed as <c>SuppliedValues</c> — a repair
    /// preserves what is already configured rather than asking the developer to retype it.
    /// </para>
    /// <para>
    /// For <see cref="RepairAction.ResetPackageConfiguration"/> there is nothing to read
    /// (the configuration is exactly what is unreadable), so this refuses cleanly, before
    /// approval and before anything is touched, when the declaration requires a value this
    /// screen has no form to collect — the same refusal CR-29(b) already applies to an
    /// installation the Packages screen cannot supply enough for.
    /// </para>
    /// </remarks>
    private async Task<OperationResult<RepairCommand>> ResolveRepairCommandAsync(
        DiagnosticFinding finding,
        CancellationToken cancellationToken)
    {
        var recommendation = finding.Repair!;

        if (!PackageId.TryCreate(recommendation.Target, out var packageId))
        {
            return OperationResult<RepairCommand>.Failure(
                Problem.Error(ProblemCodes.RepairNotSupported, component: recommendation.Target));
        }

        var installed = await _versions.InstalledAsync(packageId.Value, cancellationToken).ConfigureAwait(true);

        var record = recommendation.Version is null
            ? installed.FirstOrDefault()
            : installed.FirstOrDefault(r => string.Equals(r.Version, recommendation.Version, StringComparison.Ordinal));

        if (record is null)
        {
            return OperationResult<RepairCommand>.Failure(Problem.Error(
                ProblemCodes.RepairNotSupported,
                component: recommendation.Target,
                detail: "the installation named by the finding is not recorded"));
        }

        if (recommendation.Action == RepairAction.ResetPackageConfiguration)
        {
            return await PlanConfigurationResetAsync(finding, record, cancellationToken).ConfigureAwait(true);
        }

        var configuration = await _configuration
            .ReadAsync(record.PackageId, record.Version, record.InstallRoot, cancellationToken)
            .ConfigureAwait(true);

        var planned = _planner.PlanRepair(new RepairPlanRequest
        {
            InstallationRecord = record,
            SuppliedValues = configuration.Value?.Values ?? new Dictionary<string, string>(StringComparer.Ordinal),
        });

        if (planned.Value is not { } request)
        {
            return OperationResult<RepairCommand>.Failure([.. planned.Problems]);
        }

        return OperationResult<RepairCommand>.Success(new RepairCommand
        {
            Finding = finding,
            Steps = request.Steps,
            Plan = request.Plan,
            Artifact = request.Artifact,
            ConfigurationFiles = request.ConfigurationFiles,
            ServiceDefinition = request.ServiceDefinition,
        });
    }

    private async Task<OperationResult<RepairCommand>> PlanConfigurationResetAsync(
        DiagnosticFinding finding,
        InstallationRecord record,
        CancellationToken cancellationToken)
    {
        var empty = new Dictionary<string, string>(StringComparer.Ordinal);

        var required = _planner.RequiredValues(record.PackageId, PackageOperation.Install);

        if (required.Value is { } declared && declared.Missing(empty).Count > 0)
        {
            return OperationResult<RepairCommand>.Failure(Problem.Warning(
                ProblemCodes.PlanValueNotSupplied,
                component: record.PackageId.Value,
                detail: "the declared defaults need a value this screen has no form to collect"));
        }

        var planned = _planner.PlanInstall(new InstallPlanRequest
        {
            PackageId = record.PackageId,
            Version = record.Version,
            PackagesRoot = _paths.PackagesDirectory,
            SuppliedValues = empty,
            DataDirectory = record.DataDirectory,
        });

        if (planned.Value is not { } install)
        {
            return OperationResult<RepairCommand>.Failure([.. planned.Problems]);
        }

        return OperationResult<RepairCommand>.Success(new RepairCommand
        {
            Finding = finding,
            ConfigurationDefaults = install.ConfigurationDefaults,
            DeclarationRevision = install.DeclarationRevision,
        });
    }

    private static string Describe(RepairOutcome outcome)
    {
        if (!outcome.Approved)
        {
            return Strings.Diagnostics_Repair_Refused;
        }

        if (outcome.Result.IsPartial)
        {
            return string.Join(' ', new[] { Strings.Get("Packages_Outcome_Partial") }
                .Concat(outcome.Result.Problems.Take(1).Select(ProblemText.Describe)));
        }

        if (outcome.RolledBack)
        {
            return Strings.Diagnostics_Repair_RolledBack;
        }

        if (outcome.Verified)
        {
            return outcome.Restarted is { IsRunning: false }
                ? $"{Strings.Diagnostics_Repair_Succeeded} {Strings.Packages_Outcome_Repaired_NotRestarted}"
                : Strings.Diagnostics_Repair_Succeeded;
        }

        return outcome.Result.Problems.Count > 0
            ? ProblemText.Describe(outcome.Result.Problems[0])
            : Strings.Diagnostics_Repair_Failed;
    }

    private async Task ReadRecentRunsAsync(CancellationToken cancellationToken)
    {
        var query = await _history
            .QueryAsync(new DiagnosticsHistoryQuery { Take = 10 }, cancellationToken)
            .ConfigureAwait(true);

        RecentRuns.Clear();

        if (!query.IsSuccess)
        {
            return;
        }

        foreach (var run in query.Value ?? [])
        {
            RecentRuns.Add(new DiagnosticRunSummaryItem(run));
        }
    }
}

/// <summary>One finding, ready to bind.</summary>
public sealed record DiagnosticFindingItem(DiagnosticFinding Finding)
{
    public DiagnosticCategory Category => Finding.Category;

    public string CategoryLabel => DiagnosticText.Category(Finding.Category);

    public string Description => DiagnosticText.Describe(Finding);

    public ProblemSeverity Severity => Finding.Severity;

    /// <summary>The same in the user's language.</summary>
    public string SeverityLabel => Severity switch
    {
        ProblemSeverity.Critical => Strings.Diagnostics_Severity_Critical,
        ProblemSeverity.Error => Strings.Diagnostics_Severity_Error,
        ProblemSeverity.Warning => Strings.Diagnostics_Severity_Warning,
        _ => Strings.Diagnostics_Severity_Information,
    };

    public string Component => Finding.Component;

    /// <summary>Whether this screen can offer a repair button for this finding.</summary>
    public bool HasRepair => Finding.Repair is not null;

    /// <summary>What can be done about it, when that is not a repair (CR-68).</summary>
    public FixItem? Fix { get; init; }
}

/// <summary>One category the run could not assess, ready to bind.</summary>
public sealed record UnassessedCategoryItem(UnassessedCategory Category)
{
    public string CategoryLabel => DiagnosticText.Category(Category.Category);

    public string Reason => DiagnosticText.Describe(Category);
}

/// <summary>One recorded run, summarized for the recent-runs list (T-502).</summary>
public sealed record DiagnosticRunSummaryItem(DiagnosticRunRecord Run)
{
    public string CompletedAt => Run.CompletedAt.ToLocalTime().ToString("g", CultureInfo.CurrentCulture);

    public int FindingCount => Run.Findings.Count;

    public int NotAssessedCount => Run.NotAssessed.Count;

    public bool WasClean => Run.Findings.Count == 0 && Run.NotAssessed.Count == 0;
}
