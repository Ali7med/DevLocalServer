using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.VersionManager;
using DevServer.Core.Results;
using Microsoft.Extensions.Logging;

namespace DevServer.Core.Modules.PackageManager.Workflow;

/// <summary>
/// Removes one installed version: declared steps first, then the derived deletion.
/// </summary>
/// <remarks>
/// <para>
/// The order is the design. A vendor uninstaller has to run while its files are still
/// there, so anything the declaration says must happen first, and only then does the
/// deletion derived from the installation record run. Doing it the other way round would
/// leave an uninstaller to run against a directory that no longer exists.
/// </para>
/// <para>
/// Both halves travel through the one pipeline (Rule 6), so the deletion is covered by
/// the same approval, the same restore point and the same history row as everything else.
/// A removal that deleted files outside the pipeline would be a removal without a restore
/// point, and it would have been written that way because deletion "obviously" needs no
/// steps.
/// </para>
/// </remarks>
internal sealed class RemovalWorkflow
{
    /// <summary>
    /// The declared operation name. A literal because the set of operation names is
    /// declared data owned by the Package Definition layer, and a Core that imported that
    /// layer's constants would be a Core that depends on the declaration format (Rule 3).
    /// </summary>
    private const string OperationName = "remove";

    private readonly OperationPipeline _pipeline;
    private readonly IInstallationRemover _remover;
    private readonly IVersionManager _versions;

    /// <summary>
    /// The user's search path, so a removal takes its entry off again (CR-30).
    /// </summary>
    /// <remarks>
    /// A removal that deletes the files and leaves the entry produces a search path
    /// pointing at a directory that no longer exists — harmless to the shell, and
    /// permanently misleading to anyone reading their own <c>PATH</c>.
    /// </remarks>
    private readonly IUserPathRegistry _userPath;

    /// <summary>
    /// The service entry, so a removal takes that off too (CR-3(a)).
    /// </summary>
    /// <remarks>
    /// The same defect class as the abandoned <c>PATH</c> entry above, and the worse instance
    /// of it: a search path pointing at a deleted directory misleads whoever reads it, while
    /// a service entry pointing at one is retried by Windows at every boot.
    /// </remarks>
    private readonly ServiceRegistrar _services;

    private readonly IPackageConfigurationStore _configuration;

    private readonly ILogger _log;

    public RemovalWorkflow(
        OperationPipeline pipeline,
        IInstallationRemover remover,
        IVersionManager versions,
        IUserPathRegistry userPath,
        ServiceRegistrar services,
        IPackageConfigurationStore configuration,
        ILogger log)
    {
        _pipeline = pipeline;
        _remover = remover;
        _versions = versions;
        _userPath = userPath;
        _services = services;
        _configuration = configuration;
        _log = log;
    }

