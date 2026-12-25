using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.HealthManager;
using DevServer.Core.Modules.PackageManager;
using DevServer.Core.Modules.ServiceManager;
using DevServer.Core.Results;
using Microsoft.Extensions.Logging;

namespace DevServer.Core.Modules.RepairManager.Workflow;

/// <summary>
/// The Repair Manager: approve, capture, repair, verify, restore on failure.
/// </summary>
/// <remarks>
/// <para>
/// The five steps are one contract, not five features. A repair delivered without any one
/// of them is the dangerous version: without approval it modifies the environment on its
/// own authority (`07`); without a capture it has no way back; without verification it
/// tells the user to stop investigating a problem that is still there (`14` §13.4);
/// without the restore a failure leaves the machine in a state nobody chose.
/// </para>
/// <para>
/// Its module edges are the ones `02` draws: Health Manager, Package Manager, Service
/// Manager. The Health Manager edge is what verification is — the rule that raised the
/// finding is re-run, rather than the repair being asked whether it worked.
/// </para>
/// </remarks>
public sealed class RepairManagerModule : IRepairOperations
{
    /// <summary>Stable approval codes, resolved to wording at the presentation boundary.</summary>
    private const string RepairInstallationCode = "PackageRepair";
    private const string ResetConfigurationCode = "ConfigurationReset";

    private readonly IHealthMonitor _health;
    private readonly IPackageOperations _packages;
    private readonly IApprovalService _approval;
    private readonly IRestorePointService _restorePoints;
    private readonly IInstalledPackageStore _installed;
    private readonly IPackageConfigurationStore _configuration;
    private readonly IDiagnosticsHistory _history;
    private readonly IServiceOperations _services;
    private readonly IClock _clock;
    private readonly ILogger<RepairManagerModule> _log;

    public RepairManagerModule(
        IHealthMonitor health,
        IPackageOperations packages,
        IApprovalService approval,
        IRestorePointService restorePoints,
        IInstalledPackageStore installed,
        IPackageConfigurationStore configuration,
        IDiagnosticsHistory history,
        IServiceOperations services,
        IClock clock,
        ILogger<RepairManagerModule> log)
    {
        _health = health;
        _packages = packages;
        _approval = approval;
        _restorePoints = restorePoints;
        _installed = installed;
        _configuration = configuration;
        _history = history;
        _services = services;
        _clock = clock;
        _log = log;
    }

