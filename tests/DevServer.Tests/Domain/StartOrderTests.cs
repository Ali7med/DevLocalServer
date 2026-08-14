using DevServer.Core.Domain;
using Xunit;

namespace DevServer.Tests.Domain;

/// <summary>
/// CR-46(a) and CR-46(b) as the one graph they are: the order supplied services start in, and
/// what a service that would not start takes down with it.
/// </summary>
/// <remarks>
/// <para>
/// Asserted against <see cref="StartOrder"/> itself rather than through an activation, because
/// the two halves are read in opposite directions and the failure this suite exists to catch is
/// them disagreeing. Through a module, a wrong <c>Dependents</c> and a wrong <c>Of</c> can
/// cancel out and the activation still looks right.
/// </para>
/// <para>
/// No catalog and no declaration anywhere in here. Rule 3 leaves declaration-reading to the
/// Package Definition layer, so the edges arrive as a function — which is what makes the graph
/// assertable without arranging an installed Package for every node in it.
/// </para>
/// <para>
/// Every arrangement lists its members in an order the declarations contradict. A chain stated
/// dependency-first would pass under an implementation that simply returned its input, and that
/// implementation is exactly the one CR-46(a) rejected when <c>SuppliedPackage</c> gained no
/// rank field.
/// </para>
/// </remarks>
public sealed class StartOrderTests
{
    private static PackageId Package(string id)
    {
        Assert.True(PackageId.TryCreate(id, out var parsed));
        return parsed.Value;
    }

    private static IReadOnlyList<PackageId> Members(params string[] ids) => [.. ids.Select(Package)];

    /// <summary>What each Package declares it requires, as the function StartOrder takes it.</summary>
    /// <remarks>
    /// A Package absent from the arrangement requires nothing, which is both the common case in
    /// a real catalog and the answer <c>DeclaredRequirements</c> gives for a declaration that
    /// could not be read at all.
    /// </remarks>
    private static Func<PackageId, IReadOnlyList<PackageId>> Declaring(
        params (string Package, string[] Requires)[] declarations)
    {
        var edges = new Dictionary<string, IReadOnlyList<PackageId>>(StringComparer.Ordinal);

        foreach (var (package, requires) in declarations)
        {
            edges[package] = Members(requires);
        }

        return packageId => edges.GetValueOrDefault(packageId.Value, []);
    }

    /// <summary>The identifiers, so a failed assertion reads as the sequence it is about.</summary>
    private static IReadOnlyList<string> Names(IReadOnlyList<PackageId> members) =>
        [.. members.Select(member => member.Value)];

    // ---- the order services start in (CR-46(a)) ----

    [Fact]
    public void The_order_is_derived_from_the_declarations_and_not_from_the_order_they_were_listed_in()
    {
        // CR-46(a) as the owner answered it on 2026-08-13: the order is derived, never stated.
        // Listed here web-first, which is precisely the wrong order — so an implementation that
        // handed its input back would start a web server before the database underneath it, and
        // this is the assertion that would say so.
        var ordered = StartOrder.Of(
            Members("acme-web", "acme-runtime", "acme-database"),
            Declaring(
                ("acme-web", ["acme-runtime"]),
                ("acme-runtime", ["acme-database"])));

        Assert.Equal(["acme-database", "acme-runtime", "acme-web"], Names(ordered));
    }

    [Fact]
    public void Packages_that_require_nothing_of_each_other_keep_the_order_the_caller_stated()
    {
        // The tie-break CR-46(a) names, and the reason it is the caller's own list: the
        // alternative was a rank a user maintains, which goes stale the moment a declaration
        // changes and can state an order the declarations contradict.
        var ordered = StartOrder.Of(
            Members("acme-web", "acme-runtime", "acme-database"),
            Declaring());

        Assert.Equal(["acme-web", "acme-runtime", "acme-database"], Names(ordered));
    }

    [Fact]
    public void A_requirement_on_something_the_environment_does_not_supply_is_not_an_ordering_constraint()
    {
        // Only edges between members count. A Package requiring something the Environment does
        // not supply is either installed and irrelevant to the order or missing, which is
        // EnvironmentValidator's answer to give. Counted as an edge it could never be satisfied,
        // and the web server here would be pushed behind two Packages it has nothing to do with
        // — an absent Package silently reordering the present ones.
        var ordered = StartOrder.Of(
            Members("acme-web", "acme-runtime", "acme-database"),
            Declaring(("acme-web", ["acme-absent"])));

        Assert.Equal(["acme-web", "acme-runtime", "acme-database"], Names(ordered));
    }

    [Fact]
    public void A_package_that_names_itself_is_not_waiting_for_anything()
    {
        // A declaration that lists its own Package is a catalog defect, not a service that
        // starts after itself. Read as an edge it would never become ready and would be
        // demoted behind everything stated after it, which is what this arrangement would show.
        var ordered = StartOrder.Of(
            Members("acme-runtime", "acme-database"),
            Declaring(("acme-runtime", ["acme-runtime"])));

        Assert.Equal(["acme-runtime", "acme-database"], Names(ordered));
    }

