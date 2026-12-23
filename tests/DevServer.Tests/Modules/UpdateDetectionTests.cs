using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.PackageManager;
using DevServer.Core.Modules.PackageManager.Workflow;
using DevServer.Core.Modules.RepositoryManager;
using DevServer.Core.Modules.RepositoryManager.Workflow;
using DevServer.Core.Modules.VersionManager.Workflow;
using DevServer.Core.Results;
using DevServer.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DevServer.Tests.Modules;

/// <summary>
/// Verifies the first two verbs of the update slice (T-405, slice 4.5): <b>detect</b> that
/// a newer version exists, and <b>select</b> the one an update would take.
/// </summary>
/// <remarks>
/// <para>
/// <b>The real version listing stands behind every test here.</b> The Package Manager is
/// built over an actual <see cref="RepositoryManagerModule"/> rather than a double that
/// answers with prepared candidates. Detection's whole job is to agree with what the
/// Repository System will actually supply, and a detector proved only against a stand-in
/// agrees with the stand-in — the disagreement then surfaces as an update the user accepts
/// and the retrieval path refuses.
/// </para>
/// <para>
/// <b>The trust chain is a selection rule, not a later step.</b> A version whose artifact
/// has no published digest is reported among the candidates and never selected (§12.5,
/// §12.6). Nothing here weakens that to produce a demonstrable update: the shipped index
/// carries placeholders today and retrieval refuses them, and a test that passed by
/// skipping verification would be testing an application nobody is going to ship.
/// </para>
/// </remarks>
public sealed class UpdateDetectionTests
{
    private static PackageId Id(string value)
    {
        Assert.True(PackageId.TryCreate(value, out var id));
        return id.Value;
    }

    /// <summary>
    /// The Package Manager over the real Repository Manager, a real Version Manager, and
    /// doubles only where the machine would otherwise be touched.
    /// </summary>
    /// <remarks>
    /// One construction site for the whole suite, so a change to any collaborator is a
    /// change to one method rather than to a dozen tests.
    /// </remarks>
    private static IPackageOperations Build(
        string[] declared,
        string[] installed,
        IIntegrityIndex? integrity = null,
        FakeArtifactCache? cache = null,
        IReadOnlyList<RepositoryDefinition>? repositories = null,
        string installedId = "sample",
        int? updateLine = null)
    {
        var store = new FakeInstalledPackageStore();

        foreach (var version in installed)
        {
            // Named separately from the catalog entry so a test can describe the case where
            // something is installed that the shipped catalog knows nothing about. They are
            // the same identifier everywhere else, and the default says so.
            store.With(installedId, version);
        }

        var repository = new RepositoryManagerModule(
            new FakePackageIndexSource
            {
                Packages =
                [
                    FakePackageIndexSource.Summary("sample", PackageType.DatabaseServer, declared) with { UpdateLine = updateLine },
                ],
            },
            new FakeRepositoryDefinitionStore { Definitions = repositories ?? Shipped() },
            cache ?? new FakeArtifactCache(),
            integrity ?? StubIntegrityIndex.WithEveryDigestPublished(),
            new FakeArtifactSource(),
            NullLogger<RepositoryManagerModule>.Instance);

        return new PackageManagerModule(
            new FakeStepExecutor(),
            FakeApprovalService.Approving(),
            new FakeEnvironmentProbe(),
            new FakeRestorePointService(),
            new FakeOperationHistory(),
            new FakeInstallationRemover(),
            new FakeInstallationVerifier(),
            repository,
            new FakeStepPlanResolver(),
            new FakePackageConfigurationStore(),
            store,
            new VersionManagerModule(store, new FakeDeclaredRequirementSource(), new FakeUserPathRegistry()),
            new FakeUserPathRegistry(),
            new FakeDeclaredServiceSource(),
            new FakeDeclaredDependencySource(),
            new FakeServiceRegistry(),
            new TestClock(),
            NullLogger<PackageManagerModule>.Instance);
    }

