using DevServer.Core.Domain;

namespace DevServer.Core.Abstractions;

/// <summary>
/// Projects, out of the declarations, which Packages require a given one.
/// </summary>
/// <remarks>
/// <para>
/// The Package Definition layer's half of the dependants question (CR-29a). "Which
/// installed Packages require this one" is two facts: <em>requires</em> is declared
/// (<c>17</c> §3.3) and only this layer may read a declaration (Rule 3, §5.6);
/// <em>installed</em> belongs to the Version Manager. Neither can answer alone, so this
/// answers the declared half and the Version Manager intersects it with what is on the
/// machine.
/// </para>
/// <para>
/// The same arrangement as <see cref="IServiceEndpointSource"/> and
/// <see cref="IPackageIndexSource"/>, and for the same reason: without it the Core would
/// have to read <c>DependsOn</c> itself, and a Core that knows the shape of a declaration
/// is one declaration-format change away from a compile error in the layer that is
/// supposed to be independent of it.
/// </para>
/// <para>
/// A projection over data it is handed — the candidates arrive as an argument and nothing
/// here performs IO (§5.6).
/// </para>
/// </remarks>
public interface IDeclaredRequirementSource
{
    /// <summary>
    /// Which of <paramref name="candidates"/> declare a requirement on
    /// <paramref name="target"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Candidates rather than "everything declared", because the question being asked is
    /// about this machine: a Package that requires the target but is not installed breaks
    /// nothing when the target is removed, and naming it in an approval would describe a
    /// consequence that cannot occur.
    /// </para>
    /// <para>
    /// A candidate the catalog no longer declares contributes nothing rather than raising
    /// an error. Its requirements are genuinely unreadable, and that is reported once by
    /// the caller — see <see cref="Results.ProblemCodes.RemovalDependantsUnknown"/> — not
    /// as a failure of the projection.
    /// </para>
    /// </remarks>
    IReadOnlyList<PackageId> Dependants(PackageId target, IReadOnlyList<PackageId> candidates);

    /// <summary>
    /// Whether the catalog is loaded and its declarations can therefore be read at all.
    /// </summary>
    /// <remarks>
    /// The distinction the caller must be able to state: an empty result from a loaded
    /// catalog means "nothing requires it", and an empty result from an unloaded one means
    /// "this application cannot say". Collapsing the two would report the reassuring
    /// answer in the case where nothing is known — which is the sentence CR-14 rule 5
    /// exists to prevent.
    /// </remarks>
    bool CanReadDeclarations { get; }
}
