using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.PackageManager;
using DevServer.Core.Results;

namespace DevServer.Tests.Support;

/// <summary>
/// What a Package's declaration says it requires and conflicts with, without a declaration.
/// </summary>
/// <remarks>
/// Answers "nothing required, nothing conflicting" by default, the same reasoning
/// <see cref="FakeDeclaredServiceSource"/> gives: a double that invented a requirement would
/// have every install in the suite refuse for a reason no test arranged.
/// </remarks>
internal sealed class FakeDeclaredDependencySource : IDeclaredDependencySource
{
    private readonly Dictionary<string, DeclaredDependencies> _dependencies = new(StringComparer.Ordinal);

    /// <summary>Every Package this was asked about, so a test can assert it was consulted.</summary>
    public List<PackageId> Asked { get; } = [];

    /// <summary>Declares what one Package itself requires and conflicts with.</summary>
    public FakeDeclaredDependencySource Declaring(
        PackageId packageId,
        IReadOnlyList<PackageRequirement>? requires = null,
        IReadOnlyList<PackageConflict>? conflictsWith = null)
    {
        _dependencies[packageId.Value] = new DeclaredDependencies
        {
            Requires = requires ?? [],
            ConflictsWith = conflictsWith ?? [],
        };

        return this;
    }

    public OperationResult<DeclaredDependencies> Own(PackageId packageId)
    {
        Asked.Add(packageId);

        return OperationResult<DeclaredDependencies>.Success(
            _dependencies.GetValueOrDefault(packageId.Value) ?? new DeclaredDependencies
            {
                Requires = [],
                ConflictsWith = [],
            });
    }
}