    /// <summary>The two repositories a machine with no definitions file has.</summary>
    private static IReadOnlyList<RepositoryDefinition> Shipped(
        bool cacheEnabled = true,
        bool officialEnabled = true) =>
    [
        new RepositoryDefinition
        {
            Id = "local-cache",
            Kind = RepositoryKind.LocalCache,
            Enabled = cacheEnabled,
            Directory = Path.Combine(Path.GetTempPath(), "DevServer.Tests", "cache"),
        },
        new RepositoryDefinition
        {
            Id = "official",
            Kind = RepositoryKind.Official,
            Enabled = officialEnabled,
        },
    ];

    /// <summary>
    /// The integrity reference <see cref="FakePackageIndexSource.Summary"/> composes.
    /// </summary>
    /// <remarks>
    /// Derived from the double's own rule rather than written out, so a test names the
    /// version it means and cannot silently publish a digest for a version that is not in
    /// the catalog.
    /// </remarks>
    private static string Reference(string version) => $"sample/{version}";

    // ---- detect ----

    [Fact]
    public async Task An_update_stays_in_a_release_line_whose_data_the_next_one_cannot_read()
    {
        var staying = await Build(declared: ["19.0", "18.7", "18.6"], installed: ["18.6"], updateLine: 1)
            .AvailableUpdateAsync(Id("sample"));
        var newest = await Build(declared: ["19.0", "18.7"], installed: ["18.7"], updateLine: 1)
            .AvailableUpdateAsync(Id("sample"));

        Assert.Equal("18.7", staying.SelectedVersion);
        Assert.Equal(UpdateAvailabilityReason.AlreadyNewest, newest.Reason);

        // It is named, so that it can be installed beside this one.
        Assert.Equal(("19.0", "19.0"), (staying.NextLineVersion, newest.NextLineVersion));
    }

    [Fact]
    public async Task Each_release_line_that_is_installed_hears_of_its_own_update()
    {
        string[] declared = ["8.6.1", "8.5.14", "8.4.29"];

        var both = await Build(declared: declared, installed: ["8.6.1", "8.5.9"], updateLine: 2).AvailableUpdateAsync(Id("sample"));
        Assert.Equal(("8.5.9", "8.5.14", null), (both.InstalledVersion, both.SelectedVersion, both.NextLineVersion));

        // The newest line first, when several have one.
        var older = await Build(declared: declared, installed: ["8.5.9", "8.4.24"], updateLine: 2).AvailableUpdateAsync(Id("sample"));
        Assert.Equal(("8.5.9", "8.5.14", "8.6.1"), (older.InstalledVersion, older.SelectedVersion, older.NextLineVersion));

        var none = await Build(declared: declared, installed: ["8.6.1", "8.5.14"], updateLine: 2).AvailableUpdateAsync(Id("sample"));
        Assert.Equal(("8.6.1", UpdateAvailabilityReason.AlreadyNewest, null), (none.InstalledVersion, none.Reason, none.NextLineVersion));
    }

    [Fact]
    public async Task Where_an_update_may_go_anywhere_no_line_is_named()
    {
        var answer = await Build(declared: ["8.6.1", "8.5.14"], installed: ["8.5.9"]).AvailableUpdateAsync(Id("sample"));

        Assert.Equal(("8.6.1", null), (answer.SelectedVersion, answer.NextLineVersion));
    }

    [Fact]
    public async Task An_update_is_available_when_a_newer_version_is_declared_and_can_be_verified()
    {
        var availability = await Build(declared: ["2.0.0", "1.0.0"], installed: ["1.0.0"])
            .AvailableUpdateAsync(Id("sample"));

        Assert.True(availability.IsUpdateAvailable);
        Assert.Equal(UpdateAvailabilityReason.UpdateAvailable, availability.Reason);
        Assert.Equal("1.0.0", availability.InstalledVersion);
        Assert.Equal("2.0.0", availability.SelectedVersion);
    }