    /// <inheritdoc />
    public async Task<RepairOutcome> RepairAsync(
        RepairCommand command,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        var finding = command.Finding;

        // 1 — Is there anything this build can do about it?
        if (finding.Repair is not { } recommendation)
        {
            return Unsupported(finding, "the finding carries no repair action");
        }

        if (!PackageId.TryCreate(recommendation.Target, out var packageId))
        {
            return Unsupported(finding, $"'{recommendation.Target}' is not a package identifier");
        }

        var record = await FindRecordAsync(packageId.Value, recommendation.Version, cancellationToken)
            .ConfigureAwait(false);

        if (record is null)
        {
            // The installation the finding named is gone — removed since the run, most
            // likely. Repairing something that is not there would be acting on a machine
            // that no longer matches what the user approved.
            return Unsupported(finding, "the installation named by the finding is not recorded");
        }

        // 2 — Approval, before anything is touched (`07`, C23).
        var decision = await _approval
            .RequestAsync(BuildApproval(recommendation, record), cancellationToken)
            .ConfigureAwait(false);

        if (decision != ApprovalDecision.Approved)
        {
            _log.LogInformation("Repair of {Package} was not approved", packageId.Value.Value);

            return new RepairOutcome
            {
                Finding = finding,
                Approved = false,
                Verified = false,
                Result = OperationResult.Failure(Problem.Warning(
                    ProblemCodes.RepairNotApproved,
                    component: finding.Component)),
            };
        }

        // 3 — Capture, before the first change. A protected operation whose point could not
        // be taken does not run: running it would mean the failure path has nothing to put
        // back, which is the situation the capture exists to prevent (CR-23).
        var captured = await _restorePoints
            .CaptureAsync(
                new RestorePointRequest
                {
                    Operation = ProtectedOperation.Repair,
                    InstallationRecord = record,
                    ConfigurationFiles = command.ConfigurationFiles,
                    ServiceDefinition = command.ServiceDefinition,
                },
                cancellationToken)
            .ConfigureAwait(false);

        if (!captured.IsSuccess || captured.Value is not { } point)
        {
            _log.LogWarning("Repair of {Package} refused: no restore point", packageId.Value.Value);

            return new RepairOutcome
            {
                Finding = finding,
                Approved = true,
                Verified = false,
                Result = OperationResult.Failure([.. captured.Problems]),
            };
        }

        // 4 — Repair. It stops the server when that runs, and starts it again only when it fails:
        // after one that worked, that is up to whoever asked for it, which is here.
        var subject = await SubjectAsync(record).ConfigureAwait(false);
        var wasRunning = await IsRunningAsync(subject).ConfigureAwait(false);
        var applied = await ApplyAsync(recommendation, record, command, cancellationToken)
            .ConfigureAwait(false);
        var restarted = applied.IsSuccess && wasRunning && !await IsRunningAsync(subject).ConfigureAwait(false)
            ? await StartAgainAsync(record).ConfigureAwait(false)
            : null;

        // 5 — Verify, by re-running the rule that raised the finding. Never by asking the
        // repair whether it worked (`14` §13.4 rule 2). Not stopped any more from here on: what was
        // changed is either checked and kept, or put back.
        var verification = await _health.RunAsync(finding.Category, CancellationToken.None).ConfigureAwait(false);
        var resolved = !StillPresent(verification, finding);

        await RecordAsync(verification).ConfigureAwait(false);

        // 6 — A repair that failed is put back. A repair that ran and did not fix it is
        // not: the steps did what the declaration says they do, and undoing them would
        // discard work while the user still has the same problem. The two are reported
        // differently because the user's next action differs.
        if (!applied.IsSuccess)
        {
            return await RollBackAsync(finding, record, point, applied, verification)
                .ConfigureAwait(false);
        }

        if (!resolved)
        {
            _log.LogWarning(
                "Repair of {Package} completed and the finding {Code} is still present",
                packageId.Value.Value,
                finding.Code);

            await ReleaseAsync(record.PackageId, point.Id).ConfigureAwait(false);

            return new RepairOutcome
            {
                Finding = finding,
                Approved = true,
                Verified = false,
                RestorePoint = point.Id,
                Verification = verification,
                Restarted = restarted,
                Result = OperationResult.Failure(Problem.Warning(
                    ProblemCodes.RepairDidNotResolve,
                    component: finding.Component)),
            };
        }

        // 7 — Worked. The point has nothing left to protect.
        await ReleaseAsync(record.PackageId, point.Id).ConfigureAwait(false);

        _log.LogInformation(
            "Repair of {Package} resolved {Code}",
            packageId.Value.Value,
            finding.Code);

        return new RepairOutcome
        {
            Finding = finding,
            Approved = true,
            Verified = true,
            RestorePoint = point.Id,
            Verification = verification,
            Restarted = restarted,
            Result = OperationResult.Success(),
        };
    }

    /// <summary>Runs the action the finding recommended.</summary>
    private async Task<OperationResult> ApplyAsync(
        RecommendedRepair recommendation,
        InstallationRecord record,
        RepairCommand command,
        CancellationToken cancellationToken)
    {
        switch (recommendation.Action)
        {
            case RepairAction.RepairInstallation:
            {
                // Through the Package Manager's own repair, so the operation passes the one
                // pipeline every state-modifying operation passes (Rule 6) and is recorded
                // like any other.
                var report = await _packages
                    .RepairAsync(
                        new RepairRequest
                        {
                            InstallationRecord = record,

                            // Carried through unread, both of them. CR-28 makes a repair
                            // whose declared steps act on the artifact retrieve it inside
                            // the Package Manager's pipeline — after that module's own
                            // approval and before its first step — so this module hands the
                            // plan over rather than resolving anything itself (Rule 3).
                            Steps = command.Steps,
                            Plan = command.Plan,
                            Artifact = command.Artifact,
                            ConfigurationFiles = command.ConfigurationFiles,
                            ServiceDefinition = command.ServiceDefinition,
                        },
                        cancellationToken)
                    .ConfigureAwait(false);

                return report.Result;
            }

            case RepairAction.ResetPackageConfiguration:
            {
                var configuration = new PackageConfiguration
                {
                    PackageId = record.PackageId,
                    Version = record.Version,
                    Values = command.ConfigurationDefaults,

                    // The revision the defaults came from, not the one the installation was
                    // recorded at. Writing the older revision would leave the file claiming
                    // to have been seeded by a declaration it was not, and the drift check
                    // would then report a problem this repair just created.
                    DeclarationRevision = command.DeclarationRevision ?? record.DeclarationRevision,
                };

                return await _configuration
                    .WriteAsync(configuration, record.InstallRoot, cancellationToken)
                    .ConfigureAwait(false);
            }

            default:
                return OperationResult.Failure(Problem.Warning(
                    ProblemCodes.RepairNotSupported,
                    component: record.PackageId.Value,
                    detail: $"no handler for {recommendation.Action}"));
        }
    }

