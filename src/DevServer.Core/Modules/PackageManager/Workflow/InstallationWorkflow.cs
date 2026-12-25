using System.Collections.Concurrent;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.RepositoryManager;
using DevServer.Core.Modules.VersionManager;
using DevServer.Core.Results;
using Microsoft.Extensions.Logging;

namespace DevServer.Core.Modules.PackageManager.Workflow;

/// <summary>
/// Installs one version: approve, retrieve and verify, run the declared steps, seed
/// configuration, record what happened.
/// </summary>
/// <remarks>
/// <para>
/// The order is the design, and each boundary in it exists because of a specific way the
/// obvious order goes wrong.
/// </para>
/// <para>
/// <b>Approval before retrieval</b>, so a declined installation costs the user nothing but
/// the question. <b>Verification before the first step</b>, so nothing unverified is ever
/// unpacked (Section 12.5 rule 3) — and because verification lives inside
/// <see cref="IArtifactSource"/>, there is no arrangement of this workflow that could skip
/// it. <b>The record last</b>, because a record written before the steps describes an
/// installation that may not exist, and every later operation would act on it.
/// </para>
/// <para>
/// Installation captures no restore point, by decision (CR-23): it creates a root that did
/// not exist, and its undo is deleting that derived root. What makes that safe is that the
/// root is derived rather than chosen — a failed installation cannot have written anywhere
/// else that this workflow would then have to find.
/// </para>
/// </remarks>
internal sealed class InstallationWorkflow
{
    /// <summary>
    /// The declared operation name. A literal because operation names are declared data
    /// owned by the Package Definition layer; importing that layer's constants here would
    /// make the Core depend on the declaration format (Rule 3).
    /// </summary>
    internal const string OperationName = "install";

    private readonly OperationPipeline _pipeline;

    /// <summary>
    /// The Repository Manager, reached through its published contract.
    /// </summary>
    /// <remarks>
    /// Not <see cref="IArtifactSource"/> directly, though that would work. `02` draws one
    /// edge into the Repository Manager and it comes from here; Section 12.2 gives that
    /// module a single contract covering all four of `06`'s responsibilities, retrieval
    /// among them. Reaching past it to the transport would leave the edge true in the
    /// diagram and absent from the code, which is the state the conformance suite exists to
    /// make impossible.
    /// </remarks>
    private readonly IRepositoryOperations _repository;

    /// <summary>
    /// Turns the request's plan into steps, once there is something to resolve against.
    /// </summary>
    /// <remarks>
    /// The seam that makes this workflow possible at all. The steps of every shipped
    /// install act on the retrieved artifact, and the artifact is retrieved here, after
    /// approval — so nothing outside this workflow is in a position to resolve them, and
    /// the Core is not allowed to (Rule 3). This contract is asked at the one moment both
    /// the versioned root and the artifact path are known.
    /// </remarks>
    private readonly IStepPlanResolver _resolver;
    private readonly IPackageConfigurationStore _configuration;
    private readonly IInstalledPackageStore _installed;
    private readonly IVersionManager _versions;

    /// <summary>
    /// The user's executable search path, for Packages that declare Shared placement.
    /// </summary>
    /// <remarks>
    /// An outward capability rather than something this workflow does itself (`14` §8.2
    /// Category A): the mechanism is the operating system's user environment block, and a
    /// module that wrote it directly would be L4 reaching into L1.
    /// </remarks>
    private readonly IUserPathRegistry _userPath;

    /// <summary>What a shared tool needs beside it before its command can run.</summary>
    private readonly IDeclaredDependencySource _dependencies;

    /// <summary>
    /// The Windows service this Package exposes, if it exposes one (CR-3).
    /// </summary>
    /// <remarks>
    /// Registration belongs to the installation and not to a step: a step that raised a
    /// consent prompt would interrupt an operation the user has already approved. It happens
    /// after the declared steps, because the definition points at files the steps put there.
    /// </remarks>
    private readonly ServiceRegistrar _services;