    public async Task<RemovalReport> RunAsync(
        RemovalRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var record = request.InstallationRecord;
        RemovalOutcome? deletion = null;

        var result = await _pipeline.ExecuteAsync(
            new PackageOperationRequest
            {
                PackageId = record.PackageId,
                Operation = OperationName,
                Version = record.Version,
                Steps = request.Steps,
                InstallationRecord = record,
                ConfigurationFiles = request.ConfigurationFiles,
                ServiceDefinition = request.ServiceDefinition,
                DeclarationRevision = record.DeclarationRevision,
            },
            derivedWork: async token =>
            {
                // The last moment it can still be stopped. From here on it is finished whatever the
                // user presses: half a program with its record gone, or the reverse, helps nobody.
                if (token.IsCancellationRequested)
                {
                    return OperationResult.Cancelled();
                }

                // CR-3(a), and first: the entry has to go before the files it points at do.
                // The reverse order is the defect being prevented: an entry for a program that is no
                // longer on disk.
                var before = _services.Entry(record);
                var settings = await _configuration
                    .ReadAsync(record.PackageId, record.Version, record.InstallRoot, CancellationToken.None)
                    .ConfigureAwait(false);
                var deregistered = await _services.RemoveAsync(record).ConfigureAwait(false);

                if (deregistered.Count > 0)
                {
                    // Refused before anything is deleted. The alternative — delete anyway — is the
                    // stranded entry itself, or a running server without its files.
                    return OperationResult.Failure([.. deregistered]);
                }

                deletion = await _remover.DeleteAsync(record, CancellationToken.None).ConfigureAwait(false);

                if (deletion.Problems.Count > 0)
                {
                    // The record stays. Files that could not be deleted must remain
                    // reachable by a second attempt, and forgetting them here would strand
                    // them: unreachable by removal, unreachable by repair, and invisible
                    // until the user finds the directory by hand. The same goes for its service.
                    var kept = await _services
                        .KeepAsync(record, before, settings.Value?.Values ?? new Dictionary<string, string>())
                        .ConfigureAwait(false);

                    return OperationResult.Failure([.. deletion.Problems, .. kept]);
                }

                // CR-30. The directory is gone, so its entry on the user's search path now
                // points at nothing. Unconditional rather than conditional on placement: the
                // record does not carry it, Remove is idempotent, and a Managed root was
                // never registered — so removing it is a no-op for every Package that is not
                // Shared.
                //
                // The defect this closes was observed: a shared installation was removed and
                // its PATH entry stayed behind, leaving the user's shell searching a folder
                // that no longer existed.
                var unregistered = _userPath.Remove(record.InstallRoot);

                if (!unregistered.IsSuccess)
                {
                    // Reported, not fatal. The files are gone, which is what the user asked
                    // for; a stale search-path entry is a leftover to tell them about rather
                    // than a reason to call the removal failed and invite a second one.
                    _log.LogWarning(
                        "Removed {Package} {Version} but could not take {Root} off the user path",
                        record.PackageId.Value,
                        record.Version,
                        record.InstallRoot);
                }

                var forgotten = await _versions.ForgetAsync(record.PackageId, record.Version, CancellationToken.None)
                    .ConfigureAwait(false);

                return forgotten.IsSuccess && !unregistered.IsSuccess
                    ? OperationResult.SuccessWithProblems([.. unregistered.Problems])
                    : forgotten;
            },
            additionalEffects: Effects(request, _services.IsRegistered(record)),
            cancellationToken: cancellationToken).ConfigureAwait(false);

        if (deletion is { Retained.Count: > 0 })
        {
            _log.LogInformation(
                "Removal of {Package} {Version} retained {Count} path(s)",
                record.PackageId.Value,
                record.Version,
                deletion.Retained.Count);
        }

        return new RemovalReport
        {
            PackageId = record.PackageId,
            Version = record.Version,
            Result = result,
            Retained = deletion?.Retained ?? [],
            Dependants = request.Dependants,
        };
    }

    /// <summary>
    /// The effects no declared step describes: the deletion itself, and every Package
    /// that will be left requiring something absent.
    /// </summary>
    /// <remarks>
    /// The dependants are named rather than used to block (CR-14 rule 5). It is the user's
    /// machine; what they may not have is a removal that happens without saying what it
    /// breaks. Listing them as effects rather than as a separate warning means they appear
    /// in the same place as everything else the user is approving — a second channel is a
    /// channel someone will forget to read.
    /// </remarks>
    private static IReadOnlyList<ApprovalEffect> Effects(RemovalRequest request, bool isRegistered)
    {
        var record = request.InstallationRecord;

        var effects = new List<ApprovalEffect>
        {
            new()
            {
                Kind = ApprovalEffectKind.Delete,
                Target = record.InstallRoot,
                PackageId = record.PackageId,
            },
        };

        // Named only when there is an entry to take away, and asked of the machine rather
        // than of the declaration — so a removal names what will actually happen on this
        // machine rather than what the current catalog says should be there.
        if (isRegistered)
        {
            effects.Add(new ApprovalEffect
            {
                Kind = ApprovalEffectKind.DeregisterService,
                Target = ServiceName.Derive(record.PackageId, record.Version).Value,
                PackageId = record.PackageId,
            });
        }

        effects.AddRange(request.Dependants.Select(dependant => new ApprovalEffect
        {
            Kind = ApprovalEffectKind.BreakDependency,
            Target = dependant.Value,
            PackageId = record.PackageId,
        }));

        return effects;
    }
}