    /// <summary>Puts back what was captured, and reports which of the two failures it was.</summary>
    private async Task<RepairOutcome> RollBackAsync(
        DiagnosticFinding finding,
        InstallationRecord record,
        RestorePoint point,
        OperationResult applied,
        DiagnosticReport verification)
    {
        var restored = await _restorePoints
            .RestoreAsync(record.PackageId, point.Id, CancellationToken.None)
            .ConfigureAwait(false);

        var problems = new List<Problem>(applied.Problems);

        if (restored.IsSuccess)
        {
            _log.LogWarning(
                "Repair of {Package} failed and was rolled back",
                record.PackageId.Value);

            // The point holds the settings and not the program, so a program that is half replaced was
            // not put back with them.
            if (!applied.IsPartial)
            {
                problems.Add(Problem.Error(ProblemCodes.RepairRolledBack, component: finding.Component));
            }

            return new RepairOutcome
            {
                Finding = finding,
                Approved = true,
                Verified = false,
                RestorePoint = point.Id,
                RolledBack = true,
                Verification = verification,
                Result = applied.IsPartial
                    ? OperationResult.Partial(applied.CompletedSteps, applied.IncompleteSteps, [.. problems])
                    : OperationResult.Failure([.. problems]),
            };
        }

        // The worst outcome the chain can produce, and it is said plainly rather than
        // folded into a generic failure: the environment is now in a state neither the
        // developer nor this application chose (Rule 13).
        _log.LogError(
            "Repair of {Package} failed and could not be rolled back",
            record.PackageId.Value);

        problems.Add(Problem.Critical(ProblemCodes.RepairRollbackFailed, component: finding.Component));
        problems.AddRange(restored.Problems);

        return new RepairOutcome
        {
            Finding = finding,
            Approved = true,
            Verified = false,
            RestorePoint = point.Id,
            RolledBack = false,
            Verification = verification,
            Result = OperationResult.Failure([.. problems]),
        };
    }

    /// <summary>
    /// Whether the finding that prompted the repair is still among what the rule reports.
    /// </summary>
    /// <remarks>
    /// Matched on code and component rather than on the whole record, because the detail
    /// text legitimately changes between runs — a count of missing files, a different
    /// listener on the port — while the problem stays the same one.
    /// </remarks>
    private static bool StillPresent(DiagnosticReport verification, DiagnosticFinding finding) =>
        verification.Findings.Any(f =>
            string.Equals(f.Code, finding.Code, StringComparison.Ordinal) &&
            string.Equals(f.Component, finding.Component, StringComparison.Ordinal));

    private ApprovalRequest BuildApproval(RecommendedRepair recommendation, InstallationRecord record) =>
        recommendation.Action switch
        {
            RepairAction.ResetPackageConfiguration => new ApprovalRequest
            {
                OperationCode = ResetConfigurationCode,
                Component = record.PackageId.Value,
                Effects =
                [
                    // Named for what the developer loses, not for what the code does. The
                    // values in that file are theirs, and this is the one repair in Wave 5
                    // that discards them.
                    new ApprovalEffect
                    {
                        Kind = ApprovalEffectKind.DiscardConfiguration,
                        Target = record.InstallRoot,
                        PackageId = record.PackageId,
                    },
                    new ApprovalEffect
                    {
                        Kind = ApprovalEffectKind.ChangeConfiguration,
                        Target = record.InstallRoot,
                        PackageId = record.PackageId,
                    },
                ],
            },

            _ => new ApprovalRequest
            {
                OperationCode = RepairInstallationCode,
                Component = record.PackageId.Value,
                Effects =
                [
                    new ApprovalEffect
                    {
                        Kind = ApprovalEffectKind.Overwrite,
                        Target = record.InstallRoot,
                        PackageId = record.PackageId,
                    },
                ],
            },
        };