    /// <summary>Takes away the folder of an installation that did not finish.</summary>
    private readonly IInstallationRemover _remover;

    private readonly IClock _clock;
    private readonly ILogger _log;

    /// <summary>
    /// One installation at a time in each folder. A project that is made and a page can both ask for the
    /// same version, and the one that was stopped then took away the folder the other had just filled.
    /// </summary>
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _folders = new(StringComparer.OrdinalIgnoreCase);

    public InstallationWorkflow(
        OperationPipeline pipeline,
        IRepositoryOperations repository,
        IStepPlanResolver resolver,
        IPackageConfigurationStore configuration,
        IInstalledPackageStore installed,
        IVersionManager versions,
        IUserPathRegistry userPath,
        IDeclaredDependencySource dependencies,
        ServiceRegistrar services,
        IInstallationRemover remover,
        IClock clock,
        ILogger log)
    {
        _pipeline = pipeline;
        _repository = repository;
        _resolver = resolver;
        _configuration = configuration;
        _installed = installed;
        _versions = versions;
        _userPath = userPath;
        _dependencies = dependencies;
        _services = services;
        _remover = remover;
        _clock = clock;
        _log = log;
    }

    /// <summary>Runs an installation, or the installing half of an update.</summary>
    /// <param name="request">What to install.</param>
    /// <param name="operationName">
    /// The declared operation this is running as. An update reuses this path rather than
    /// copying it, because an update <em>is</em> an installation of a new version (`17`
    /// §4.4) — and two code paths that must stay identical are two code paths that will
    /// not. What differs is the name in the history row and the effects in the approval.
    /// </param>
    /// <param name="additionalEffects">
    /// Effects no declared step describes. An update names the configuration values it is
    /// carrying forward and the ones it cannot (CR-25).
    /// </param>
    /// <param name="progress">Retrieval progress, when a caller wants it.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    public async Task<InstallReport> RunAsync(
        InstallRequest request,
        string operationName = OperationName,
        IReadOnlyList<ApprovalEffect>? additionalEffects = null,
        IProgress<RetrievalProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        SemaphoreSlim? held = null;

        try
        {
            return await RunAsync(request, operationName, additionalEffects, progress, TakeAsync, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            held?.Release();
        }

        async Task TakeAsync(string root, CancellationToken token)
        {
            var folder = _folders.GetOrAdd(root, _ => new SemaphoreSlim(1));
            await folder.WaitAsync(token).ConfigureAwait(false);
            held = folder;
        }
    }