    [Fact]
    public async Task No_update_is_available_when_the_newest_declared_version_is_already_installed()
    {
        var availability = await Build(declared: ["2.0.0", "1.0.0"], installed: ["2.0.0", "1.0.0"])
            .AvailableUpdateAsync(Id("sample"));

        Assert.False(availability.IsUpdateAvailable);
        Assert.Equal(UpdateAvailabilityReason.AlreadyNewest, availability.Reason);
        Assert.Null(availability.SelectedVersion);
        Assert.Empty(availability.Newer);
    }

    [Fact]
    public async Task The_version_already_installed_is_not_offered_as_an_update_to_itself()
    {
        // Strictly newer, because the installation path refuses a version that is already
        // present: offering it would walk the user into a refusal this application invited.
        var availability = await Build(declared: ["1.0.0"], installed: ["1.0.0"])
            .AvailableUpdateAsync(Id("sample"));

        Assert.Equal(UpdateAvailabilityReason.AlreadyNewest, availability.Reason);
    }

    [Fact]
    public async Task Versions_are_compared_numerically_rather_than_as_text()
    {
        // "8.3.9" sorts after "8.3.14" as text. A detector that compared strings would
        // report the user as up to date on 8.3.9 while 8.3.14 sat in the catalog — or worse,
        // offer them 8.3.9 from 8.3.14 and call it an update.
        var availability = await Build(declared: ["8.3.14", "8.3.9"], installed: ["8.3.9"])
            .AvailableUpdateAsync(Id("sample"));

        Assert.Equal("8.3.14", availability.SelectedVersion);
    }

    [Fact]
    public async Task A_package_that_is_not_installed_reports_that_rather_than_offering_every_version()
    {
        // An answer, not a failure, and not an invitation to install. Reporting every
        // declared version as "newer" would turn a question about updating into a different
        // operation, with a different approval.
        var availability = await Build(declared: ["2.0.0", "1.0.0"], installed: [])
            .AvailableUpdateAsync(Id("sample"));

        Assert.Equal(UpdateAvailabilityReason.NotInstalled, availability.Reason);
        Assert.False(availability.IsUpdateAvailable);
        Assert.Null(availability.InstalledVersion);
        Assert.Empty(availability.Newer);
    }

    [Fact]
    public async Task A_package_the_catalog_does_not_hold_is_not_reported_as_up_to_date()
    {
        // "Nothing newer exists" and "nothing could be established" are opposite claims, and
        // the first one told wrongly stops the user looking (§12.1).
        var availability = await Build(declared: ["1.0.0"], installed: ["1.0.0"], installedId: "other")
            .AvailableUpdateAsync(Id("other"));

        Assert.Equal(UpdateAvailabilityReason.VersionsUnavailable, availability.Reason);
        Assert.Contains(availability.Problems, problem => problem.Code == ProblemCodes.PackageNotInCatalog);
    }

    // ---- select ----

    [Fact]
    public async Task The_newest_obtainable_version_is_the_one_selected()
    {
        // Declared out of order deliberately: the selection must come from the listing's
        // ordering rather than from the order the catalog happened to hold.
        var availability = await Build(declared: ["2.0.0", "3.0.0", "1.0.0"], installed: ["1.0.0"])
            .AvailableUpdateAsync(Id("sample"));

        Assert.Equal("3.0.0", availability.SelectedVersion);
        Assert.Equal(["3.0.0", "2.0.0"], availability.Newer.Select(version => version.Version));
    }

    [Fact]
    public async Task A_version_with_no_published_integrity_is_not_selected()
    {
        // The trust chain is not optional (§12.5 rule 2, §12.6). 3.0.0 has no published
        // digest, so retrieval would refuse it — selecting it would move that refusal from
        // before the user's choice to after it, and an update that verifies nothing is worse
        // than no update because the user stops looking.
        var availability = await Build(
            declared: ["3.0.0", "2.0.0", "1.0.0"],
            installed: ["1.0.0"],
            integrity: StubIntegrityIndex.Publishing(Reference("2.0.0"), Reference("1.0.0")))
            .AvailableUpdateAsync(Id("sample"));

        Assert.Equal("2.0.0", availability.SelectedVersion);

        // Reported rather than hidden: a user reading the vendor's notes for 3.0.0 and being
        // offered 2.0.0 deserves the reason on the screen.
        Assert.Equal(
            VersionAvailability.NoPublishedIntegrity,
            availability.Newer.Single(version => version.Version == "3.0.0").Availability);
    }

