using DevServer.Core.Abstractions;
using DevServer.Core.Domain;

namespace DevServer.Packages.Declarations;

/// <summary>
/// Reads <c>dependsOn</c> across the catalog and reports which candidates require a target.
/// </summary>
/// <remarks>
/// A projection over the loaded catalog, performing no IO — the arrangement
/// <see cref="DeclaredServiceEndpointSource"/> and <see cref="CatalogIndexSource"/> already
/// establish (`14` §5.6).
/// </remarks>
public sealed class DeclaredRequirementSource : IDeclaredRequirementSource
{
    private readonly PackageCatalogProvider _provider;

    public DeclaredRequirementSource(PackageCatalogProvider provider) => _provider = provider;

    /// <inheritdoc />
    public bool CanReadDeclarations => _provider.IsLoaded;

    /// <inheritdoc />
    public IReadOnlyList<PackageId> Dependants(PackageId target, IReadOnlyList<PackageId> candidates)
    {
        ArgumentNullException.ThrowIfNull(candidates);

        if (!_provider.IsLoaded)
        {
            return [];
        }

        var catalog = _provider.Current;
        var dependants = new List<PackageId>();

        foreach (var candidate in candidates)
        {
            // A Package does not depend on itself, and a declaration that named itself
            // would otherwise make every removal report the thing being removed as its own
            // casualty.
            if (candidate == target)
            {
                continue;
            }

            var found = catalog.Find(candidate);

            // Installed, but no longer declared. Its requirements cannot be read, so it
            // cannot be confirmed as a dependant or ruled out as one. Silence here is
            // correct only because the caller reports the unreadable case separately.
            if (!found.IsSuccess || found.Value is not { } declaration)
            {
                continue;
            }

            if (declaration.DependsOn.Any(dependency => dependency.PackageId == target))
            {
                dependants.Add(candidate);
            }
        }

        return dependants;
    }
}