    /// <param name="take">Called when the installation takes its folder in hand. It may wait for another one to let go.</param>
    private async Task<InstallReport> RunAsync(
        InstallRequest request,
        string operationName,
        IReadOnlyList<ApprovalEffect>? additionalEffects,
        IProgress<RetrievalProgress>? progress,
        Func<string, CancellationToken, Task> take,
        CancellationToken cancellationToken)
    {
        // Precondition. Installing over an existing version would overwrite an installation
        // another Project may be resolving to right now, and it would do so without a
        // restore point — because installation, correctly, captures none. Update is the
        // operation for replacing something; this one refuses.
        var existing = await _versions.InstalledAsync(request.PackageId, cancellationToken)
            .ConfigureAwait(false);

        if (existing.Any(record => string.Equals(record.Version, request.Version, StringComparison.Ordinal)))
        {
            return Stopped(
                request,
                OperationResult.Failure(Problem.Error(
                    ProblemCodes.PackageVersionAlreadyInstalled,
                    request.PackageId.Value,
                    request.Version)));
        }

        // CR-30. The only branch this module takes on placement, and it takes it on the
        // declared value rather than on anything about the Package — no identity, no type.
        // Both destinations are derived by the Version Manager so that neither can be
        // composed out of the other's base by a caller.
        string root;

        if (request.Placement == PackagePlacement.Shared)
        {
            if (string.IsNullOrWhiteSpace(request.SharedProgramsRoot))
            {
                // Refused rather than installed into the packages root. A shared tool put
                // there would be off the user's PATH — working, invisible, and reported as a
                // success, which is the failure a developer cannot diagnose.
                return Stopped(
                    request,
                    OperationResult.Failure(Problem.Error(
                        ProblemCodes.SharedProgramsRootMissing,
                        request.PackageId.Value)));
            }

            root = _versions.SharedRoot(request.SharedProgramsRoot, request.PackageId);
        }
        else
        {
            root = _versions.VersionedRoot(request.PackagesRoot, request.PackageId, request.Version);
        }

        RetrievedArtifact? artifact = null;

        // Whether the folder came to be by this installation, and whether anything knows of it.
        var isOwnRoot = false;
        var isRecorded = false;

        // The record is built here as well as at the end, and the duplication is deliberate:
        // this is the earliest point at which the installed root and the identity are both
        // known, and the approval has to name the service registration *before* the user
        // consents rather than surprise them with a consent prompt after they already did.
        var effects = EffectsOf(request, root, additionalEffects);

        var result = await _pipeline.ExecuteAsync(
            OperationOf(request, operationName) with { Overwrites = request.Placement == PackagePlacement.Shared && existing.Count > 0 },
            derivedWork: async _ =>
            {
                // Not stopped any more, here or below: the files are in place, and an installation
                // nobody recorded is one that cannot be used, repaired or removed.
                //
                // After the steps, not before: configuration seeded into a root the steps
                // failed to create would be a settings file describing an installation
                // that is not there.
                var written = await SeedConfigurationAsync(request, root).ConfigureAwait(false);

                if (!written.IsSuccess)
                {
                    return written;
                }

                var recorded = await RecordAsync(request, root).ConfigureAwait(false);
                isRecorded = recorded.IsSuccess;

                return recorded;
            },
            prepare: async token =>
            {
                var retrieved = await _repository.RetrieveAsync(
                    new ArtifactRequest
                    {
                        PackageId = request.PackageId,
                        Version = request.Version,
                        Location = request.Location,
                        AlternativeLocations = request.AlternativeLocations,
                        IntegrityReference = request.IntegrityReference,
                    },
                    progress,
                    token).ConfigureAwait(false);

                artifact = retrieved.Value;

                if (!retrieved.IsSuccess || retrieved.Value is null)
                {
                    return retrieved.IsCancelled ? OperationResult<IReadOnlyList<ResolvedStep>>.Cancelled() : OperationResult<IReadOnlyList<ResolvedStep>>.Failure([.. retrieved.Problems]);
                }

                // Resolution, at the only point it can happen: the artifact has been
                // retrieved and — because verification lives inside retrieval (§12.5 rule
                // 3, §12.6) — already verified, and the versioned root was derived before
                // any of this began. Failing here runs no step at all, so the environment
                // is exactly as it was; the shipped catalog fails closed on this path
                // today, and that refusal is the correct outcome rather than a gap.
                var additions = await AdditionRetrieval
                    .RetrieveAsync(_repository, request.Plan, token)
                    .ConfigureAwait(false);

                if (additions.Value is not { } additionPaths)
                {
                    return additions.IsCancelled ? OperationResult<IReadOnlyList<ResolvedStep>>.Cancelled() : OperationResult<IReadOnlyList<ResolvedStep>>.Failure([.. additions.Problems]);
                }

                try
                {
                    await take(root, token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return OperationResult<IReadOnlyList<ResolvedStep>>.Cancelled();
                }

                // Asked again: another one may have just finished what this one was waiting for.
                if ((await _versions.InstalledAsync(request.PackageId, CancellationToken.None).ConfigureAwait(false))
                    .Any(record => string.Equals(record.Version, request.Version, StringComparison.Ordinal)))
                {
                    return OperationResult<IReadOnlyList<ResolvedStep>>.Failure(Problem.Error(
                        ProblemCodes.PackageVersionAlreadyInstalled, request.PackageId.Value, request.Version));
                }

                isOwnRoot = !_remover.HasRoot(BuildRecord(request, root));

                return _resolver.Resolve(
                    request.Plan,
                    new StepResolutionRequest
                    {
                        VersionedRoot = root,
                        ArtifactPath = retrieved.Value.LocalPath,
                        AdditionPaths = additionPaths,
                        PreviousRoot = request.PreviousRoot,
                    });
            },
            additionalEffects: effects,
            cancellationToken: cancellationToken).ConfigureAwait(false);

        if (!result.IsSuccess)
        {
            _log.LogWarning(
                "Installation of {Package} {Version} did not complete",
                request.PackageId.Value,
                request.Version);

            if (isOwnRoot && !isRecorded && MayDiscard(request))
            {
                await DiscardAsync(request, root).ConfigureAwait(false);
            }
        }
        else
        {
            if (request.Placement == PackagePlacement.Shared)
            {
                result = await CompleteSharedAsync(request, root, result).ConfigureAwait(false);
            }
            else if (request.OnPath && await _versions.DefaultVersionAsync(request.PackageId, CancellationToken.None).ConfigureAwait(false) is null)
            {
                // Installed and working either way, so this is reported and never fails it.
                var made = await _versions.MakeDefaultAsync(request.PackageId, request.Version, CancellationToken.None).ConfigureAwait(false);
                result = made.Problems.Count == 0 ? result : OperationResult.SuccessWithProblems([.. result.Problems, .. made.Problems]);
            }

            result = await CompleteServiceAsync(request, root, result).ConfigureAwait(false);
        }

        return new InstallReport
        {
            PackageId = request.PackageId,
            Version = request.Version,
            Result = result,
            InstalledRoot = root,
            Record = result.IsSuccess ? BuildRecord(request, root) : null,
            FromCache = artifact?.FromCache ?? false,
        };
    }

    /// <summary>
    /// The two things a shared installation owes once its files are in place: the user's
    /// search path points at it, and no earlier version is still recorded.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>After the installation succeeded, never before.</b> CR-30 and Rule 13: registering
    /// a path to a directory that an interrupted install left half-populated, or forgetting
    /// the version the developer is still using, would leave them worse off than before they
    /// started.
    /// </para>
    /// <para>
    /// Neither failure here fails the installation. The files are installed and working; a
    /// search path that could not be written and a record that could not be forgotten are
    /// both reported alongside a success, because calling this a failed installation would
    /// be false and would invite the user to install it again.
    /// </para>
    /// </remarks>
    private async Task<OperationResult> CompleteSharedAsync(
        InstallRequest request,
        string root,
        OperationResult result)
    {
        var problems = new List<Problem>(result.Problems);

        var registered = _userPath.Register(root);

        if (!registered.IsSuccess)
        {
            problems.AddRange(registered.Problems);
        }

        problems.AddRange(await ReachDependenciesAsync(request.PackageId).ConfigureAwait(false));

        // Exactly one version of a shared Package exists, so any other record is describing
        // a directory this installation has just overwritten. Left in place it would offer
        // the user a removal or a repair of something that is no longer there.
        var superseded = await _installed.GetAsync(request.PackageId, CancellationToken.None).ConfigureAwait(false);

        foreach (var record in superseded)
        {
            if (string.Equals(record.Version, request.Version, StringComparison.Ordinal))
            {
                continue;
            }

            var forgotten = await _installed
                .RemoveAsync(request.PackageId, record.Version, CancellationToken.None)
                .ConfigureAwait(false);

            if (!forgotten.IsSuccess)
            {
                problems.AddRange(forgotten.Problems);
            }
        }

        return problems.Count == 0
            ? result
            : OperationResult.SuccessWithProblems([.. problems]);
    }

    /// <summary>
    /// Makes what a shared tool depends on answer from the search path, where nothing does yet.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A shared tool is run by typing its name, and so is whatever it starts: Composer's
    /// launcher calls <c>php</c>. A Package that keeps its versions side by side is installed
    /// off the search path until the user picks one, so Composer could install successfully and
    /// then fail on its first use with "php is not recognized".
    /// </para>
    /// <para>
    /// <b>Only when nothing answers.</b> A default the user already chose stays, and so does a
    /// copy of their own that the search path finds: in both cases the tool works, and changing
    /// which one runs is not something an installation of another Package may do.
    /// </para>
    /// </remarks>
    private async Task<IReadOnlyList<Problem>> ReachDependenciesAsync(PackageId packageId)
    {
        var declared = _dependencies.Own(packageId);

        if (declared.Value is not { } dependencies)
        {
            return declared.Problems;
        }

        var problems = new List<Problem>();

        foreach (var requirement in dependencies.Requires)
        {
            var current = await _versions
                .DefaultVersionAsync(requirement.PackageId, CancellationToken.None)
                .ConfigureAwait(false);

            if (current is not null)
            {
                continue;
            }

            var installed = await _versions
                .InstalledAsync(requirement.PackageId, CancellationToken.None)
                .ConfigureAwait(false);

            // Newest first, which is the order the Version Manager answers in.
            var chosen = installed.FirstOrDefault(record =>
                PackageVersion.Satisfies(record.Version, requirement.Minimum, requirement.Maximum));

            if (chosen is null || _userPath.Shadowing(chosen.InstallRoot) is not null)
            {
                continue;
            }

            var made = await _versions
                .MakeDefaultAsync(requirement.PackageId, chosen.Version, CancellationToken.None)
                .ConfigureAwait(false);

            problems.AddRange(made.Problems);

            _log.LogInformation(
                "Made {Package} {Version} the default, because {Dependant} runs it",
                requirement.PackageId.Value,
                chosen.Version,
                packageId.Value);
        }

        return problems;
    }

    /// <summary>What the user is asked before an installation, for whoever asks about several at once.</summary>
    internal ApprovalRequest Describe(InstallRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var root = request.Placement == PackagePlacement.Shared && !string.IsNullOrWhiteSpace(request.SharedProgramsRoot)
            ? _versions.SharedRoot(request.SharedProgramsRoot, request.PackageId)
            : _versions.VersionedRoot(request.PackagesRoot, request.PackageId, request.Version);

        return OperationPipeline.Describe(OperationOf(request, OperationName), EffectsOf(request, root, additionalEffects: null));
    }

    private static PackageOperationRequest OperationOf(InstallRequest request, string operationName) => new()
    {
        PackageId = request.PackageId,
        Operation = operationName,
        Version = request.Version,

        // The plan, not steps. There are no steps yet and there cannot be: the
        // artifact they act on is retrieved after the user approves. The
        // pipeline describes the plan to the user, then takes the resolved steps
        // from preparation and checks them against what it described.
        Plan = request.Plan,
        DeclarationRevision = request.DeclarationRevision,
    };

    private IReadOnlyList<ApprovalEffect> EffectsOf(InstallRequest request, string root, IReadOnlyList<ApprovalEffect>? additionalEffects) =>
        WithServiceEffect(request, BuildRecord(request, root), [.. additionalEffects ?? [], .. AdditionRetrieval.Effects(request.Plan)]);

    /// <summary>
    /// Names the service registration in the approval, when there is one to name.
    /// </summary>
    /// <remarks>
    /// CR-13 revision 2 consequence 2: the consent prompt Windows raises is a second approval
    /// and not a substitute for this one. The prompt names an executable and says nothing
    /// about a Package, so an installation whose only warning was the prompt would have the
    /// user consent to something described in the operating system's words rather than in
    /// this application's.
    /// </remarks>
    private IReadOnlyList<ApprovalEffect> WithServiceEffect(
        InstallRequest request,
        InstallationRecord record,
        IReadOnlyList<ApprovalEffect>? additionalEffects)
    {
        if (!_services.Declares(record, request.ConfigurationDefaults))
        {
            return additionalEffects ?? [];
        }

        return
        [
            .. additionalEffects ?? [],
            new ApprovalEffect
            {
                Kind = ApprovalEffectKind.RegisterService,
                Target = ServiceName.Derive(request.PackageId, request.Version).Value,
                PackageId = request.PackageId,
            },
        ];
    }

    /// <summary>
    /// Registers the Windows service this installation exposes, if it exposes one.
    /// </summary>
    /// <remarks>
    /// <para>
    /// After the installation succeeded, never before, for the reason
    /// <see cref="CompleteSharedAsync"/> gives: a service entry pointing into a root that an
    /// interrupted install left half-populated is a machine-wide registration of something
    /// that does not work, and Windows would keep trying it.
    /// </para>
    /// <para>
    /// A failure here does not fail the installation. The files are in place and working;
    /// what the user does not have is a service they can control — including when they simply
    /// declined the elevation prompt, which CR-13 revision 2 requires to stay an ordinary
    /// answer. Reporting a failed installation would be false and would invite them to
    /// install it again.
    /// </para>
    /// </remarks>
    private async Task<OperationResult> CompleteServiceAsync(
        InstallRequest request,
        string root,
        OperationResult result)
    {
        var problems = await _services
            .EnsureAsync(BuildRecord(request, root), request.ConfigurationDefaults)
            .ConfigureAwait(false);

        return problems.Count == 0
            ? result
            : OperationResult.SuccessWithProblems([.. result.Problems, .. problems]);
    }

    /// <summary>
    /// Whether what a half-finished installation wrote is only in its own folder. An installer that puts
    /// a shared tool in place also tells Windows about it, and only its own uninstaller undoes that.
    /// </summary>
    private static bool MayDiscard(InstallRequest request) =>
        request.Placement != PackagePlacement.Shared || request.Plan.Steps.All(step => step.Kind != "runInstaller");

    /// <summary>
    /// Takes away the folder of an installation that did not finish. Nothing records it, so nothing
    /// else ever would, and it can be hundreds of megabytes.
    /// </summary>
    private async Task DiscardAsync(InstallRequest request, string root)
    {
        // Without the paths outside the folder: this one has not come far enough to have made them.
        var outcome = await _remover
            .DeleteAsync(BuildRecord(request, root) with { CreatedPaths = [] }, CancellationToken.None)
            .ConfigureAwait(false);

        if (!outcome.IsComplete)
        {
            _log.LogWarning(
                "The unfinished folder of {Package} {Version} could not be taken away completely: {Root}",
                request.PackageId.Value,
                request.Version,
                root);
        }
    }

    private async Task<OperationResult> SeedConfigurationAsync(
        InstallRequest request,
        string root) =>
        await _configuration.WriteAsync(
            new PackageConfiguration
            {
                PackageId = request.PackageId,
                Version = request.Version,
                Values = request.ConfigurationDefaults,
                DeclarationRevision = request.DeclarationRevision,
            },
            root,
            CancellationToken.None).ConfigureAwait(false);

    private async Task<OperationResult> RecordAsync(
        InstallRequest request,
        string root) =>
        await _installed.AddAsync(BuildRecord(request, root), CancellationToken.None).ConfigureAwait(false);

    /// <summary>
    /// Builds the record of what this installation did.
    /// </summary>
    /// <remarks>
    /// <see cref="InstallationRecord.CreatedPaths"/> carries only what was created
    /// <em>outside</em> the versioned root. Everything inside it is removed with the root,
    /// and enumerating an extracted archive would put hundreds of rows in the operational
    /// store to describe something already derivable from the root itself.
    /// </remarks>
    private InstallationRecord BuildRecord(InstallRequest request, string root) => new()
    {
        PackageId = request.PackageId,
        Version = request.Version,
        InstallRoot = root,
        DataDirectory = request.DataDirectory,
        DeclarationRevision = request.DeclarationRevision,
        InstalledAt = _clock.UtcNow,
        CreatedPaths = request.ExternalPaths,
    };

    private static InstallReport Stopped(InstallRequest request, OperationResult result) => new()
    {
        PackageId = request.PackageId,
        Version = request.Version,
        Result = result,
    };
}
