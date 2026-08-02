using DevServer.Core.Abstractions;
using DevServer.Core.Domain;

namespace DevServer.Tests.Support;

/// <summary>
/// The declared half of the dependants question, stated by the test rather than read.
/// </summary>
/// <remarks>
/// <para>
/// CR-29a. The real projection reads <c>dependsOn</c> across the catalog; the Version
/// Manager only intersects that with what is installed. This double supplies the declared
/// edges directly, so a test about the intersection does not have to author a catalog to
/// express it.
/// </para>
/// <para>
/// <see cref="CanReadDeclarations"/> defaults to true because that is the ordinary case,
/// and the tests that care about the other one set it deliberately — a default of false
/// would make every unrelated test exercise the degraded path without saying so.
/// </para>
/// </remarks>
internal sealed class FakeDeclaredRequirementSource : IDeclaredRequirementSource
{
    /// <summary>Which Packages declare a requirement on which, keyed by the required one.</summary>
    public IReadOnlyDictionary<PackageId, IReadOnlyList<PackageId>> DeclaredDependants { get; init; } =
        new Dictionary<PackageId, IReadOnlyList<PackageId>>();

    /// <inheritdoc />
    public bool CanReadDeclarations { get; init; } = true;

    /// <inheritdoc />
    public IReadOnlyList<PackageId> Dependants(PackageId target, IReadOnlyList<PackageId> candidates)
    {
        if (!DeclaredDependants.TryGetValue(target, out var declared))
        {
            return [];
        }

        // Intersected here as well as in the module, because the contract says candidates
        // bound the answer: a double that ignored them would let a module bug — handing
        // over the wrong candidate set — pass every test.
        return [.. declared.Where(candidates.Contains)];
    }
}