    [Fact]
    public void Two_packages_that_require_each_other_are_ordered_rather_than_refused()
    {
        // A declaration is shipped content. Refusing to activate an Environment over a cycle in
        // it would make a catalog defect look like the user's problem, with no repair they could
        // carry out — so the cycle's members keep the caller's order among themselves, and the
        // tooling outside the cycle is still placed after the runtime it requires.
        var ordered = StartOrder.Of(
            Members("acme-runtime", "acme-database", "acme-tooling"),
            Declaring(
                ("acme-runtime", ["acme-database"]),
                ("acme-database", ["acme-runtime"]),
                ("acme-tooling", ["acme-runtime"])));

        Assert.Equal(["acme-runtime", "acme-database", "acme-tooling"], Names(ordered));
    }

    [Fact]
    public void Every_member_is_placed_exactly_once_however_the_declarations_read()
    {
        // The sweep starts what this returns and nothing else. A member dropped here is a
        // service the user asked for that is never attempted and never reported; a member
        // returned twice is a second start issued against something already running.
        var members = Members("acme-web", "acme-runtime", "acme-database");

        var ordered = StartOrder.Of(
            members,
            Declaring(
                ("acme-web", ["acme-database"]),
                ("acme-database", ["acme-web"]),
                ("acme-runtime", ["acme-web", "acme-database"])));

        Assert.Equal(members.Count, ordered.Count);
        Assert.Equal(ordered.Count, ordered.Distinct().Count());
        Assert.All(members, member => Assert.Contains(member, ordered));
    }

    [Fact]
    public void An_environment_that_supplies_nothing_orders_nothing()
    {
        // `05` allows an Environment that supplies no Package, so this is an empty answer rather
        // than a refusal: failing here would be the application objecting to a definition it
        // permitted the user to create.
        Assert.Empty(StartOrder.Of([], Declaring()));
    }

    // ---- what a failure takes with it (CR-46(b)) ----

    [Fact]
    public void A_failure_takes_everything_that_reaches_it_and_not_only_what_names_it()
    {
        // Transitive, because dependence is. The web server requires the runtime and the runtime
        // requires the database, so a closure that stopped at the direct dependents would leave
        // the web server running against a runtime that never started — the exact half-up state
        // this containment exists to prevent.
        var dependents = StartOrder.Dependents(
            Package("acme-database"),
            Members("acme-database", "acme-runtime", "acme-web"),
            Declaring(
                ("acme-runtime", ["acme-database"]),
                ("acme-web", ["acme-runtime"])));

        Assert.Equal(["acme-runtime", "acme-web"], Names(dependents));

        // The caller already knows which one failed. Counted inside its own closure it would be
        // shown to the user twice — once as the service that failed, once as a casualty of it.
        Assert.DoesNotContain(Package("acme-database"), dependents);
    }

    [Fact]
    public void A_package_that_does_not_reach_the_failure_is_left_alone()
    {
        // The half of CR-46(b) that is not a rollback: everything independent of the failure
        // carries on and starts. Taking the tooling down as well would throw away work that
        // succeeded and is correct, and that another Project sharing the Environment may be
        // using right now.
        var dependents = StartOrder.Dependents(
            Package("acme-database"),
            Members("acme-database", "acme-runtime", "acme-tooling"),
            Declaring(("acme-runtime", ["acme-database"])));

        Assert.Equal(["acme-runtime"], Names(dependents));
    }

    [Fact]
    public void The_dependents_are_reported_in_the_order_the_caller_stated_them()
    {
        // The caller shows this list beside the list it passed in, so it is the caller's order
        // that has to survive rather than the order the closure happened to grow in — which is
        // a sweep detail no user has any way to interpret.
        var dependents = StartOrder.Dependents(
            Package("acme-database"),
            Members("acme-web", "acme-runtime", "acme-database"),
            Declaring(
                ("acme-runtime", ["acme-database"]),
                ("acme-web", ["acme-runtime"])));

        Assert.Equal(["acme-web", "acme-runtime"], Names(dependents));
    }

    [Fact]
    public void A_failure_nothing_depends_on_takes_nothing_with_it()
    {
        // The top of the chain. The database and the runtime under a failed web server are
        // still doing exactly what they were asked to do, and stopping them would be this
        // application undoing an operation that worked.
        var dependents = StartOrder.Dependents(
            Package("acme-web"),
            Members("acme-database", "acme-runtime", "acme-web"),
            Declaring(
                ("acme-runtime", ["acme-database"]),
                ("acme-web", ["acme-runtime"])));

        Assert.Empty(dependents);
    }

    [Fact]
    public void A_declared_cycle_does_not_prevent_the_closure_from_being_answered()
    {
        // The same shipped-content defect as above, read in the other direction. A recursive
        // walk would not return here at all, and an activation that hung is worse for the user
        // than either answer this could give.
        var dependents = StartOrder.Dependents(
            Package("acme-runtime"),
            Members("acme-runtime", "acme-database"),
            Declaring(
                ("acme-runtime", ["acme-database"]),
                ("acme-database", ["acme-runtime"])));

        Assert.Equal(["acme-database"], Names(dependents));
    }
}
