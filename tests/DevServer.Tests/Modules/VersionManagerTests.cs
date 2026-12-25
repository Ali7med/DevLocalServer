using DevServer.Core.Domain;
using DevServer.Core.Modules.VersionManager.Workflow;
using DevServer.Core.Results;
using DevServer.Tests.Support;
using Xunit;

namespace DevServer.Tests.Modules;

/// <summary>
/// Verifies enumeration, resolution and isolation — the three things `03` asks of the
/// Version Manager.
/// </summary>
public sealed class VersionManagerTests
{
    private static PackageId Id(string value)
    {
        Assert.True(PackageId.TryCreate(value, out var id));
        return id.Value;
    }

    [Fact]
    public async Task Versions_are_ordered_numerically_not_as_text()
    {
        // The failure this prevents is silent and wrong in the worst direction: string
        // comparison puts 8.3.9 after 8.3.14, so "newest installed" would resolve to an
        // older build and the update check would offer a downgrade.
        var store = new FakeInstalledPackageStore()
            .With("sample", "8.3.9")
            .With("sample", "8.3.14")
            .With("sample", "8.2.26");

        var versions = await new VersionManagerModule(store, new FakeDeclaredRequirementSource(), new FakeUserPathRegistry()).InstalledAsync(Id("sample"));

        Assert.Equal(["8.3.14", "8.3.9", "8.2.26"], versions.Select(v => v.Version));
    }

    [Fact]
    public async Task Everything_installed_comes_with_the_newest_version_of_each_package_first()
    {
        var store = new FakeInstalledPackageStore()
            .With("sample", "8.3.9")
            .With("other", "1.0.0")
            .With("sample", "8.3.14");

        var all = await new VersionManagerModule(store, new FakeDeclaredRequirementSource(), new FakeUserPathRegistry()).AllInstalledAsync();

        Assert.Equal(["other 1.0.0", "sample 8.3.14", "sample 8.3.9"], all.Select(record => $"{record.PackageId.Value} {record.Version}"));
    }

    [Fact]
    public async Task Resolution_without_a_preference_picks_the_newest()
    {
        var store = new FakeInstalledPackageStore()
            .With("sample", "1.0.0")
            .With("sample", "1.2.0");

        var resolved = await new VersionManagerModule(store, new FakeDeclaredRequirementSource(), new FakeUserPathRegistry()).ResolveAsync(Id("sample"));

        Assert.True(resolved.IsSuccess);
        Assert.Equal("1.2.0", resolved.Value!.Version);
    }

    [Fact]
    public async Task An_explicit_version_is_honoured_exactly()
    {
        var store = new FakeInstalledPackageStore()
            .With("sample", "1.0.0")
            .With("sample", "1.2.0");

        var resolved = await new VersionManagerModule(store, new FakeDeclaredRequirementSource(), new FakeUserPathRegistry()).ResolveAsync(Id("sample"), "1.0.0");

        Assert.True(resolved.IsSuccess);
        Assert.Equal("1.0.0", resolved.Value!.Version);
    }

    [Fact]
    public async Task An_explicit_version_that_is_absent_is_reported_not_approximated()
    {
        // A Project pinned to one version and silently handed another surfaces as a bug in
        // the developer's own project rather than as a message from this application.
        var store = new FakeInstalledPackageStore().With("sample", "1.2.0");

        var resolved = await new VersionManagerModule(store, new FakeDeclaredRequirementSource(), new FakeUserPathRegistry()).ResolveAsync(Id("sample"), "1.0.0");

        Assert.False(resolved.IsSuccess);
        Assert.Contains(resolved.Problems, p => p.Code == "RequestedVersionNotInstalled");
    }

    [Fact]
    public async Task Resolving_a_package_that_is_not_installed_is_a_reported_outcome()
    {
        var resolved = await new VersionManagerModule(new FakeInstalledPackageStore(), new FakeDeclaredRequirementSource(), new FakeUserPathRegistry())
            .ResolveAsync(Id("sample"));

        Assert.False(resolved.IsSuccess);
        Assert.Contains(resolved.Problems, p => p.Code == "PackageNotInstalled");
    }

    [Fact]
    public void Two_versions_of_one_package_never_share_a_directory()
    {
        // `03` requires installing one version not to disturb another. Derived paths make
        // that hold by construction rather than by nobody making a mistake.
        var manager = new VersionManagerModule(new FakeInstalledPackageStore(), new FakeDeclaredRequirementSource(), new FakeUserPathRegistry());
        var root = Path.Combine(Path.GetTempPath(), "packages");

        var first = manager.VersionedRoot(root, Id("sample"), "1.0.0");
        var second = manager.VersionedRoot(root, Id("sample"), "1.2.0");

        Assert.NotEqual(first, second);
    }

    [Fact]
    public void Two_packages_never_share_a_directory_either()
    {
        var manager = new VersionManagerModule(new FakeInstalledPackageStore(), new FakeDeclaredRequirementSource(), new FakeUserPathRegistry());
        var root = Path.Combine(Path.GetTempPath(), "packages");

        var first = manager.VersionedRoot(root, Id("alpha"), "1.0.0");
        var second = manager.VersionedRoot(root, Id("beta"), "1.0.0");

        Assert.NotEqual(first, second);
    }

