using DevServer.Core.Abstractions;
using DevServer.Core.Domain;

namespace DevServer.Core.Capabilities;

/// <summary>
/// The edges CR-46(a)'s ordering is derived from, read once for every caller that orders.
/// </summary>
/// <remarks>
/// <para>
/// <b>One reading of the declaration, not three.</b> An Environment's activation, a Project's
/// start and the resolution that precedes it all order the same Packages by the same
/// dependencies, and each of them arriving at that list its own way is how the three would
/// eventually order the same Environment differently. What they share is not the projection —
/// that is <see cref="IDeclaredDependencySource"/>, and Rule 3 keeps it in L2 — but the
/// decision about what to do when the projection fails.
/// </para>
/// <para>
/// <b>A declaration that cannot be read yields no edges rather than a failure.</b> The
/// consequence is that the Package falls back to its position in the Environment's own
/// <c>Supplies</c> list, which is the tie-break CR-46(a) already names for Packages that
/// declare nothing. Refusing over it would make a catalog defect look like an Environment the
/// user may not activate, or a Project they may not start — a failure with no repair the user
/// could carry out.
/// </para>
/// </remarks>
internal static class DeclaredRequirements
{
    /// <summary>The ordering input <see cref="StartOrder"/> and <see cref="ServiceSweep"/> take.</summary>
    public static Func<PackageId, IReadOnlyList<PackageId>> From(
        IDeclaredDependencySource dependencies) =>
        packageId => Of(dependencies, packageId);

    /// <summary>What one Package declares it requires, or nothing when that cannot be read.</summary>
    public static IReadOnlyList<PackageId> Of(
        IDeclaredDependencySource dependencies,
        PackageId packageId)
    {
        var declared = dependencies.Own(packageId);

        if (declared is not { IsSuccess: true, Value: { } projected })
        {
            return [];
        }

        return [.. projected.Requires.Select(requirement => requirement.PackageId)];
    }
}