    [Fact]
    public async Task Newer_versions_that_none_of_them_can_be_verified_is_reported_and_not_called_up_to_date()
    {
        // Today's state for every shipped Package: the integrity index carries placeholders,
        // and retrieval refuses them. Reported as its own answer, because "you are up to
        // date" is false and "an update is available" is a promise this application cannot
        // keep.
        var availability = await Build(
            declared: ["2.0.0", "1.0.0"],
            installed: ["1.0.0"],
            integrity: StubIntegrityIndex.WithNoDigestPublished())
            .AvailableUpdateAsync(Id("sample"));

        Assert.Equal(UpdateAvailabilityReason.NewerVersionNotObtainable, availability.Reason);
        Assert.False(availability.IsUpdateAvailable);
        Assert.Null(availability.SelectedVersion);
        Assert.Equal(["2.0.0"], availability.Newer.Select(version => version.Version));
    }

    [Fact]
    public async Task A_version_only_the_cache_holds_is_selectable_with_the_official_repository_switched_off()
    {
        // What offline means for an update. A developer on a train, with the official
        // repository switched off, can still move to a version already on the machine — and
        // it is no weaker a guarantee, because a cache hit verifies against the same shipped
        // index as a fresh download (§12.6).
        var cache = new FakeArtifactCache();
        cache.MarkPresent(Id("sample"), "2.0.0");

        var availability = await Build(
            declared: ["2.0.0", "1.0.0"],
            installed: ["1.0.0"],
            cache: cache,
            repositories: Shipped(officialEnabled: false))
            .AvailableUpdateAsync(Id("sample"));

        Assert.Equal("2.0.0", availability.SelectedVersion);
        Assert.Equal(VersionAvailability.Cached, availability.Newer[0].Availability);
    }

    [Fact]
    public async Task With_every_repository_switched_off_a_newer_version_is_reported_and_not_selected()
    {
        // Nothing can supply it, so nothing is selected — and the candidate is still listed
        // with the reason, because the fix is one setting away and a user told "no update"
        // would never find it.
        var availability = await Build(
            declared: ["2.0.0", "1.0.0"],
            installed: ["1.0.0"],
            repositories: Shipped(cacheEnabled: false, officialEnabled: false))
            .AvailableUpdateAsync(Id("sample"));

        Assert.Equal(UpdateAvailabilityReason.NewerVersionNotObtainable, availability.Reason);
        Assert.Equal(
            VersionAvailability.NoEnabledRepository,
            availability.Newer.Single().Availability);
    }

    // ---- detection over the failure isolation of slice 4.4 ----

    [Fact]
    public async Task An_unavailable_repository_does_not_make_detection_claim_the_user_is_up_to_date()
    {
        // The two halves of this wave meeting: a cache that has gone away is a reported
        // condition (`06`), so the official repository still answers, the update is still
        // detected, and the repository that failed is named on the answer rather than
        // silently costing the user a version.
        var availability = await Build(
            declared: ["2.0.0", "1.0.0"],
            installed: ["1.0.0"],
            cache: new FakeArtifactCache { Unavailable = new IOException("The network path was not found.") })
            .AvailableUpdateAsync(Id("sample"));

        Assert.Equal(UpdateAvailabilityReason.UpdateAvailable, availability.Reason);
        Assert.Equal("2.0.0", availability.SelectedVersion);

        Assert.Contains(
            availability.Problems,
            problem => problem.Code == ProblemCodes.RepositoryUnavailable && problem.Component == "local-cache");
    }

    // ---- what detection hands the update ----

