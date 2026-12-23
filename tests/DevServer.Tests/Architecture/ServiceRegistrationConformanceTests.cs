using System.Reflection;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Packages.Declarations;
using Xunit;

namespace DevServer.Tests.Architecture;

/// <summary>
/// Protects the absence CR-34 was chosen for: there is <b>one</b> way a service gets
/// registered, and no declared kind selecting between two.
/// </summary>
/// <remarks>
/// <para>
/// CR-34 rejected "registration fields plus a kind" not because it was weaker but because it
/// <em>does not solve the problem</em>: some tools have a self-registration switch and some
/// never will, so a declared kind ends with both mechanisms in the solution and the
/// difference between two tools living in a code path — Rule 3 erosion by exactly the route
/// the conformance scan exists to catch. The answer's whole benefit is the absence, and an
/// absence is the one thing a normal test cannot assert.
/// </para>
/// <para>
/// So this file asserts it the way <see cref="StepVocabularyTests"/> asserts the step count:
/// by pinning the members <b>by name</b>. Reintroducing a kind then means editing a list in a
/// test that says why there is not one — a deliberate act, reviewed, rather than a field
/// added to a record because it seemed convenient. That is the whole request CR-34
/// consequence 1 makes of the conformance suite, stated in its own words: "a conformance test
/// should make adding one deliberate rather than easy".
/// </para>
/// </remarks>
public sealed class ServiceRegistrationConformanceTests
{
    private static readonly Assembly Core = typeof(ServiceName).Assembly;
    private static readonly Assembly Packages = typeof(DevServer.Packages.PackagesAssemblyMarker).Assembly;

    /// <summary>Words a per-tool registration mechanism would have to be called something like.</summary>
    /// <remarks>
    /// Matched on names rather than on intent, and deliberately broad. The point is not to be
    /// exhaustive about what someone might name it — nothing could be — but that the obvious
    /// names are taken, so the shortest path to a second mechanism runs through this file.
    /// </remarks>
    private static readonly string[] ForbiddenNames =
    [
        "ServiceKind",
        "ServiceRegistrationKind",
        "RegistrationKind",
        "RegistrationMethod",
        "ServiceHostingKind",
        "SelfRegistering",
    ];

    [Fact]
    public void The_define_service_step_carries_exactly_the_members_CR_34_named()
    {
        // Service name, display name, start type and account — and no kind. The list is
        // pinned rather than counted, because a count would pass for the wrong members.
        //
        // The service name is *absent* from this list on purpose (CR-34 consequence 2): it is
        // derived by the application from identity and version, so two declarations cannot
        // collide on one and a stranded entry is attributable by inspection. A declaration
        // that could state a name would give both of those properties away.
        //
        // ENVIRONMENT WAS ADDED 2026-08-02, AND THIS EDIT IS THE REVIEW CR-34 DEMANDS. CR-42
        // makes a service whose tool is configured by an environment variable expressible as
        // data — a map read by L2, carried through the step contract, applied by the generic
        // host to the child. It is not a `kind`, not a second registration mechanism, and not
        // a discriminator any workflow branches on: it is one more opaque piece of the single
        // registration's data, exactly as Arguments is. Admitting it here is the deliberate,
        // reviewed act this test exists to force — editing this list, not adding a field to a
        // record because it seemed convenient. The absence CR-34 protects is the absence of a
        // *kind*, and that absence is intact.
        //
        // WORKINGDIRECTORY WAS ADDED 2026-12-23 (CR-81), on the same terms. The host was always told a
        // folder; a tool that splits its data path at every space needs it to be the data folder.
        var declared = typeof(DefineServiceStep)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Select(property => property.Name)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(
            new[] { "Account", "Arguments", "DisplayName", "Environment", "Executable", "Kind", "Readiness", "StartType", "WorkingDirectory" },
            declared);
    }

