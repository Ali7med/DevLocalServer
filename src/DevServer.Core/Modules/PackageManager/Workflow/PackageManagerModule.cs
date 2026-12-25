using DevServer.Core.Abstractions;
using DevServer.Core.Capabilities;
using DevServer.Core.Domain;
using DevServer.Core.Modules.RepositoryManager;
using DevServer.Core.Modules.VersionManager;
using DevServer.Core.Results;
using Microsoft.Extensions.Logging;

namespace DevServer.Core.Modules.PackageManager.Workflow;

/// <summary>
/// The Package Manager: the one type that realizes <see cref="IPackageOperations"/>.
/// </summary>
/// <remarks>
/// <para>
/// Composed of the workflows rather than containing them, so each stays independently
/// testable and none of them is reachable from outside the module. That is §6.14 rule
/// 5a in practice: the contract is the module's whole public surface, and the
/// conformance suite fails the build if another module reaches past it.
/// </para>
/// <para>
/// The only module edges used here are Package Manager → Version Manager, which `02`
/// permits. Reading the installed store directly would work and would be an edge the
/// specification does not have.
/// </para>
/// </remarks>
public sealed class PackageManagerModule : IPackageOperations
{
    private readonly OperationPipeline _pipeline;
    private readonly DiscoveryWorkflow _discovery;
    private readonly DependencyVerifier _dependencies;
    private readonly IDeclaredDependencySource _declaredDependencies;
    private readonly RemovalWorkflow _removal;
    private readonly RepairWorkflow _repair;
    private readonly InstallationWorkflow _installation;
    private readonly UpdateWorkflow _update;
    private readonly UpdateDetectionWorkflow _updateDetection;
    private readonly IVersionManager _versions;
    private readonly IPackageActivity _activity;

    public PackageManagerModule(
        IStepExecutor executor,
        IApprovalService approval,
        IEnvironmentProbe probe,
        IRestorePointService restorePoints,
        IOperationHistory history,
        IInstallationRemover remover,
        IInstallationVerifier verifier,
        IRepositoryOperations repository,
        IStepPlanResolver resolver,
        IPackageConfigurationStore configuration,
        IInstalledPackageStore installed,
        IVersionManager versions,
        IUserPathRegistry userPath,
        IDeclaredServiceSource declaredServices,
        IDeclaredDependencySource declaredDependencies,
        IServiceRegistry serviceRegistry,
        IClock clock,
        ILogger<PackageManagerModule> log,
        IPackageActivity? activity = null)
    {
        _activity = activity ?? new PackageActivity();
        _versions = versions;
        _pipeline = new OperationPipeline(executor, approval, restorePoints, history, clock, log);
        _discovery = new DiscoveryWorkflow(probe, log);
        _dependencies = new DependencyVerifier(versions);
        _declaredDependencies = declaredDependencies;

        // CR-3. Two outward capabilities and no module edge: `02` draws none from here to the
        // Service Manager, and registering is an act of an installation and a removal rather
        // than of the module that starts and stops things.
        var services = new ServiceRegistrar(declaredServices, serviceRegistry, _activity, log);

        _removal = new RemovalWorkflow(_pipeline, remover, versions, userPath, services, configuration, log);
        // Repair takes the retrieval and resolution contracts installation takes, because
        // CR-28 makes it the same operation shape: its declared steps act on the artifact,
        // so it retrieves through the same Repository Manager edge and resolves late.
        _repair = new RepairWorkflow(_pipeline, repository, resolver, verifier, configuration, services, log);
        _installation = new InstallationWorkflow(
            _pipeline, repository, resolver, configuration, installed, versions, userPath,
            declaredDependencies, services, remover, clock, log);
        _update = new UpdateWorkflow(_installation, configuration, log);

        // Detection takes the same two module contracts the rest of this module uses, and
        // no new dependency: an update's candidates come from the Repository Manager and
        // what is installed comes from the Version Manager, both edges `02` already draws.
        _updateDetection = new UpdateDetectionWorkflow(repository, versions, log);
    }

