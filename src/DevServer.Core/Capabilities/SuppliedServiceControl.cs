using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.ServiceManager;
using DevServer.Core.Modules.VersionManager;
using DevServer.Core.Results;
using Microsoft.Extensions.Logging;

namespace DevServer.Core.Capabilities;

/// <summary>
/// The one type that realizes <see cref="ISuppliedServiceControl"/>.
/// </summary>
/// <remarks>
/// <para>
/// It stands exactly where the Environment Manager's missing edge would have been. The module
/// hands it a <see cref="PackageId"/> and a version — the two fields a <c>SuppliedPackage</c>
/// already carries — and everything the Service Manager needs to act is resolved here, outside
/// every module namespace, so `14` §6.11 keeps the Environment Manager at its single edge.
/// </para>
/// <para>
/// <b>Every start it makes is a person's.</b> <see cref="ServiceRequester.Person"/>, always:
/// an Environment holds no Project identifier (CR-24), and the only truthful attribution for a
/// service started because someone pressed Activate is the person who pressed it (CR-16). A
/// Project starting its own services does not pass through here at all.
/// </para>
/// </remarks>
public sealed class SuppliedServiceControl : ISuppliedServiceControl
{
    /// <summary>Names this capability in a <see cref="Problem"/>, per `07`.</summary>
    private const string Component = "SuppliedServiceControl";

    private readonly IVersionManager _versions;
    private readonly IPackageConfigurationStore _configuration;
    private readonly IServiceOperations _services;
    private readonly ILogger<SuppliedServiceControl> _log;

    public SuppliedServiceControl(
        IVersionManager versions,
        IPackageConfigurationStore configuration,
        IServiceOperations services,
        ILogger<SuppliedServiceControl> log)
    {
        _versions = versions;
        _configuration = configuration;
        _services = services;
        _log = log;
    }

    /// <inheritdoc />
    public async Task<OperationResult> StartAsync(
        PackageId packageId,
        string version,
        CancellationToken cancellationToken = default)
    {
        var resolved = await ResolveAsync(packageId, version, cancellationToken).ConfigureAwait(false);

        if (resolved is not { IsSuccess: true, Value: { } subject })
        {
            return OperationResult.Failure([.. resolved.Problems]);
        }

        var report = await _services
            .StartAsync(
                new ServiceStartRequest { Subject = subject, RequestedBy = ServiceRequester.Person },
                cancellationToken)
            .ConfigureAwait(false);

        if (report.IsDeclared && !report.IsRunning)
        {
            _log.LogWarning(
                "Supplied service did not start: {Package} {Version}",
                packageId.Value,
                version);
        }

        return Carrying(
            resolved.Problems,
            ServiceOutcome.Started(report, ProblemCodes.ServiceStartFailed, Component));
    }

    /// <inheritdoc />
    public async Task<OperationResult> StopAsync(
        PackageId packageId,
        string version,
        CancellationToken cancellationToken = default)
    {
        var resolved = await ResolveAsync(packageId, version, cancellationToken).ConfigureAwait(false);

        if (resolved is not { IsSuccess: true, Value: { } subject })
        {
            return OperationResult.Failure([.. resolved.Problems]);
        }

        var report = await _services.StopAsync(subject, cancellationToken).ConfigureAwait(false);

        if (report.IsDeclared && report.IsRunning)
        {
            _log.LogWarning(
                "Supplied service did not stop: {Package} {Version}",
                packageId.Value,
                version);
        }

        return Carrying(
            resolved.Problems,
            ServiceOutcome.Stopped(report, ProblemCodes.ServiceStopFailed, Component));
    }

    /// <summary>Puts back what resolving the subject observed but did not refuse over.</summary>
    /// <remarks>
    /// <see cref="ServiceSubjectFactory"/> can succeed and still have something to say — a
    /// configuration file it could not read, a value it fell back on. Those conditions describe
    /// the service that was then started, so dropping them because the start itself went well
    /// would hide the reason a service is running with settings nobody chose.
    /// </remarks>
    private static OperationResult Carrying(
        IReadOnlyList<Problem> observed,
        OperationResult outcome) =>
        observed.Count == 0
            ? outcome
            : outcome.IsSuccess
                ? OperationResult.SuccessWithProblems([.. observed, .. outcome.Problems])
                : OperationResult.Failure([.. observed, .. outcome.Problems]);

    /// <inheritdoc />
    public async Task<OperationResult<bool>> IsRunningAsync(
        PackageId packageId,
        string version,
        CancellationToken cancellationToken = default)
    {
        var resolved = await ResolveAsync(packageId, version, cancellationToken).ConfigureAwait(false);

        if (resolved is not { IsSuccess: true, Value: { } subject })
        {
            return OperationResult<bool>.Failure([.. resolved.Problems]);
        }

        var report = await _services.StatusAsync(subject, cancellationToken).ConfigureAwait(false);

        // `IsDeclared` first. A Package with no service is not a service that is stopped, and
        // the run state of something that does not exist is not a fact to pass on.
        return report.IsDeclared
            ? OperationResult<bool>.Success(report.State == ServiceRunState.Running)
            : OperationResult<bool>.Failure(Problem.Warning(ProblemCodes.ServiceNotDeclared, packageId.Value));
    }

    private Task<OperationResult<ServiceSubject>> ResolveAsync(
        PackageId packageId,
        string version,
        CancellationToken cancellationToken) =>
        ServiceSubjectFactory.ResolveAsync(
            packageId, version, _versions, _configuration, Component, cancellationToken);
}
