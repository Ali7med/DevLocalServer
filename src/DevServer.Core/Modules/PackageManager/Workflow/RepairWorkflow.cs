using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.RepositoryManager;
using DevServer.Core.Results;
using Microsoft.Extensions.Logging;

namespace DevServer.Core.Modules.PackageManager.Workflow;

/// <summary>
/// Repairs one installed version through the pipeline, then checks that it worked.
/// </summary>
/// <remarks>
/// <para>
/// The check is the part that is easy to leave out, and the only part that distinguishes
/// this from running some steps. `13` slice 2.13 requires repair to be verified
/// afterwards because `07`'s whole purpose fails otherwise: a user told the problem is
/// fixed stops investigating, meets it again later, and has one less reason to believe
/// the next report this application makes.
/// </para>
/// <para>
/// <b>CR-28: a repair retrieves its artifact, by the same path an installation uses.</b>
/// This workflow used to pass already-resolved steps straight to the pipeline and retrieve
/// nothing, which meant that every shipped declaration — all three put
/// <c>extractArchive</c> or <c>runInstaller</c> under <c>repair</c> — was refused during
/// planning with <c>StepArtifactMissing</c>, before approval and before a restore point.
/// `07` requires that "supported repair operations can be executed"; a repair that cannot
/// retrieve cannot execute for most of the catalog.
/// </para>
/// <para>
/// So the order below is <see cref="InstallationWorkflow"/>'s, not a second arrangement of
/// it (Rule 6): restore point, approve, retrieve, verify, resolve, compare against the
/// approved plan, run, verify the outcome. Retrieval goes through the Repository Manager,
/// which is cache-first (§12.3) and verifies both origins identically (§12.6) — and the
/// cache matters more here than anywhere else, because a repair is triggered by something
/// already being broken, often on a machine whose network is part of what is wrong.
/// </para>
/// <para>
/// <b>A repair that needs no artifact retrieves none.</b>
/// <see cref="RepairRequest.Artifact"/> is null for a declaration whose repair only
/// re-renders a configuration file, and this workflow honours that rather than downloading
/// an archive no declared step would consume.
/// </para>
/// </remarks>
internal sealed class RepairWorkflow
{
    /// <summary>
    /// The declared operation name. A literal for the same reason as in
    /// <see cref="RemovalWorkflow"/>: operation names are declared data owned by the
    /// Package Definition layer, and importing them here would make the Core depend on the
    /// declaration format (Rule 3).
    /// </summary>
    private const string OperationName = "repair";

    /// <summary>What applying settings is called when the user is asked.</summary>
    private const string SettingsName = "configure";

    private readonly OperationPipeline _pipeline;

    /// <summary>
    /// The Repository Manager, reached through its published contract.
    /// </summary>
    /// <remarks>
    /// The same contract <see cref="InstallationWorkflow"/> uses, for the same reason:
    /// `02` draws one edge into that module and §12.2 gives it a single contract covering
    /// retrieval. A repair reaching past it to the transport would be the second retrieval
    /// path Rule 6 exists to forbid — and CR-28 answered "cache or network?" with "neither,
    /// the same retrieval as an installation" precisely so that no second path exists to
    /// choose between.
    /// </remarks>
    private readonly IRepositoryOperations _repository;

    /// <summary>
    /// Turns the request's plan into steps, once there is something to resolve against.
    /// </summary>
    /// <remarks>
    /// Asked at the one moment both facts are known: the versioned root, which a repair has
    /// from the installation record before anything begins, and the artifact path, which
    /// exists only after retrieval. The Core is not allowed to resolve a declaration itself
    /// (Rule 3).
    /// </remarks>
    private readonly IStepPlanResolver _resolver;

    private readonly IInstallationVerifier _verifier;

    /// <summary>Where the values the repair applied are kept for the next operation (CR-5).</summary>
    private readonly IPackageConfigurationStore _configuration;

    /// <summary>The service entry, re-established when the repair finds it gone (CR-3).</summary>
    private readonly ServiceRegistrar _services;

    private readonly ILogger _log;

    public RepairWorkflow(
        OperationPipeline pipeline,
        IRepositoryOperations repository,
        IStepPlanResolver resolver,
        IInstallationVerifier verifier,
        IPackageConfigurationStore configuration,
        ServiceRegistrar services,
        ILogger log)
    {
        _pipeline = pipeline;
        _repository = repository;
        _resolver = resolver;
        _verifier = verifier;
        _configuration = configuration;
        _services = services;
        _log = log;
    }