    [Fact]
    public void The_only_kind_a_declared_service_carries_is_the_step_kind()
    {
        // `Kind` above is StepKind.DefineService — which kind of *step* this is, from the
        // closed set `17` §3.5 defines and the one every other step record carries too. That
        // is not the kind CR-34 rejected, and this says so in a way that fails if it ever
        // becomes one.
        var kind = typeof(DefineServiceStep).GetProperty("Kind", BindingFlags.Public | BindingFlags.Instance);

        Assert.NotNull(kind);
        Assert.Equal(typeof(StepKind), kind!.PropertyType);
    }

    [Fact]
    public void Nothing_names_a_kind_of_service_registration()
    {
        // The second route to the same erosion: not a field on the step, but a type or member
        // anywhere in the two layers that decides *how* a particular tool is registered. One
        // mechanism means there is nothing for such a name to describe.
        var offenders =
            from assembly in new[] { Core, Packages }
            from type in assembly.GetTypes()
            from name in Names(type)
            where ForbiddenNames.Any(forbidden => name.Contains(forbidden, StringComparison.Ordinal))
            select $"{type.FullName}: {name}";

        Assert.Empty(offenders.Distinct().ToArray());
    }

    [Fact]
    public void There_is_one_way_to_register_a_service()
    {
        // The contract is the mechanism, so a second mechanism would arrive as a second
        // member. One register, one deregister — and a registration shape carrying no
        // discriminator, because the moment it carries one the workflows can branch on it.
        var registry = typeof(IServiceRegistry);

        Assert.Single(registry.GetMethods(), method => method.Name.StartsWith("Register", StringComparison.Ordinal));
        Assert.Single(registry.GetMethods(), method => method.Name.StartsWith("Deregister", StringComparison.Ordinal));

        var discriminators = typeof(ServiceRegistration)
            .GetProperties()
            .Where(property => property.Name.Contains("Kind", StringComparison.Ordinal))
            .Select(property => property.Name)
            .ToArray();

        Assert.Empty(discriminators);
    }

    [Fact]
    public void A_service_name_is_derived_and_carries_the_prefix_that_identifies_it_as_ours()
    {
        // CR-34 consequence 2, both halves. Two Packages cannot collide because the
        // identifier is in the name; two versions of one Package cannot collide because the
        // version is too — and `Managed` placement keeps several installed at once, each
        // separately controllable.
        var id = Id("sample");
        var other = Id("other");

        Assert.NotEqual(ServiceName.Derive(id, "1.0").Value, ServiceName.Derive(other, "1.0").Value);
        Assert.NotEqual(ServiceName.Derive(id, "1.0").Value, ServiceName.Derive(id, "2.0").Value);

        // And the inspection half: an entry stranded by a failed removal is attributable by
        // reading it, which is what a user does in the Services applet and what the elevated
        // helper does before it touches anything.
        Assert.True(ServiceName.IsDerived(ServiceName.Derive(id, "1.0").Value));
        Assert.False(ServiceName.IsDerived("MySQL80"));
        Assert.False(ServiceName.IsDerived(null));
    }

    [Fact]
    public void A_derived_name_carries_nothing_the_service_control_manager_refuses()
    {
        // Windows rejects a service name containing a path separator, and a version string is
        // vendor text: `2.47.1-64-bit`, `v20.11.0`, and anything else a vendor decides to
        // write. Neutralized rather than trusted, so no declaration can produce a name the
        // platform will not accept.
        var name = ServiceName.Derive(Id("sample"), @"1.0/beta\2");

        Assert.DoesNotContain('/', name.Value);
        Assert.DoesNotContain('\\', name.Value);
        Assert.StartsWith(ServiceName.Prefix, name.Value, StringComparison.Ordinal);
    }

    private static IEnumerable<string> Names(Type type)
    {
        yield return type.Name;

        foreach (var member in type.GetMembers(
            BindingFlags.Public | BindingFlags.NonPublic |
            BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
        {
            yield return member.Name;
        }
    }

    private static PackageId Id(string value)
    {
        Assert.True(PackageId.TryCreate(value, out var id));
        return id!.Value;
    }
}
