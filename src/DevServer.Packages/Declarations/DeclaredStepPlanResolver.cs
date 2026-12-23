using DevServer.Core.Abstractions;
using DevServer.Core.Results;

namespace DevServer.Packages.Declarations;

/// <summary>
/// Turns a plan the Core carried back into the steps a declaration actually describes.
/// </summary>
/// <remarks>
/// <para>
/// The other half of <see cref="IStepPlanResolver"/>, and the reason a plan can be opaque:
/// the plan says which Package, which operation and which revision, and this reads the
/// declaration behind those three facts. Nothing about the format ever crosses into the
/// Core — the same seam <see cref="CatalogIndexSource"/> holds for search, held here for
/// execution (`14` §5.6, §2.2, Rule 3).
/// </para>
/// <para>
/// <b>It re-reads the declaration rather than carrying it.</b> A plan that carried the
/// declared steps would either expose the format to the Core or smuggle them past it as an
/// opaque blob, and the blob would have to be serialized, versioned and trusted on the way
/// back. Reading the catalog again costs a dictionary lookup and makes the revision check
/// below meaningful, because there is a current declaration to compare against.
/// </para>
/// <para>
/// Nothing is re-parsed. <see cref="PackageCatalog"/> has already loaded and validated
/// every declaration; a second reader would be a second interpretation of the format, and
/// the two would disagree about exactly the declaration nobody thought to test.
/// </para>
/// </remarks>
public sealed class DeclaredStepPlanResolver : IStepPlanResolver
{
    /// <summary>The placeholder the versioned root substitutes into.</summary>
    /// <remarks>
    /// Named here and nowhere above, which is the whole point of
    /// <see cref="StepResolutionRequest.VersionedRoot"/> being a typed member rather than a
    /// dictionary entry: the Core supplies the value without ever spelling the name, so no
    /// placeholder vocabulary reaches the technology-neutral core (Rule 3).
    /// </remarks>
    internal const string RootPlaceholder = "root";

    private readonly PackageCatalogProvider _provider;
    private readonly IAppPaths _paths;

    /// <summary>Creates a resolver over the catalog startup loaded.</summary>
    /// <remarks>
    /// A provider rather than the catalog itself, for the reason
    /// <see cref="CatalogIndexSource"/> gives: the container is built at §14.2 stage 6 and
    /// the catalog is read at stage 10, so taking the catalog directly would make this type
    /// unregisterable.
    /// </remarks>
    public DeclaredStepPlanResolver(PackageCatalogProvider provider, IAppPaths paths)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(paths);

        _provider = provider;
        _paths = paths;
    }

    /// <inheritdoc />
    public OperationResult<IReadOnlyList<ResolvedStep>> Resolve(
        StepPlan plan,
        StepResolutionRequest request)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(request);

        var component = plan.PackageId.Value;

        if (!_provider.IsLoaded)
        {
            // Reading before stage 10 is a defect and PackageCatalogProvider throws for it.
            // Reaching here means the catalog loaded and then went away, which it cannot —
            // so this is stated as a condition rather than left to an exception the caller
            // would meet halfway through an approved operation.
            return Failure(ProblemCodes.PackageNotInCatalog, component, plan.Operation);
        }

        var found = _provider.Current.Find(plan.PackageId);

        if (!found.IsSuccess || found.Value is not { } declaration)
        {
            return OperationResult<IReadOnlyList<ResolvedStep>>.Failure([.. found.Problems]);
        }

        // The declaration the user was shown and the declaration that would now run must be
        // the same one. The catalog is shipped content, but nothing stops it being reloaded
        // between planning and resolving, and a silent re-plan would run work nobody
        // approved. Refusing costs the question being asked again; nothing has changed yet.
        if (!string.Equals(declaration.Revision, plan.DeclarationRevision, StringComparison.Ordinal))
        {
            return Failure(ProblemCodes.PlanDeclarationChanged, component, plan.Operation);
        }

        if (!declaration.Operations.TryGetValue(plan.Operation, out var steps))
        {
            return Failure(ProblemCodes.PlanOperationNotDeclared, component, plan.Operation);
        }

        // The operation's own values, plus the one the operation could not know when it was
        // planned. Copied rather than mutated: the plan is a record the caller still holds,
        // and a resolver that wrote into it would leave the second attempt resolving
        // against the first attempt's root.
        var values = new Dictionary<string, string>(plan.Values, StringComparer.Ordinal)
        {
            [RootPlaceholder] = request.VersionedRoot,
            [DeclaredValueSource.ProgramsPlaceholder] = _paths.SharedProgramsDirectory,
        };

        return StepResolver.Resolve(
            ModuleAdditions.Insert(plan.SettingsOnly ? StepResolver.SettingsOf(steps) : steps, plan.Additions),
            new StepResolutionContext
            {
                VersionedRoot = request.VersionedRoot,
                ArtifactPath = request.ArtifactPath,
                AdditionPaths = request.AdditionPaths,
                Modules = declaration.Modules,
                PreviousRoot = request.PreviousRoot,
                Values = values,
                Component = component,
            });
    }

    private static OperationResult<IReadOnlyList<ResolvedStep>> Failure(
        string code,
        string component,
        string detail) =>
        OperationResult<IReadOnlyList<ResolvedStep>>.Failure(
            Problem.Error(code, component, detail));
}
