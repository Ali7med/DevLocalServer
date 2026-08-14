namespace DevServer.Core.Domain;

/// <summary>
/// The order several Packages' services are started in, and what a failure takes with it.
/// </summary>
/// <remarks>
/// <para>
/// <b>CR-46(a) and CR-46(b), in one place.</b> The owner's answer is that start order is
/// <em>derived</em> from the declared dependencies rather than stated by a user, and that a
/// failed start stops the failing service and everything that depends on it while leaving
/// everything independent of it running. Both halves are the same graph read in opposite
/// directions, so both live here: two implementations of "what depends on what" would
/// eventually disagree, and the disagreement would show up as an Environment that started in
/// one order and rolled back along another.
/// </para>
/// <para>
/// <b>It holds no declaration and reads none.</b> Rule 3 leaves declaration-reading to the
/// Package Definition layer, so the edges arrive as a function the caller supplies — in
/// practice <c>IDeclaredDependencySource.Own</c>, projected to identifiers. That is also what
/// makes this testable without a catalog, and what lets both the Environment Manager's
/// activation and the Project's start order use one definition instead of two.
/// </para>
/// <para>
/// <b>Only edges between members count.</b> A Package requiring something the Environment
/// does not supply is not an ordering constraint — it is either installed and irrelevant to
/// the order, or missing, which is <c>EnvironmentValidator</c>'s answer and not this one's.
/// Treating it as an edge would let an absent Package silently reorder the present ones.
/// </para>
/// </remarks>
public static class StartOrder
{
    /// <summary>
    /// Orders <paramref name="members"/> so each comes after everything it requires.
    /// </summary>
    /// <param name="members">
    /// The Packages to order, in the order the caller stated them — the Environment's own
    /// <c>Supplies</c> list.
    /// </param>
    /// <param name="requires">What one Package declares it requires, by identifier.</param>
    /// <remarks>
    /// <para>
    /// <b>Stable, and that is CR-46(a)'s tie-break.</b> Among Packages that neither requires
    /// the other, the caller's own order is kept, because <c>SuppliedPackage</c> deliberately
    /// gained no rank field: the alternative was a number a user maintains, that goes stale
    /// the moment a declaration changes, and that can state an order the declarations
    /// contradict.
    /// </para>
    /// <para>
    /// <b>A cycle is ordered, not rejected.</b> Two Packages that require each other cannot
    /// both start second, and there is nothing this application can do about a declaration
    /// that says so — it is shipped content, and refusing to start an Environment over it
    /// would make a catalog defect look like the user's problem. So the cycle's members keep
    /// the caller's order among themselves and everything outside it is still placed
    /// correctly. Reported, if anywhere, by whoever validates declarations; not invented here.
    /// </para>
    /// </remarks>
    public static IReadOnlyList<PackageId> Of(
        IReadOnlyList<PackageId> members,
        Func<PackageId, IReadOnlyList<PackageId>> requires)
    {
        ArgumentNullException.ThrowIfNull(members);
        ArgumentNullException.ThrowIfNull(requires);

        var present = new HashSet<PackageId>(members);
        var pending = new List<PackageId>(members);
        var placed = new HashSet<PackageId>();
        var ordered = new List<PackageId>(members.Count);

        while (pending.Count > 0)
        {
            var index = pending.FindIndex(member =>
                Edges(member, requires, present).All(placed.Contains));

            // Nothing is ready, so what remains contains a cycle. The first of them in the
            // caller's order goes next: the loop has to advance, and advancing by the stated
            // order is the one choice that is not arbitrary.
            index = index < 0 ? 0 : index;

            ordered.Add(pending[index]);
            placed.Add(pending[index]);
            pending.RemoveAt(index);
        }

        return ordered;
    }

    /// <summary>
    /// Everything in <paramref name="members"/> that reaches <paramref name="failed"/> through
    /// declared requirements — the failure's closure, and it excludes <paramref name="failed"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>CR-46(b).</b> When a service fails to start, these are the ones that must not be
    /// attempted and, if already running, must be stopped: they were going to be started after
    /// it <em>because of</em> it. Everything else is untouched — a full rollback would throw
    /// away work that succeeded and is correct, and a blind continue would start a web server
    /// against a database that is not there.
    /// </para>
    /// <para>
    /// <b>Transitive, because dependence is.</b> If C requires B and B requires A, then A
    /// failing takes both, and a closure that stopped at the direct dependents would leave C
    /// running against a B that never started — the exact half-up state this containment
    /// exists to prevent.
    /// </para>
    /// </remarks>
    public static IReadOnlyList<PackageId> Dependents(
        PackageId failed,
        IReadOnlyList<PackageId> members,
        Func<PackageId, IReadOnlyList<PackageId>> requires)
    {
        ArgumentNullException.ThrowIfNull(members);
        ArgumentNullException.ThrowIfNull(requires);

        var present = new HashSet<PackageId>(members);
        var closure = new HashSet<PackageId> { failed };
        var grew = true;

        // Repeated sweeps rather than a recursive walk, so a declared cycle terminates: the
        // set only ever grows, and a sweep that adds nothing ends it.
        while (grew)
        {
            grew = false;

            foreach (var member in members)
            {
                if (!closure.Contains(member)
                    && Edges(member, requires, present).Any(closure.Contains))
                {
                    closure.Add(member);
                    grew = true;
                }
            }
        }

        // In the caller's order, and without the failure itself: the caller already knows
        // which one failed, and reporting it inside its own closure would have it counted
        // twice in whatever the user is shown.
        return [.. members.Where(member => member != failed && closure.Contains(member))];
    }

    /// <summary>What one member requires that is also a member.</summary>
    private static IEnumerable<PackageId> Edges(
        PackageId member,
        Func<PackageId, IReadOnlyList<PackageId>> requires,
        HashSet<PackageId> present) =>
        requires(member).Where(required => required != member && present.Contains(required));
}