    public async Task<RepairReport> RunAsync(
        RepairRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        IDisposable? held = null;

        try
        {
            return await RunAsync(
                request, () => held = _services.Hold(request.InstallationRecord), cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            // Before the caller hears of it: it may start the server again.
            held?.Dispose();
        }
    }

    /// <param name="hold">Called when the repair takes the service's files in hand.</param>
    private async Task<RepairReport> RunAsync(
        RepairRequest request,
        Action hold,
        CancellationToken cancellationToken)
    {
        var record = request.InstallationRecord;

        // What the service was before the repair touched it, or null when it never did.
        ServiceRegistryEntry? before = null;

        var result = await _pipeline.ExecuteAsync(
            new PackageOperationRequest
            {
                PackageId = record.PackageId,
                Operation = OperationName,
                ApprovedAs = request.Plan is { SettingsOnly: true } ? SettingsName : null,

                // The installed version, never a version chosen now. What is being repaired
                // is what is on this machine (`14` §10.4).
                Version = record.Version,

                // One or the other. A caller holding resolved steps — the Repair Manager
                // acting on a diagnostic finding — passes them and nothing is retrieved; a
                // caller holding a plan gets the installation ordering below.
                Steps = request.Steps,
                Plan = request.Plan,
                InstallationRecord = record,
                ConfigurationFiles = request.ConfigurationFiles,
                ServiceDefinition = request.ServiceDefinition,
                DeclarationRevision = record.DeclarationRevision,
            },
            // Always, not only when there is a plan. Preparation is also where the service is
            // stopped before the file steps run (CR-36), and a repair carrying already-resolved
            // steps — the Repair Manager's — needs that just as much as a planned one, because its
            // steps write over the same files.
            prepare: async token =>
            {
                var prepared = await PrepareAsync(request, token).ConfigureAwait(false);

                if (!prepared.IsSuccess)
                {
                    return prepared;
                }

                if (token.IsCancellationRequested)
                {
                    return OperationResult<IReadOnlyList<ResolvedStep>>.Cancelled();
                }

                // Last, so that a repair which cannot even obtain its steps has not disturbed a
                // working service. Reported as a preparation failure, which stops the repair before
                // its first step rather than letting a write meet a file that is in use.
                before = _services.Entry(record);
                hold();
                var loosened = await _services.LoosenForRepairAsync(record).ConfigureAwait(false);

                return loosened.Count > 0
                    ? OperationResult<IReadOnlyList<ResolvedStep>>.Failure([.. loosened])
                    : prepared;
            },
            additionalEffects: RetrievalEffects(request),
            cancellationToken: cancellationToken).ConfigureAwait(false);

        // Verification runs whatever the steps reported, including after a declined or
        // failed repair. A repair the user declined leaves the damage in place, and the
        // list of what is still missing is exactly what they need in order to decide
        // differently next time — withholding it because the operation "did not run" would
        // answer a question nobody asked.
        // The service entry, written again with the values now in force, or for the first time if
        // it is gone. `17` §4.2 gives repeating `defineService` in a repair its purpose — a service
        // definition that was lost — and with CR-3 the thing that can be lost is a registration.
        //
        // After the steps, because the entry points at files the steps have just replaced;
        // and reported alongside the result rather than folded into it, because a repair that
        // fixed the files and could not re-register is not a failed repair.
        if (result.IsSuccess)
        {
            IReadOnlyList<Problem> after =
            [
                .. await SaveConfigurationAsync(record, request.ConfigurationValues).ConfigureAwait(false),
                .. await RegisterAsync(record, request.ConfigurationValues).ConfigureAwait(false),
            ];

            if (after.Count > 0)
            {
                result = OperationResult.SuccessWithProblems([.. result.Problems, .. after]);
            }
        }
        else if (before is not null)
        {
            // Failed or stopped: the restore point has put the files back, and this does the same for
            // the service. Whoever asked for one setting to change did not ask for the server to stay
            // down because it could not be.
            var problems = await _services
                .PutBackAsync(record, before, await ValuesAsync(record).ConfigureAwait(false))
                .ConfigureAwait(false);

            if (problems.Count > 0)
            {
                result = result.IsPartial
                    ? OperationResult.Partial(result.CompletedSteps, result.IncompleteSteps, [.. result.Problems, .. problems])
                    : OperationResult.Failure([.. result.Problems, .. problems]);
            }
        }

        var missing = await _verifier.MissingPathsAsync(record, CancellationToken.None).ConfigureAwait(false);

        if (missing.Count > 0)
        {
            _log.LogWarning(
                "Repair of {Package} {Version} left {Count} recorded path(s) missing",
                record.PackageId.Value,
                record.Version,
                missing.Count);
        }

        return new RepairReport
        {
            PackageId = record.PackageId,
            Version = record.Version,
            Result = result,
            StillMissing = missing,
        };
    }

    /// <summary>Records the values the repair rendered, over the ones already kept.</summary>
    /// <remarks>
    /// A file that is there and cannot be read is left alone: it is a finding of its own
    /// (`07`), and what the user wrote in it is not this operation's to discard.
    /// </remarks>
    private async Task<IReadOnlyList<Problem>> SaveConfigurationAsync(
        InstallationRecord record,
        IReadOnlyDictionary<string, string> applied)
    {
        if (applied.Count == 0)
        {
            return [];
        }

        var read = await _configuration
            .ReadAsync(record.PackageId, record.Version, record.InstallRoot, CancellationToken.None)
            .ConfigureAwait(false);

        if (read.Value is null && read.Problems.All(problem => problem.Code != ProblemCodes.PackageConfigurationMissing))
        {
            return [];
        }

        var values = new Dictionary<string, string>(
            read.Value?.Values ?? new Dictionary<string, string>(), StringComparer.Ordinal);

        foreach (var (name, value) in applied)
        {
            values[name] = value;
        }

        var written = await _configuration.WriteAsync(
            new PackageConfiguration
            {
                PackageId = record.PackageId,
                Version = record.Version,
                Values = values,
                DeclarationRevision = read.Value?.DeclarationRevision ?? record.DeclarationRevision,
            },
            record.InstallRoot,
            CancellationToken.None).ConfigureAwait(false);

        return written.Problems;
    }

    /// <summary>Makes the entry describe the service as the repair has left it.</summary>
    private async Task<IReadOnlyList<Problem>> RegisterAsync(
        InstallationRecord record,
        IReadOnlyDictionary<string, string> applied)
    {
        var values = await ValuesAsync(record).ConfigureAwait(false);

        // Over the saved ones, and not only the saved ones: the files hold these even when saving failed.
        foreach (var (name, value) in applied)
        {
            values[name] = value;
        }

        // With nothing known, an entry that is there knows more than this does.
        return await _services.EnsureAsync(record, values, replace: values.Count > 0).ConfigureAwait(false);
    }

    /// <summary>The settings this installation has saved, or none when they cannot be read.</summary>
    private async Task<Dictionary<string, string>> ValuesAsync(InstallationRecord record)
    {
        var read = await _configuration
            .ReadAsync(record.PackageId, record.Version, record.InstallRoot, CancellationToken.None)
            .ConfigureAwait(false);

        return new Dictionary<string, string>(
            read.Value?.Values ?? new Dictionary<string, string>(), StringComparer.Ordinal);
    }

    /// <summary>
    /// Retrieves what the repair needs and resolves the plan against it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Runs inside the pipeline's preparation stage, which is after the user has approved
    /// and before the first declared step. Both halves of that matter: a declined repair
    /// costs no bandwidth, and nothing unverified is ever unpacked (§12.5 rule 3) —
    /// verification living inside the retrieval contract is what makes the second true by
    /// construction rather than by this method remembering to ask.
    /// </para>
    /// <para>
    /// Failing to retrieve or resolve runs no step at all, so the environment is exactly as it
    /// was and the restore point is released unused. The shipped catalog fails closed on this
    /// path today: the integrity index carries placeholders, so retrieval refuses. <b>That
    /// refusal is the correct outcome</b>, and it is the point at which the shipped content
    /// is actually deficient — unlike the planning-time refusal CR-28 removed, which the
    /// user could do nothing about.
    /// </para>
    /// </remarks>
    private async Task<OperationResult<IReadOnlyList<ResolvedStep>>> PrepareAsync(
        RepairRequest request,
        CancellationToken cancellationToken)
    {
        var record = request.InstallationRecord;

        // Resolve the steps first — retrieving the artifact when the declared steps need one.
        // A caller holding already-resolved steps (the Repair Manager) has no plan and nothing
        // to retrieve.
        IReadOnlyList<ResolvedStep> steps;

        if (request.Plan is null)
        {
            steps = request.Steps;
        }
        else
        {
            string? artifactPath = null;

            if (request.Artifact is { } artifact)
            {
                var retrieved = await _repository.RetrieveAsync(
                    new ArtifactRequest
                    {
                        PackageId = record.PackageId,

                        // The version on the record. A repair that retrieved the newest declared
                        // version instead would extract different content into the installed
                        // root — an update performed under the name of a repair (§10.4, CR-14).
                        Version = record.Version,
                        Location = artifact.Location,
                        AlternativeLocations = artifact.AlternativeLocations,
                        IntegrityReference = artifact.IntegrityReference,
                    },
                    progress: null,
                    cancellationToken).ConfigureAwait(false);

                if (!retrieved.IsSuccess || retrieved.Value is null)
                {
                    return retrieved.IsCancelled ? OperationResult<IReadOnlyList<ResolvedStep>>.Cancelled() : OperationResult<IReadOnlyList<ResolvedStep>>.Failure([.. retrieved.Problems]);
                }

                artifactPath = retrieved.Value.LocalPath;
            }

            var additions = await AdditionRetrieval
                .RetrieveAsync(_repository, request.Plan, cancellationToken)
                .ConfigureAwait(false);

            if (additions.Value is not { } additionPaths)
            {
                return additions.IsCancelled ? OperationResult<IReadOnlyList<ResolvedStep>>.Cancelled() : OperationResult<IReadOnlyList<ResolvedStep>>.Failure([.. additions.Problems]);
            }

            var resolved = _resolver.Resolve(
                request.Plan,
                new StepResolutionRequest
                {
                    // The root the installation actually created, read from the record rather
                    // than derived again: re-deriving would repair a path this installation may
                    // never have used, if the derivation has changed since (`14` §10.4).
                    VersionedRoot = record.InstallRoot,
                    ArtifactPath = artifactPath,
                    AdditionPaths = additionPaths,
                });

            if (!resolved.IsSuccess || resolved.Value is null)
            {
                return resolved;
            }

            steps = resolved.Value;
        }

        return OperationResult<IReadOnlyList<ResolvedStep>>.Success(steps);
    }

    /// <summary>
    /// The retrieval, as an effect the approval names before the download happens.
    /// </summary>
    /// <remarks>
    /// <para>
    /// CR-28 answered "does the user approve the download separately?" with <b>no — one
    /// approval, with the retrieval named among its effects</b>. A second prompt mid-flight
    /// would make repair the only operation with two consent gates, and a user asked twice
    /// learns to dismiss prompts, which is the failure C23 exists to prevent. So the
    /// retrieval joins the declared steps in the one list `07` requires the user to be able
    /// to read.
    /// </para>
    /// <para>
    /// <b>Named with <see cref="ApprovalEffectKind.Retrieve"/>.</b> That kind was added
    /// with CR-28 rather than reusing <c>Create</c>, which was the first shape written here.
    /// <c>Create</c> is true — a retrieval writes a file — and it produced the line
    /// <c>Create: mariadb-11.4.4-winx64.zip</c>, which says nothing about a network. The
    /// effect vocabulary is closed so that an operation which cannot describe itself does
    /// not run, and widening it is a visible change the enumeration's own documentation
    /// anticipates; leaving the one effect that leaves the machine described as a file
    /// appearing is not a smaller change, only a quieter one.
    /// </para>
    /// <para>
    /// The target is the declared location, exactly as the declaration writes it. It is
    /// what a user can recognize and check against the version they believe is installed; a
    /// resolved cache path does not exist yet and would name a folder they never chose.
    /// </para>
    /// </remarks>
    private static IReadOnlyList<ApprovalEffect> RetrievalEffects(RepairRequest request) =>
    [
        .. request.Artifact is { } artifact
            ? new[]
            {
                new ApprovalEffect
                {
                    Kind = ApprovalEffectKind.Retrieve,
                    Target = artifact.Location,
                    PackageId = request.InstallationRecord.PackageId,
                },
            }
            : [],
        .. AdditionRetrieval.Effects(request.Plan),
    ];
}
