using DevServer.Core.Domain;
using DevServer.Core.Modules.PackageManager;
using DevServer.Core.Results;

namespace DevServer.Core.Abstractions;

/// <summary>
/// Projects, out of a declaration, what one Package itself requires and conflicts with.
/// </summary>
/// <remarks>
/// <para>
/// The declared half of dependency verification (`13` slice 2.10), and the opposite
/// direction from <see cref="IDeclaredRequirementSource"/>: that answers "which of these
/// installed Packages require the target" for a removal's impact; this answers "what does
/// this one Package require and conflict with", for a check made before the user commits to
/// installing it. Neither reads the other's declaration — <c>DependsOn</c> and
/// <c>IncompatibleWith</c> (`17` §3.3) are read once, here, and both questions project the
/// same fields to a different shape.
/// </para>
/// <para>
/// The fact comes from the declaration, so it is established here rather than by the
/// caller: only the Package Definition layer may read one (Rule 3, `14` §5.6). The same
/// arrangement as <see cref="IDeclaredRequirementSource"/> and
/// <see cref="IDeclaredValueSource"/>, and not a new pattern.
/// </para>
/// <para>
/// A projection over the catalog already in memory. Synchronous and performing no IO, for
/// the reason <see cref="IDeclaredValueSource"/> gives.
/// </para>
/// </remarks>
public interface IDeclaredDependencySource
{
    /// <summary>What <paramref name="packageId"/> itself declares it requires and conflicts with.</summary>
    OperationResult<DeclaredDependencies> Own(PackageId packageId);
}

/// <summary>One Package's own declared requirements and conflicts.</summary>
public sealed record DeclaredDependencies
{
    public required IReadOnlyList<PackageRequirement> Requires { get; init; }

    public required IReadOnlyList<PackageConflict> ConflictsWith { get; init; }
}
