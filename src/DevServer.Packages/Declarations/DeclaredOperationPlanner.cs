using System.Text;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.PackageManager;
using DevServer.Core.Results;

namespace DevServer.Packages.Declarations;

/// <summary>
/// Composes the requests the Package Manager takes, out of the shipped declarations.
/// </summary>
/// <remarks>
/// <para>
/// <b>The missing producer.</b> <see cref="IPackageOperations"/> has taken a fully
/// specified request since it was written, and every value on one of those requests is
/// stated by a declaration — the artifact's location, the entry in the integrity index,
/// the work to do, the configuration to seed. Only this layer may read a declaration
/// (Rule 3, `14` §5.6), so until this type existed the module's published contract was one
/// no code in the solution could call. The tests hand-built the requests, which is exactly
/// why a passing suite never noticed.
/// </para>
/// <para>
/// The division of labour with <see cref="DeclaredStepPlanResolver"/> follows the ordering
/// `14` §12.5 fixes rather than a preference. Steps that act on an artifact cannot be
/// resolved until it has been retrieved, and retrieval follows approval — so this type
/// plans what will happen and the resolver produces the steps later. That covers every
/// installation and, since <b>CR-28</b>, every repair whose declared steps act on the
/// artifact. A removal is resolved here and travels as steps: its root is on the
/// installation record and no step kind it can declare consumes a download.
/// </para>
/// <para>
/// <b>Nothing here decides on the user's behalf.</b> A version the catalog does not
/// declare is reported rather than rounded to the nearest one; a value the declaration
/// substitutes and nobody supplied is refused rather than guessed at. Both refusals cost a
/// message; both guesses would put something on the machine that nobody chose.
/// </para>
/// <para>
/// <b>That second refusal moved, and moving it is CR-29(b).</b> A value nobody supplied
/// used to be reported at resolution — after the plan, after the approval, after the
/// restore point — so the user had consented to an operation that could never have
/// succeeded. It is reported here now, with nothing asked and nothing touched, and
/// <see cref="RequiredValues(PackageId, PackageOperation)"/> lets a caller find out what
/// is needed before it plans at all.
/// </para>
/// <para>
/// No type or member here names a tool, and that is checked rather than trusted: the
/// conformance suite scans this assembly and fails the build on one occurrence
/// (`14` §5.6, §3.6).
/// </para>
/// </remarks>
public sealed class DeclaredOperationPlanner : IPackageOperationPlanner
{
    private readonly PackageCatalogProvider _provider;

    /// <summary>
    /// What each operation needs supplied, read out of the same declarations.
    /// </summary>
    /// <remarks>
    /// Held as the contract rather than worked out here, so the answer a caller is shown
    /// through <see cref="RequiredValues(PackageId, PackageOperation)"/> and the answer a
    /// plan is refused against are one answer. A second rule in this file would eventually
    /// disagree with the projection, and the way a user would find out is a form that looks
    /// complete beside a plan that refuses anyway.
    /// </remarks>
    private readonly IDeclaredValueSource _values;

    /// <summary>Creates a planner over the catalog startup loaded.</summary>
    /// <remarks>
    /// A provider rather than the catalog itself, for the reason
    /// <see cref="CatalogIndexSource"/> gives: the container is built at §14.2 stage 6 and
    /// the catalog is read at stage 10.
    /// </remarks>
    public DeclaredOperationPlanner(PackageCatalogProvider provider, IDeclaredValueSource values)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(values);