    /// <summary>Answers whether a newer version can be had, and which one an update would take.</summary>
    /// <remarks>
    /// Deliberately separate from <see cref="UpdateAsync"/> and deliberately not folded into
    /// it. Detection changes nothing and needs no approval; an update changes the machine and
    /// needs one. A call that did both would ask the user to approve an operation before they
    /// had been told whether there was one to perform.
    /// </remarks>
    public Task<UpdateAvailability> AvailableUpdateAsync(
        PackageId packageId,
        CancellationToken cancellationToken = default) =>
        _updateDetection.RunAsync(packageId, cancellationToken);

    public async Task<InstallReport> InstallAsync(
        InstallRequest request,
        IProgress<RetrievalProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        using var work = _activity.Begin(request.PackageId, PackageWorkKind.Install, cancellationToken);

        return await _installation.RunAsync(request, progress: progress, cancellationToken: work.Token).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public ApprovalRequest DescribeInstall(InstallRequest request) => _installation.Describe(request);

    public async Task<UpdateReport> UpdateAsync(
        UpdateRequest request,
        IProgress<RetrievalProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        using var work = _activity.Begin(request.Target.PackageId, PackageWorkKind.Update, cancellationToken);

        return await _update.RunAsync(request, progress, work.Token).ConfigureAwait(false);
    }

    public Task<OperationResult> ExecuteAsync(
        PackageOperationRequest request,
        CancellationToken cancellationToken = default) =>
        _pipeline.ExecuteAsync(request, cancellationToken: cancellationToken);

    public async Task<RemovalReport> RemoveAsync(
        RemovalRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        using var work = _activity.Begin(request.InstallationRecord.PackageId, PackageWorkKind.Remove, cancellationToken);

        return await _removal.RunAsync(request, work.Token).ConfigureAwait(false);
    }

    public async Task<RepairReport> RepairAsync(
        RepairRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        using var work = _activity.Begin(request.InstallationRecord.PackageId, PackageWorkKind.Repair, cancellationToken);

        return await _repair.RunAsync(request, work.Token).ConfigureAwait(false);
    }

    public Task<DiscoveryOutcome> DiscoverAsync(
        DiscoveryRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        return _discovery.RunAsync(request, cancellationToken);
    }

    public Task<DependencyReport> VerifyDependenciesAsync(
        DependencyCheckRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        return _dependencies.VerifyAsync(request, cancellationToken);
    }

    public async Task<OperationResult<DependencyReport>> VerifyOwnDependenciesAsync(
        PackageId packageId,
        CancellationToken cancellationToken = default)
    {
        var declared = _declaredDependencies.Own(packageId);

        if (declared.Value is not { } dependencies)
        {
            return OperationResult<DependencyReport>.Failure([.. declared.Problems]);
        }

        var request = new DependencyCheckRequest
        {
            PackageId = packageId,
            Requires = dependencies.Requires,
            ConflictsWith = dependencies.ConflictsWith,
        };

        var report = await _dependencies.VerifyAsync(request, cancellationToken).ConfigureAwait(false);

        return OperationResult<DependencyReport>.Success(report);
    }

    public async Task<PackageStatus> StatusAsync(
        PackageId packageId,
        CancellationToken cancellationToken = default)
    {
        var installed = await _versions.InstalledAsync(packageId, cancellationToken).ConfigureAwait(false);

        if (installed.Count == 0)
        {
            // Available, not Removed: nothing is installed and nothing was removed. The
            // distinction matters because Removed is a recorded outcome (`03`), and
            // reporting it for a Package that was never installed would invent history.
            return new PackageStatus
            {
                PackageId = packageId,
                State = PackageState.Available,
            };
        }

        var resolved = await _versions.ResolveAsync(packageId, null, cancellationToken)
            .ConfigureAwait(false);

        return new PackageStatus
        {
            PackageId = packageId,

            // Ready rather than Running: this module knows what is installed, not what is
            // executing. Running belongs to the Service Manager, which arrives in Phase 3,
            // and claiming it here would be a state nothing had observed.
            State = PackageState.Ready,
            ResolvedVersion = resolved.Value?.Version,
            InstalledVersions = [.. installed.Select(record => record.Version)],
        };
    }
}
