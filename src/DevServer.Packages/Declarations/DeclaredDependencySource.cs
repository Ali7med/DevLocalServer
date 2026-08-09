using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.PackageManager;
using DevServer.Core.Results;

namespace DevServer.Packages.Declarations;

/// <summary>
/// Reads <c>dependsOn</c> and <c>incompatibleWith</c> off one Package's own declaration.
/// </summary>
/// <remarks>
/// A projection over the loaded catalog, performing no IO — the arrangement
/// <see cref="DeclaredRequirementSource"/> and <see cref="DeclaredValueSource"/> already
/// establish (`14` §5.6).
/// </remarks>
public sealed class DeclaredDependencySource : IDeclaredDependencySource
{
    private readonly PackageCatalogProvider _provider;

    public DeclaredDependencySource(PackageCatalogProvider provider) => _provider = provider;

    /// <inheritdoc />
    public OperationResult<DeclaredDependencies> Own(PackageId packageId)
    {
        if (!_provider.IsLoaded)
        {
            // Reading before §14.2 stage 10 is a defect and the provider throws for it.
            // Stated as a condition anyway so a caller meets a reported refusal rather than
            // an exception from inside a check it was making.
            return OperationResult<DeclaredDependencies>.Failure(
                Problem.Error(ProblemCodes.PackageNotInCatalog, packageId.Value));
        }

        var found = _provider.Current.Find(packageId);

        if (found.Value is not { } declaration)
        {
            return OperationResult<DeclaredDependencies>.Failure([.. found.Problems]);
        }

        return OperationResult<DeclaredDependencies>.Success(new DeclaredDependencies
        {
            Requires =
            [
                .. declaration.DependsOn.Select(dependency => new PackageRequirement
                {
                    PackageId = dependency.PackageId,
                    Minimum = dependency.Minimum,
                    Maximum = dependency.Maximum,
                }),
            ],
            ConflictsWith =
            [
                .. declaration.IncompatibleWith.Select(conflict => new PackageConflict
                {
                    PackageId = conflict.PackageId,
                    ReasonCode = conflict.ReasonCode,
                }),
            ],
        });
    }
}