        _provider = provider;
        _values = values;
    }

    /// <inheritdoc />
    public OperationResult<DeclaredValues> RequiredValues(PackageId packageId, PackageOperation operation) =>
        _values.Required(packageId, operation);

    /// <inheritdoc />
    public OperationResult<InstallRequest> PlanInstall(InstallPlanRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        return PlanVersioned<InstallRequest>(
            request.PackageId,
            request.Version,
            OperationName.Install,
            request.SuppliedValues,
            request.DataDirectory,
            (declaration, version, plan, supplied) => OperationResult<InstallRequest>.Success(
                new InstallRequest
                {
                    PackageId = declaration.Id,
                    Version = version.Version,
                    PackagesRoot = request.PackagesRoot,

                    // CR-30. Read from the declaration here because this is the only layer
                    // permitted to read one (Rule 3), and carried on the request so the
                    // module can act on it without ever seeing the document.
                    Placement = declaration.Placement,
                    OnPath = declaration.OnPath,
                    SharedProgramsRoot = request.SharedProgramsRoot,

                    // As the declaration names it, never rewritten here. CR-6 makes the
                    // repository resolve it, and a planner that turned a bare file name
                    // into a URL would be deciding where artifacts come from in the layer
                    // furthest from the repository definitions.
                    Location = version.Source,
                    AlternativeLocations = version.Alternatives,
                    IntegrityReference = version.Reference,
                    Plan = plan,
                    DeclarationRevision = declaration.Revision,
                    ConfigurationDefaults = supplied.Configuration,
                    DataDirectory = request.DataDirectory,
                    ExternalPaths = ExternalOf(supplied, request.DataDirectory),
                }));
    }

    /// <inheritdoc />
    public OperationResult<UpdateRequest> PlanUpdate(UpdatePlanRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var current = request.Current;
        var dataDirectory = request.DataDirectory ?? current.DataDirectory;

        // Planned from the declaration's update operation, not its install one. The shipped
        // declarations differ between the two deliberately — an update must not re-run an
        // initializer over a data directory that already holds the user's data — so
        // borrowing the install steps here would be data loss caused by the operation the
        // user chose in order to stay current.
        return PlanVersioned<UpdateRequest>(
            current.PackageId,
            request.TargetVersion,
            OperationName.Update,
            request.SuppliedValues,
            dataDirectory,
            (declaration, version, plan, supplied) => OperationResult<UpdateRequest>.Success(
                new UpdateRequest
                {
                    Current = current,
                    Target = new InstallRequest
                    {
                        PackageId = declaration.Id,
                        Version = version.Version,
                        PackagesRoot = request.PackagesRoot,
                        Placement = declaration.Placement,
                        OnPath = declaration.OnPath,
                        SharedProgramsRoot = request.SharedProgramsRoot,
                        Location = version.Source,
                        AlternativeLocations = version.Alternatives,
                        IntegrityReference = version.Reference,
                        Plan = plan,
                        DeclarationRevision = declaration.Revision,

                        // The declared defaults with the caller's values laid over them.
                        // What is actually written is these with the user's *surviving*
                        // stored values laid over them in turn, which the update workflow
                        // works out and names in the approval (CR-25).
                        ConfigurationDefaults = supplied.Configuration,
                        DataDirectory = dataDirectory,
                        ExternalPaths = ExternalOf(supplied, dataDirectory),
                    },
                }));
    }

    /// <inheritdoc />
    public OperationResult<RepairRequest> PlanRepair(RepairPlanRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var record = request.InstallationRecord;
        var found = Find(record.PackageId);

        if (found.Value is not { } declaration)
        {
            return OperationResult<RepairRequest>.Failure([.. found.Problems]);
        }

        if (!declaration.Operations.TryGetValue(OperationName.Repair, out var declared))
        {
            // Absent rather than empty, and reported as such. An empty list would run
            // nothing and report success, which the user reads as "it was repaired".
            return Refused<RepairRequest>(
                ProblemCodes.PlanOperationNotDeclared, record.PackageId.Value, OperationName.Repair);
        }

        if (request.SettingsOnly)
        {
            declared = [.. StepResolver.SettingsOf(declared)];
        }

        // CR-28. This used to resolve here, with no artifact, and therefore refused every
        // declaration whose repair acts on one — which is all three of the shipped ones —
        // before approval and before a restore point, for a reason no user could act on.
        // A repair now retrieves by the same path an installation uses, so the work travels
        // as a plan and is resolved after retrieval (`14` §12.5 rule 4).
        // Null unless something declared actually consumes an artifact. A repair that only
        // re-renders a configuration file downloads nothing, and deciding that here is what
        // keeps it true — the workflow retrieves exactly when this is present.
        var needsArtifact = declared.Any(step => StepResolver.NeedsArtifact(step.Kind));
        DeclaredArtifact? artifact = null;

        if (needsArtifact)
        {
            // The version on the record, not the newest declared. Repairing from a
            // different version would extract other content into the installed root — an
            // update carried out under the name of a repair — so a catalog that no longer
            // declares what is installed refuses here rather than substituting (`14` §10.4,
            // CR-14, CR-28).
            var installed = declaration.Versions
                .FirstOrDefault(candidate =>
                    string.Equals(candidate.Version, record.Version, StringComparison.Ordinal));

            if (installed is null)
            {
                return Refused<RepairRequest>(
                    ProblemCodes.PlanInstalledVersionNotDeclared,
                    record.PackageId.Value,
                    record.Version);
            }

            artifact = new DeclaredArtifact
            {
                Location = installed.Source,
                AlternativeLocations = installed.Alternatives,
                IntegrityReference = installed.Reference,
            };
        }

        // CR-29b. A repair re-renders the same configuration file an installation writes,
        // so it substitutes the same values — and a repair that reached resolution without
        // them would fail after the restore point was taken, on an installation the user
        // asked this application to put right.
        var confirmed = Satisfy(declaration, declared, request.SuppliedValues, record.DataDirectory);

        if (confirmed.Value is not { } supplied)
        {
            return OperationResult<RepairRequest>.Failure([.. confirmed.Problems]);
        }

        IReadOnlyList<PlannedAddition> additions =
        [
            .. request.SettingsOnly ? [] : ModuleAdditions.PartsOf(declaration, record.Version),
            .. AdditionsOf(declaration, record.Version, request.ModulesToFetch),
        ];

        var plan = new StepPlan
        {
            PackageId = declaration.Id,
            Operation = OperationName.Repair,
            SettingsOnly = request.SettingsOnly,
            DeclarationRevision = declaration.Revision,
            Additions = additions,
            Steps = Project(ModuleAdditions.Insert(declared, additions)),

            // The root is supplied by the workflow from the installation record, so it is
            // absent here for the same reason it is absent from an install plan: the Core
            // hands it back as a typed member and never spells the placeholder (Rule 3).
            Values = ValuesOf(declaration, record.Version, record.DataDirectory, supplied.Configuration),
        };

        return OperationResult<RepairRequest>.Success(new RepairRequest
        {
            InstallationRecord = record,
            Plan = plan,
            Artifact = artifact,
            ConfigurationFiles = ConfigurationFilesOf(
                declaration, record, request.SuppliedValues, request.ConfigurationFiles),
            ServiceDefinition = ServiceDefinitionOf(declaration, record, request.SuppliedValues),

            // The confirmed values rather than the raw supplied ones: what a repair needs to
            // re-register a service is what the installation actually substituted, which is
            // the declaration's defaults with the caller's answers on top.
            ConfigurationValues = supplied.Configuration,
        });
    }

    /// <inheritdoc />
    public IReadOnlyList<string> SettingsFiles(InstallationRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);

        return Find(record.PackageId).Value is { } declaration
            ? ConfigurationFilesOf(declaration, record, EmptyValues, [])
            : [];
    }

    /// <inheritdoc />
    public OperationResult<RemovalRequest> PlanRemoval(RemovalPlanRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var record = request.InstallationRecord;
        var found = Find(record.PackageId);

        if (found.Value is not { } declaration)
        {
            return OperationResult<RemovalRequest>.Failure([.. found.Problems]);
        }

        IReadOnlyList<ResolvedStep> steps = [];

        // A Package that declares no removal is the normal case, not a failure: the
        // deletion is derived from the installation record and no step kind deletes
        // anything (`17` §3.5). Only a Package that installs itself with a vendor installer
        // has anything to say here, and refusing the rest would refuse the removal of every
        // Package that ships as an archive.
        if (declaration.Operations.TryGetValue(OperationName.Remove, out var declared))
        {
            var confirmed = Satisfy(declaration, declared, request.SuppliedValues, record.DataDirectory);

            if (confirmed.Value is not { } supplied)
            {
                return OperationResult<RemovalRequest>.Failure([.. confirmed.Problems]);
            }

            var resolved = ResolveAgainst(declaration, declared, record, supplied.Configuration);

            if (resolved.Value is not { } removalSteps)
            {
                return OperationResult<RemovalRequest>.Failure([.. resolved.Problems]);
            }

            steps = removalSteps;
        }

        return OperationResult<RemovalRequest>.Success(new RemovalRequest
        {
            InstallationRecord = record,
            Steps = steps,
            Dependants = request.Dependants,
            ConfigurationFiles = ConfigurationFilesOf(
                declaration, record, request.SuppliedValues, request.ConfigurationFiles),
            ServiceDefinition = ServiceDefinitionOf(declaration, record, request.SuppliedValues),
        });
    }

    /// <inheritdoc />
    public OperationResult<DiscoveryRequest> PlanDiscovery(PackageId packageId)
    {
        var found = Find(packageId);

        if (found.Value is not { } declaration)
        {
            return OperationResult<DiscoveryRequest>.Failure([.. found.Problems]);
        }

        var discovery = declaration.Discovery;

        return OperationResult<DiscoveryRequest>.Success(new DiscoveryRequest
        {
            PackageId = declaration.Id,
            Plan = new DiscoveryPlan
            {
                WellKnown = [.. discovery.WellKnown.Select(location => (location.Folder, location.Relative))],
                SearchPath = discovery.SearchPath,
                CurrentUserRegistry =
                    [.. discovery.Registry.Select(entry => (entry.Key, entry.Value, entry.Relative))],
            },

            // Null when the declaration names no probe. That is a real answer rather than a
            // gap: a Package with nothing to run to confirm a version reports every
            // candidate found, with the version unknown (§13.1 rule 3) — never a guess.
            VersionProbe = discovery.VersionProbe is { } probe
                ? new VersionProbe
                {
                    Executable = probe.Executable,
                    Argument = probe.Argument,
                    Pattern = probe.Pattern,
                    Timeout = probe.Timeout,
                }
                : null,
        });
    }

    // ---- planning ----

    /// <summary>
    /// The shared shape of the two operations that install a version: find it, confirm what
    /// it needs was decided, plan it, then let the caller say what request it becomes.
    /// </summary>
    /// <remarks>
    /// Shared because install and update differ in exactly two ways — which declared
    /// operation they read and which request they produce — and every other step of the
    /// work is identical. Two copies would be two chances for one of them to stop reporting
    /// an undeclared version, and that is the copy nobody would test.
    /// </remarks>
    private OperationResult<TRequest> PlanVersioned<TRequest>(
        PackageId packageId,
        string version,
        string operation,
        IReadOnlyDictionary<string, string> supplied,
        string? dataDirectory,
        Func<PackageDeclaration, DeclaredVersion, StepPlan, OperationValues, OperationResult<TRequest>> compose)
    {
        var found = Find(packageId);

        if (found.Value is not { } declaration)
        {
            return OperationResult<TRequest>.Failure([.. found.Problems]);
        }

        var declaredVersion = declaration.Versions
            .FirstOrDefault(candidate => string.Equals(candidate.Version, version, StringComparison.Ordinal));

        if (declaredVersion is null)
        {
            // Reported, never resolved to the nearest declared version. A user naming a
            // version names it deliberately, and installing a different one under that
            // request would put a tool on the machine that nobody chose while the
            // application reported success.
            return Refused<TRequest>(ProblemCodes.PlanVersionNotDeclared, packageId.Value, version);
        }

        if (!declaration.Operations.TryGetValue(operation, out var declared))
        {
            return Refused<TRequest>(ProblemCodes.PlanOperationNotDeclared, packageId.Value, operation);
        }

        var satisfied = Satisfy(declaration, declared, supplied, dataDirectory);

        if (satisfied.Value is not { } values)
        {
            return OperationResult<TRequest>.Failure([.. satisfied.Problems]);
        }

        // A fresh folder has none of them, so every one that is on is fetched.
        IReadOnlyList<PlannedAddition> additions =
        [
            .. ModuleAdditions.PartsOf(declaration, version),
            .. declaration.Modules is { } modules
                ? AdditionsOf(declaration, version, ModuleList.Parse(values.Configuration.GetValueOrDefault(modules.Value)))
                : [],
        ];

        var plan = new StepPlan
        {
            PackageId = declaration.Id,
            Operation = operation,
            DeclarationRevision = declaration.Revision,
            Additions = additions,
            Steps = Project(ModuleAdditions.Insert(declared, additions)),
            Values = ValuesOf(declaration, version, dataDirectory, values.Configuration),
        };

        return compose(declaration, declaredVersion, plan, values);
    }

    /// <summary>
    /// Confirms that everything this operation substitutes has been decided, and works out
    /// what it will substitute.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>CR-29(b), and the point of the change.</b> Every refusal raised here happens with
    /// nothing asked and nothing touched: no approval, no retrieval, no restore point. The
    /// same conditions used to surface during step resolution, which is after the user has
    /// already said yes — so this application was collecting consent for work it could have
    /// established, at that moment, was impossible.
    /// </para>
    /// <para>
    /// Every missing value is reported rather than the first, for the reason declaration
    /// validation reports every fault it finds: one at a time turns a single correction
    /// into several rounds.
    /// </para>
    /// </remarks>
    private static OperationResult<OperationValues> Satisfy(
        PackageDeclaration declaration,
        IReadOnlyList<DeclaredStep> steps,
        IReadOnlyDictionary<string, string> supplied,
        string? dataDirectory)
    {
        var required = DeclaredValueSource.Required(declaration, steps);
        var component = declaration.Id.Value;

        var problems = required
            .Missing(supplied)
            .Select(name => Problem.Error(ProblemCodes.PlanValueNotSupplied, component, name))
            .ToList();

        // Reported separately because the remedy is not the user's: a data directory is a
        // location this application derives (CR-29b), so a caller meeting this failed to
        // name a path it could have composed, and asking the developer for it would ask
        // them for something they do not own.
        if (required.RequiresDataDirectory && string.IsNullOrWhiteSpace(dataDirectory))
        {
            problems.Add(Problem.Error(ProblemCodes.PlanDataDirectoryNotSupplied, component));
        }

        return problems.Count == 0
            ? OperationResult<OperationValues>.Success(
                new OperationValues(required, required.Resolve(supplied)))
            : OperationResult<OperationValues>.Failure([.. problems]);
    }

    /// <summary>
    /// What one operation needs and what it will actually substitute, carried together.
    /// </summary>
    /// <remarks>
    /// Together because they are only meaningful together: the requirement is what was
    /// checked, and the configuration is what that check passing produced. A request
    /// composed from one without the other would be a request nobody confirmed was
    /// complete.
    /// </remarks>
    /// <param name="Required">What the declaration says this operation needs.</param>
    /// <param name="Configuration">
    /// The declared defaults with the caller's values laid over them, filtered to the names
    /// this operation actually substitutes. The filter is load-bearing for CR-25: an update
    /// decides what to carry forward by comparing the user's stored values against the keys
    /// the new version declares, so a key list holding values no declaration substitutes
    /// would carry dead settings forward for ever.
    /// </param>
    private sealed record OperationValues(
        DeclaredValues Required,
        IReadOnlyDictionary<string, string> Configuration);

    /// <summary>Projects declared steps into what the Core may be told about them.</summary>
    /// <remarks>
    /// Kind, label and whether it changes anything — nothing else. The label comes from
    /// <see cref="StepResolver.Label"/> so it is the same string resolution will produce,
    /// which is what lets the pipeline confirm that the work it is about to run is the work
    /// the user approved.
    /// </remarks>
    private IReadOnlyList<PlannedAddition> AdditionsOf(
        PackageDeclaration declaration, string version, IReadOnlyCollection<string> names) =>
        names.Count == 0
            ? []
            : [.. ModuleAdditions.For(_provider.Current, declaration, version)
                .Where(addition => names.Contains(addition.Name, StringComparer.OrdinalIgnoreCase))];

    private static IReadOnlyList<PlannedStep> Project(IReadOnlyList<DeclaredStep> steps)
    {
        var planned = new List<PlannedStep>(steps.Count);

        for (var index = 0; index < steps.Count; index++)
        {
            var step = steps[index];
            var kind = StepResolver.NameOf(step.Kind);

            planned.Add(new PlannedStep
            {
                Kind = kind,
                Label = StepResolver.Label(index, kind),
                Target = TargetOf(step),
                ModifiesEnvironment = StepResolver.ModifiesEnvironment(step.Kind),
            });
        }

        return planned;
    }

    /// <summary>
    /// What a step acts on, as the declaration writes it. Null when there is nothing better
    /// than the label to say.
    /// </summary>
    /// <remarks>
    /// The declared target rather than the resolved path, because approval necessarily
    /// precedes resolution (`14` §12.5) and no resolved path exists yet. Nothing is lost in
    /// safety: containment is confirmed by the resolver and again by the executor on every
    /// entry it writes (C37). What is lost is display precision, and the alternative was
    /// showing the user a bare list of step labels.
    /// </remarks>
    private static string? TargetOf(DeclaredStep step) => step switch
    {
        EnsureDirectoryStep directory => directory.Path,
        RenderTemplateStep template => template.Target,
        PlaceArtifactStep { Addition: not null } place => place.Target,
        InvokeStep invoke => invoke.Executable,
        DefineServiceStep service => service.Executable,
        RunInstallerStep installer => installer.TargetArgument,

        // An archive expands into the versioned root, which the label already implies and
        // which the declaration does not name. A target invented here would be a path this
        // layer composed, and composing paths is the resolver's job.
        _ => null,
    };

    // ---- values ----

    /// <summary>The substitution values the operation itself supplies.</summary>
    /// <remarks>
    /// The configured values first, then the operation's own, so a supplied value cannot
    /// redefine which version is being installed or where the data lives. Those two are
    /// facts about this operation rather than settings, and a request that let them be
    /// overridden would install one version while writing another version's number into its
    /// configuration.
    /// </remarks>
    private static IReadOnlyDictionary<string, string> ValuesOf(
        PackageDeclaration declaration,
        string version,
        string? dataDirectory,
        IReadOnlyDictionary<string, string> configured)
    {
        var values = new Dictionary<string, string>(configured, StringComparer.Ordinal)
        {
            [DeclaredValueSource.VersionPlaceholder] = version,
            [DeclaredValueSource.LinePlaceholder] = DeclaredValueSource.LineOf(declaration, version),
        };

        if (dataDirectory is not null)
        {
            values[DeclaredValueSource.DataDirectoryPlaceholder] = dataDirectory;
        }

        return values;
    }

    /// <summary>Paths the installation will create outside the versioned root.</summary>
    /// <remarks>
    /// Only the data directory, and only when the operation actually mentions it. Recorded
    /// so a removal reports it rather than deleting it — anything outside the root is
    /// retained (CR-14 rule 2), and the data directory is the one thing on the machine that
    /// cannot be downloaded again. Files <em>inside</em> the root are deliberately not
    /// listed: they go with the root, and enumerating an extracted archive would put
    /// hundreds of rows in the operational store to describe something already derivable.
    /// </remarks>
    private static IReadOnlyList<string> ExternalOf(OperationValues values, string? dataDirectory) =>
        dataDirectory is not null && values.Required.RequiresDataDirectory
            ? [dataDirectory]
            : [];

    // ---- installed operations ----

    /// <summary>Resolves declared steps against an installation that already exists.</summary>
    /// <remarks>
    /// The versioned root comes from the record rather than being derived again: the record
    /// is what this installation actually created (`14` §10.4), and re-deriving it would
    /// act on a path the installation might not have used if the derivation has since
    /// changed. No artifact is supplied, and since CR-28 that is a statement about the two
    /// callers left rather than about repair: a removal retrieves nothing, and a service
    /// definition is read for a restore point rather than run. A repair that needs an
    /// artifact no longer comes through here — it plans, retrieves and resolves late.
    /// </remarks>
    private static OperationResult<IReadOnlyList<ResolvedStep>> ResolveAgainst(
        PackageDeclaration declaration,
        IReadOnlyList<DeclaredStep> steps,
        InstallationRecord record,
        IReadOnlyDictionary<string, string> supplied)
    {
        var values = new Dictionary<string, string>(
            ValuesOf(declaration, record.Version, record.DataDirectory, supplied),
            StringComparer.Ordinal)
        {
            [DeclaredStepPlanResolver.RootPlaceholder] = record.InstallRoot,
        };

        return StepResolver.Resolve(
            steps,
            new StepResolutionContext
            {
                VersionedRoot = record.InstallRoot,
                ArtifactPath = null,
                Values = values,
                Modules = declaration.Modules,
                Component = record.PackageId.Value,
            });
    }

    /// <summary>
    /// The rendered configuration a protected operation is about to overwrite or delete,
    /// so a restore point can put it back.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Derived here because nothing above this layer could ever have supplied it.</b>
    /// CR-23 rule 2 captures "the rendered configuration" before a repair or a removal, and
    /// <see cref="RepairPlanRequest.ConfigurationFiles"/> has carried that list since it was
    /// written — but which files those are is stated by a <c>renderTemplate</c> target, and
    /// only this layer may read a declaration (Rule 3, `14` §5.6). So every production
    /// caller passed an empty list, every restore point captured the installation record
    /// and nothing else, and a removal that failed part-way deleted the rendered file and
    /// restored nothing. <b>Observed:</b> a removal interrupted by one locked file under a
    /// versioned root deleted <c>php.ini</c>, rolled back, and reported a restore that put
    /// back no configuration at all.
    /// </para>
    /// <para>
    /// Read across every declared operation rather than only the one being run, for the
    /// reason <see cref="ServiceDefinitionOf"/> gives: a removal declares no
    /// <c>renderTemplate</c> at all, and the file it is about to delete was written by the
    /// installation.
    /// </para>
    /// <para>
    /// The caller's own list is kept and comes first. A caller that knows about a file this
    /// declaration does not describe — the Repair Manager acting on a diagnostic finding —
    /// is not overruled by a derivation, and a target already named is not named twice.
    /// </para>
    /// <para>
    /// A target that will not resolve is <b>skipped rather than refused</b>, the same way an
    /// unresolvable service definition is: refusing the whole operation would block the
    /// removal of a damaged installation, which is one of the states removal exists for.
    /// Containment is not decided here — the resolved target travels as an absolute path and
    /// the restore-point realization proves it sits inside the root, twice (§6.13).
    /// </para>
    /// </remarks>
    /// <summary>No substitutions, for a resolution that asks only where a file goes.</summary>
    private static readonly IReadOnlyDictionary<string, string> EmptyValues =
        new Dictionary<string, string>(StringComparer.Ordinal);

    private static IReadOnlyList<string> ConfigurationFilesOf(
        PackageDeclaration declaration,
        InstallationRecord record,
        IReadOnlyDictionary<string, string> supplied,
        IReadOnlyList<string> alreadyNamed)
    {
        var files = new List<string>(alreadyNamed);
        var seen = new HashSet<string>(alreadyNamed, StringComparer.OrdinalIgnoreCase);

        var templates = declaration.Operations.Values
            .SelectMany(steps => steps)
            .OfType<RenderTemplateStep>()
            .ToArray();

        foreach (var template in templates)
        {
            // The target only. The step's declared *values* — a document root nobody typed,
            // a data directory a removal was not given — are what the file is rendered
            // *from*, and none of them changes where it is. Asking the whole step to
            // resolve would leave four of the shipped six capturing nothing, which is the
            // defect in a quieter form: an installation is at its most likely to be missing
            // a supplied value exactly when the user is repairing or removing it.
            var resolved = ResolveAgainst(
                declaration,
                [template with { Values = EmptyValues }],
                record,
                supplied);

            if (resolved.Value is not [{ } step] ||
                !step.Parameters.TryGetValue(StepResolver.Parameters.Target, out var target) ||
                string.IsNullOrWhiteSpace(target))
            {
                continue;
            }

            if (seen.Add(target))
            {
                files.Add(target);
            }
        }

        return files;
    }

    /// <summary>
    /// The Package's declared service, resolved, so a restore point can put it back.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Read across every declared operation rather than only the one being run, for the
    /// reason <see cref="DeclaredServiceEndpointSource"/> gives: a service may be defined by
    /// whichever operation first establishes it, and a removal declares none at all. A
    /// removal that captured no service definition would restore an installation without
    /// the service it exposed.
    /// </para>
    /// <para>
    /// Given the caller's values unfiltered rather than the operation's own. The service is
    /// declared by a different operation than the one being planned, so it may substitute a
    /// value that operation never uses — and filtering to what <em>this</em> operation
    /// needs would drop exactly the value the definition was missing.
    /// </para>
    /// <para>
    /// Null when the Package declares no service, or when the definition cannot be
    /// resolved. Null is honest in both cases — there is nothing to capture — and refusing
    /// the whole operation because a service definition would not resolve would block the
    /// removal of a damaged installation, which is one of the states removal exists for.
    /// </para>
    /// </remarks>
    private static ServiceDefinitionSnapshot? ServiceDefinitionOf(
        PackageDeclaration declaration,
        InstallationRecord record,
        IReadOnlyDictionary<string, string> supplied)
    {
        var service = declaration.Operations.Values
            .SelectMany(steps => steps)
            .OfType<DefineServiceStep>()
            .FirstOrDefault();

        if (service is null)
        {
            return null;
        }

        var resolved = ResolveAgainst(declaration, [service], record, supplied);

        if (resolved.Value is not [{ } step])
        {
            return null;
        }

        // Serialized here because the shape of a service definition belongs to this layer
        // (`14` §5.6); the Core carries the text through without understanding it. Ordered
        // by name so two captures of one unchanged installation produce identical text —
        // otherwise a restore point would appear to differ from the state it was taken from
        // (Rule 12).
        var definition = new StringBuilder();

        foreach (var (name, value) in step.Parameters.OrderBy(entry => entry.Key, StringComparer.Ordinal))
        {
            definition.Append(name).Append('=').Append(value).Append('\n');
        }

        foreach (var argument in step.Arguments)
        {
            definition.Append('+').Append(argument).Append('\n');
        }

        return new ServiceDefinitionSnapshot
        {
            Name = record.PackageId.Value,
            Definition = definition.ToString(),
        };
    }

    // ---- shared ----

    private OperationResult<PackageDeclaration> Find(PackageId packageId)
    {
        if (!_provider.IsLoaded)
        {
            // Reading before §14.2 stage 10 is a defect and the provider throws for it.
            // Reaching here means the catalog loaded and then went away, which it cannot —
            // stated as a condition so a caller meets a reported refusal rather than an
            // exception from inside a request it was composing.
            return OperationResult<PackageDeclaration>.Failure(
                Problem.Error(ProblemCodes.PackageNotInCatalog, packageId.Value));
        }

        return _provider.Current.Find(packageId);
    }

    private static OperationResult<TRequest> Refused<TRequest>(
        string code,
        string component,
        string detail) =>
        OperationResult<TRequest>.Failure(Problem.Error(code, component, detail));
}