    [Fact]
    public async Task The_selected_version_is_the_one_an_update_then_installs()
    {
        // Detection and update are separate calls on purpose — one changes nothing and needs
        // no approval, the other changes the machine and needs one — so the thing that must
        // hold between them is that the version selected is the version installed. If it
        // were not, the user would approve one change and receive another.
        var configuration = new FakePackageConfigurationStore();
        var store = new FakeInstalledPackageStore().With("sample", "1.0.0");

        var repository = new RepositoryManagerModule(
            new FakePackageIndexSource
            {
                Packages = [FakePackageIndexSource.Summary("sample", PackageType.DatabaseServer, "2.0.0", "1.0.0")],
            },
            new FakeRepositoryDefinitionStore { Definitions = Shipped() },
            new FakeArtifactCache(),
            StubIntegrityIndex.WithEveryDigestPublished(),
            new FakeArtifactSource(),
            NullLogger<RepositoryManagerModule>.Instance);

        var packages = new PackageManagerModule(
            new FakeStepExecutor(),
            FakeApprovalService.Approving(),
            new FakeEnvironmentProbe(),
            new FakeRestorePointService(),
            new FakeOperationHistory(),
            new FakeInstallationRemover(),
            new FakeInstallationVerifier(),
            new FakeRepositoryOperations(),
            new FakeStepPlanResolver(),
            configuration,
            store,
            new VersionManagerModule(store, new FakeDeclaredRequirementSource(), new FakeUserPathRegistry()),
            new FakeUserPathRegistry(),
            new FakeDeclaredServiceSource(),
            new FakeDeclaredDependencySource(),
            new FakeServiceRegistry(),
            new TestClock(),
            NullLogger<PackageManagerModule>.Instance);

        var detected = await new PackageManagerModule(
            new FakeStepExecutor(),
            FakeApprovalService.Approving(),
            new FakeEnvironmentProbe(),
            new FakeRestorePointService(),
            new FakeOperationHistory(),
            new FakeInstallationRemover(),
            new FakeInstallationVerifier(),
            repository,
            new FakeStepPlanResolver(),
            configuration,
            store,
            new VersionManagerModule(store, new FakeDeclaredRequirementSource(), new FakeUserPathRegistry()),
            new FakeUserPathRegistry(),
            new FakeDeclaredServiceSource(),
            new FakeDeclaredDependencySource(),
            new FakeServiceRegistry(),
            new TestClock(),
            NullLogger<PackageManagerModule>.Instance).AvailableUpdateAsync(Id("sample"));

        Assert.Equal("2.0.0", detected.SelectedVersion);

        var report = await packages.UpdateAsync(new UpdateRequest
        {
            Current = new InstallationRecord
            {
                PackageId = Id("sample"),
                Version = detected.InstalledVersion!,
                InstallRoot = Path.Combine(Path.GetTempPath(), "devserver-packages", "sample", "1.0.0"),
                DeclarationRevision = "1",
                InstalledAt = DateTimeOffset.UnixEpoch,
                CreatedPaths = [],
            },
            Target = new InstallRequest
            {
                PackageId = Id("sample"),
                Version = detected.SelectedVersion!,
                PackagesRoot = Path.Combine(Path.GetTempPath(), "devserver-packages"),
                Location = $"https://dist.example.test/sample-{detected.SelectedVersion}.zip",
                IntegrityReference = Reference(detected.SelectedVersion!),
                // A plan rather than resolved steps: the artifact these act on is retrieved
                // inside the operation, after the user approves (§12.5), so no caller is in
                // a position to have resolved them.
                Plan = new StepPlan
                {
                    PackageId = Id("sample"),
                    Operation = "update",
                    DeclarationRevision = "2",
                    Steps =
                    [
                        new PlannedStep { Kind = "extractArchive", Label = "1:extractArchive" },
                    ],
                },
                DeclarationRevision = "2",
                ConfigurationDefaults = new Dictionary<string, string> { ["port"] = "3306" },
            },
        });

        Assert.True(report.Result.IsSuccess);
        Assert.Equal("2.0.0", report.ToVersion);

        // CR-25's other half, unchanged by detection: the previous version stays installed.
        Assert.Equal("1.0.0", report.PreviousVersionRetained);
    }
}