    /// <summary>The installation as the Service Manager asks for it, with the settings it has now.</summary>
    private async Task<ServiceSubject> SubjectAsync(InstallationRecord record)
    {
        var read = await _configuration
            .ReadAsync(record.PackageId, record.Version, record.InstallRoot, CancellationToken.None)
            .ConfigureAwait(false);

        return new ServiceSubject
        {
            Installation = record,
            ConfigurationValues = read.Value?.Values ?? new Dictionary<string, string>(StringComparer.Ordinal),
        };
    }

    private async Task<bool> IsRunningAsync(ServiceSubject subject) =>
        (await _services.StatusAsync(subject, CancellationToken.None).ConfigureAwait(false)).IsRunning;

    private async Task<ServiceReport> StartAgainAsync(InstallationRecord record)
    {
        // Read again: a repair may have reset the settings.
        var subject = await SubjectAsync(record).ConfigureAwait(false);
        var report = await _services
            .StartAsync(new ServiceStartRequest { Subject = subject, RequestedBy = ServiceRequester.Person }, CancellationToken.None)
            .ConfigureAwait(false);

        if (!report.IsRunning)
        {
            _log.LogWarning("{Service} ran before it was repaired and did not start again", report.Name.Value);
        }

        return report;
    }

    private async Task<InstallationRecord?> FindRecordAsync(
        PackageId packageId,
        string? version,
        CancellationToken cancellationToken)
    {
        var records = await _installed.GetAsync(packageId, cancellationToken).ConfigureAwait(false);

        // A finding that named a version is repaired at that version and no other. Falling
        // back to "any installed version" would repair a copy the user never saw reported.
        return version is null
            ? records.FirstOrDefault()
            : records.FirstOrDefault(r => string.Equals(r.Version, version, StringComparison.Ordinal));
    }

    /// <summary>
    /// Records the verification run, so the state after a repair is reviewable (T-502).
    /// </summary>
    /// <remarks>
    /// A history write that fails is logged and nothing more. The repair has already
    /// happened and the user is looking at its result; turning a lost history row into a
    /// failed repair would report the wrong thing about the machine.
    /// </remarks>
    private async Task RecordAsync(DiagnosticReport verification)
    {
        var recorded = await _history
            .RecordAsync(DiagnosticRunRecord.From(Guid.NewGuid(), verification), CancellationToken.None)
            .ConfigureAwait(false);

        if (!recorded.IsSuccess)
        {
            _log.LogWarning("The verification run could not be recorded in diagnostics history");
        }
    }

    /// <summary>Releases a point whose protection is no longer needed.</summary>
    /// <remarks>
    /// Failure is logged and not reported: a point left behind costs disk and nothing else,
    /// and reporting it would turn a successful repair into a failed one over housekeeping.
    /// </remarks>
    private async Task ReleaseAsync(
        PackageId packageId,
        RestorePointId pointId)
    {
        var released = await _restorePoints
            .ReleaseAsync(packageId, pointId, CancellationToken.None)
            .ConfigureAwait(false);

        if (!released.IsSuccess)
        {
            _log.LogWarning("Restore point {PointId} could not be released", pointId);
        }
    }

    private RepairOutcome Unsupported(DiagnosticFinding finding, string detail)
    {
        _log.LogInformation("No repair available for {Code}: {Detail}", finding.Code, detail);

        return new RepairOutcome
        {
            Finding = finding,
            Approved = false,
            Verified = false,
            Result = OperationResult.Failure(Problem.Warning(
                ProblemCodes.RepairNotSupported,
                component: finding.Component,
                detail: detail)),
        };
    }
}