    [Theory]
    [InlineData("1.0.0", "1.0.1", -1)]
    [InlineData("1.0.10", "1.0.9", 1)]
    [InlineData("8.3", "8.3.0", 0)]
    [InlineData("2.0.0", "2.0.0-beta", 1)]
    [InlineData("11.4.4", "8.2.0", 1)]
    public void Version_ordering_follows_the_convention_the_tools_use(string left, string right, int expected)
    {
        Assert.True(PackageVersion.TryParse(left, out var a));
        Assert.True(PackageVersion.TryParse(right, out var b));

        Assert.Equal(expected, Math.Sign(a.Value.CompareTo(b.Value)));
    }

    [Fact]
    public void A_version_keeps_the_text_it_was_declared_with()
    {
        // It names a directory and appears in the installation record. Normalizing "8.3"
        // to "8.3.0" would produce a record that no longer matches the path it describes.
        Assert.True(PackageVersion.TryParse("8.3", out var version));

        Assert.Equal("8.3", version.Value.Value);
    }

    // ==========================================================================
    // Dependants and the data root — CR-29
    // ==========================================================================

    [Fact]
    public async Task Dependants_are_the_installed_Packages_that_declare_a_requirement()
    {
        // CR-29a. Two facts meeting: "requires" is declared and only L2 may read it,
        // "installed" is this module's. Neither answers alone.
        var store = new FakeInstalledPackageStore();
        await store.AddAsync(Record("sample", "1.0.0"));
        await store.AddAsync(Record("sample-consumer", "2.0.0"));

        var manager = new VersionManagerModule(store, new FakeDeclaredRequirementSource
        {
            DeclaredDependants = new Dictionary<PackageId, IReadOnlyList<PackageId>>
            {
                [Id("sample")] = [Id("sample-consumer")],
            },
        }, new FakeUserPathRegistry());

        var dependants = await manager.DependantsAsync(Id("sample"));

        Assert.True(dependants.IsSuccess);
        Assert.Equal([Id("sample-consumer")], dependants.Value);
        Assert.Empty(dependants.Problems);
    }

    [Fact]
    public async Task A_Package_that_declares_the_requirement_but_is_not_installed_is_not_a_dependant()
    {
        // Removing something nothing installed depends on breaks nothing. Naming it anyway
        // would describe a consequence that cannot occur, in the one message the user reads
        // before consenting.
        var store = new FakeInstalledPackageStore();
        await store.AddAsync(Record("sample", "1.0.0"));

        var manager = new VersionManagerModule(store, new FakeDeclaredRequirementSource
        {
            DeclaredDependants = new Dictionary<PackageId, IReadOnlyList<PackageId>>
            {
                [Id("sample")] = [Id("sample-consumer")],
            },
        }, new FakeUserPathRegistry());

        Assert.Empty((await manager.DependantsAsync(Id("sample"))).Value!);
    }

    [Fact]
    public async Task Two_installed_versions_of_one_Package_are_one_dependant()
    {
        var store = new FakeInstalledPackageStore();
        await store.AddAsync(Record("sample", "1.0.0"));
        await store.AddAsync(Record("sample-consumer", "1.0.0"));
        await store.AddAsync(Record("sample-consumer", "2.0.0"));

        var manager = new VersionManagerModule(store, new FakeDeclaredRequirementSource
        {
            DeclaredDependants = new Dictionary<PackageId, IReadOnlyList<PackageId>>
            {
                [Id("sample")] = [Id("sample-consumer")],
            },
        }, new FakeUserPathRegistry());

        Assert.Equal([Id("sample-consumer")], (await manager.DependantsAsync(Id("sample"))).Value);
    }

    [Fact]
    public async Task Unreadable_declarations_are_reported_rather_than_answered_with_an_empty_list()
    {
        // The distinction the whole member exists for: "nothing requires it" and "this
        // application cannot say" are the same shape and opposite meanings. Reporting the
        // first when the second is true is how a user comes to believe a removal is safe.
        var store = new FakeInstalledPackageStore();
        await store.AddAsync(Record("sample", "1.0.0"));

        var manager = new VersionManagerModule(
            store,
            new FakeDeclaredRequirementSource { CanReadDeclarations = false },
            new FakeUserPathRegistry());

        var dependants = await manager.DependantsAsync(Id("sample"));

        Assert.True(dependants.IsSuccess);
        Assert.Empty(dependants.Value!);
        Assert.Equal(
            ProblemCodes.RemovalDependantsUnknown,
            Assert.Single(dependants.Problems).Code);
    }

    [Fact]
    public void A_data_root_is_keyed_by_Package_and_never_by_version()
    {
        // CR-29b, and the reason it is not a detail: CR-23 makes an update install into a
        // new versioned root. A data root carrying a version would therefore be abandoned
        // by every update — the user's data left in the old folder while the new version
        // starts empty.
        var manager = new VersionManagerModule(
            new FakeInstalledPackageStore(),
            new FakeDeclaredRequirementSource(), new FakeUserPathRegistry());

        var root = manager.DataRoot(Path.Combine("base", "data"), Id("sample"));

        Assert.Equal(Path.Combine("base", "data", "sample"), root);
        Assert.DoesNotContain("1.0.0", root, StringComparison.Ordinal);

        // And two Packages cannot share one, for the same reason two versions cannot share
        // an install root.
        Assert.NotEqual(root, manager.DataRoot(Path.Combine("base", "data"), Id("other")));
    }

    private static InstallationRecord Record(string packageId, string version) => new()
    {
        PackageId = Id(packageId),
        Version = version,
        InstallRoot = Path.Combine("packages", packageId, version),
        DeclarationRevision = "1",
        InstalledAt = DateTimeOffset.UnixEpoch,
        CreatedPaths = [],
    };
}
