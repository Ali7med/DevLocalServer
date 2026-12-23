using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.PackageManager;
using DevServer.Core.Modules.PackageManager.Workflow;
using DevServer.Core.Modules.VersionManager.Workflow;
using DevServer.Packages.Declarations;
using DevServer.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DevServer.Tests.Modules;

/// <summary>
/// Verifies the update slice and CR-25 — what happens to the user's settings when the
/// version changes underneath them.
/// </summary>
public sealed class UpdateTests
{
    private static PackageId Id(string value)
    {
        Assert.True(PackageId.TryCreate(value, out var id));
        return id.Value;
    }

    private static readonly string PackagesRoot =
        Path.Combine(Path.GetTempPath(), "devserver-packages");

    private static InstallationRecord Current(string version = "1.0.0") => new()
    {
        PackageId = Id("sample"),
        Version = version,
        InstallRoot = Path.Combine(PackagesRoot, "sample", version),
        DeclarationRevision = "1",
        InstalledAt = DateTimeOffset.UnixEpoch,
        CreatedPaths = [],
    };

    private static InstallRequest Target(
        string version = "2.0.0",
        params (string Key, string Value)[] defaults) => new()
    {
        PackageId = Id("sample"),
        Version = version,
        PackagesRoot = PackagesRoot,
        Location = "https://vendor.example/sample-" + version + ".zip",
        IntegrityReference = "sample/" + version,
        // The target of an update is an install request, so it carries a plan for the same
        // reason: the artifact its steps act on is retrieved after approval (§12.5).
        Plan = new StepPlan
        {
            PackageId = Id("sample"),
            Operation = "update",
            DeclarationRevision = "2",
            Steps = [new PlannedStep { Kind = "extractArchive", Label = "1:extractArchive" }],
        },
        DeclarationRevision = "2",
        ConfigurationDefaults = defaults.Length > 0
            ? defaults.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal)
            : new Dictionary<string, string> { ["port"] = "3306" },
    };

    private static IPackageOperations Build(
        FakePackageConfigurationStore configuration,
        FakeInstalledPackageStore? store = null,
        FakeApprovalService? approval = null,
        FakeRestorePointService? points = null,
        FakeOperationHistory? history = null,
        FakeStepPlanResolver? resolver = null) =>
        new PackageManagerModule(
            new FakeStepExecutor(),
            approval ?? FakeApprovalService.Approving(),
            new FakeEnvironmentProbe(),
            points ?? new FakeRestorePointService(),
            history ?? new FakeOperationHistory(),
            new FakeInstallationRemover(),
            new FakeInstallationVerifier(),
            new FakeRepositoryOperations(),
            resolver ?? new FakeStepPlanResolver(),
            configuration,
            store ??= new FakeInstalledPackageStore().With("sample", "1.0.0"),
            new VersionManagerModule(store, new FakeDeclaredRequirementSource(), new FakeUserPathRegistry()),
            new FakeUserPathRegistry(),
            new FakeDeclaredServiceSource(),
            new FakeDeclaredDependencySource(),
            new FakeServiceRegistry(),
            new TestClock(),
            NullLogger<PackageManagerModule>.Instance);

    private static FakePackageConfigurationStore ConfiguredWith(
        params (string Key, string Value)[] values)
    {
        var store = new FakePackageConfigurationStore();
        var record = Current();

        store.With(
            new PackageConfiguration
            {
                PackageId = record.PackageId,
                Version = record.Version,
                Values = values.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal),
                DeclarationRevision = "1",
            },
            record.InstallRoot);

        return store;
    }

    [Fact]
    public async Task An_update_names_the_installation_it_replaces_so_its_settings_can_be_carried_on()
    {
        var resolver = new FakeStepPlanResolver();

        await Build(ConfiguredWith(("port", "8080")), resolver: resolver).UpdateAsync(new UpdateRequest
        {
            Current = Current(),
            Target = Target(),
        });

        Assert.Equal(Current().InstallRoot, Assert.Single(resolver.Requests).PreviousRoot);
    }

    // ---- CR-25: the three cases ----

    [Fact]
    public async Task A_value_the_user_changed_survives_the_update()
    {
        // The case the whole decision exists for. The user set 8080 because 3306 was taken;
        // an update that quietly restores the default produces a service that will not
        // start, from a change they did not make and cannot see.
        var configuration = ConfiguredWith(("port", "8080"));

        var report = await Build(configuration).UpdateAsync(new UpdateRequest
        {
            Current = Current(),
            Target = Target(defaults: [("port", "3306")]),
        });

        Assert.True(report.Result.IsSuccess);
        Assert.Equal(["port"], report.CarriedForward);
        Assert.Equal("8080", configuration.Writes[^1].Values["port"]);
    }

    [Fact]
    public async Task A_value_the_new_version_no_longer_declares_is_dropped_and_named()
    {
        // Not carried, because renderTemplate substitutes only what a declaration declares:
        // an orphan value would sit in the file doing nothing while the setting appeared to
        // be preserved. Visibly gone gets re-entered; silently inert gets debugged.
        var configuration = ConfiguredWith(("port", "8080"), ("legacyMode", "on"));

        var report = await Build(configuration).UpdateAsync(new UpdateRequest
        {
            Current = Current(),
            Target = Target(defaults: [("port", "3306")]),
        });

        Assert.Equal(["legacyMode"], report.Dropped);
        Assert.DoesNotContain("legacyMode", configuration.Writes[^1].Values.Keys);
    }

    [Fact]
    public async Task A_value_that_is_new_in_the_new_version_takes_its_declared_default()
    {
        var configuration = ConfiguredWith(("port", "8080"));

        var report = await Build(configuration).UpdateAsync(new UpdateRequest
        {
            Current = Current(),
            Target = Target(defaults: [("port", "3306"), ("threads", "4")]),
        });

        Assert.Equal("4", configuration.Writes[^1].Values["threads"]);
        Assert.DoesNotContain("threads", report.CarriedForward);
        Assert.Empty(report.Dropped);
    }

    [Fact]
    public async Task Both_lists_are_named_in_the_approval_before_anything_is_written()
    {
        // A configuration decision the user is not shown is a configuration decision they
        // debug later without knowing it was made. Refusing proves the naming happened
        // before the write, not after.
        var configuration = ConfiguredWith(("port", "8080"), ("legacyMode", "on"));

        var report = await Build(configuration, approval: FakeApprovalService.Refusing())
            .UpdateAsync(new UpdateRequest
            {
                Current = Current(),
                Target = Target(defaults: [("port", "3306")]),
            });

        Assert.True(report.Result.IsCancelled);
        Assert.Equal(["port"], report.CarriedForward);
        Assert.Equal(["legacyMode"], report.Dropped);
        Assert.Empty(configuration.Writes);
    }

    // ---- the shape of an update ----

    [Fact]
    public async Task The_previous_version_is_still_installed_afterwards()
    {
        // What actually protects an update: not a copy of the old state, the old state.
        // `03` requires versions to coexist and `17` §4.4 installs into a new root.
        var store = new FakeInstalledPackageStore().With("sample", "1.0.0");

        var report = await Build(ConfiguredWith(("port", "8080")), store).UpdateAsync(new UpdateRequest
        {
            Current = Current(),
            Target = Target(),
        });

        Assert.True(report.Result.IsSuccess);
        Assert.Equal("1.0.0", report.PreviousVersionRetained);

        var installed = await new VersionManagerModule(store, new FakeDeclaredRequirementSource(), new FakeUserPathRegistry()).InstalledAsync(Id("sample"));
        Assert.Equal(["2.0.0", "1.0.0"], installed.Select(record => record.Version));
    }

    [Fact]
    public async Task The_previous_versions_configuration_is_left_alone()
    {
        // The carry is a copy, never a move. If a carried value turns out to be wrong for
        // the new version, the old installation is still there with its own settings.
        var configuration = ConfiguredWith(("port", "8080"));

        await Build(configuration).UpdateAsync(new UpdateRequest
        {
            Current = Current(),
            Target = Target(),
        });

        var old = await configuration.ReadAsync(Id("sample"), "1.0.0", Current().InstallRoot);

        Assert.True(old.IsSuccess);
        Assert.Equal("8080", old.Value!.Values["port"]);
    }

    [Fact]
    public async Task An_update_captures_no_restore_point()
    {
        // CR-23 as corrected. An update modifies nothing prior, so a point would protect the
        // previous installation — which the update never touches — while leaving the root it
        // actually created covered by nothing. Ceremony that looks like safety is worse than
        // none, because it stops anyone asking.
        var points = new FakeRestorePointService();

        await Build(ConfiguredWith(("port", "8080")), points: points).UpdateAsync(new UpdateRequest
        {
            Current = Current(),
            Target = Target(),
        });

        Assert.Empty(points.CaptureRequests);
    }

    [Fact]
    public async Task An_unreadable_previous_configuration_does_not_block_the_update()
    {
        // A damaged installation is `07`'s business, and refusing would trap the user for
        // whom updating may be the fix. What is lost is only the carry — reported, rather
        // than passed off as "there was nothing to carry". The two look identical and mean
        // opposite things.
        var configuration = new FakePackageConfigurationStore { FailReads = true };

        var report = await Build(configuration).UpdateAsync(new UpdateRequest
        {
            Current = Current(),
            Target = Target(defaults: [("port", "3306")]),
        });

        Assert.True(report.Result.IsSuccess);
        Assert.True(report.PreviousConfigurationUnreadable);
        Assert.Empty(report.CarriedForward);
        Assert.Equal("3306", configuration.Writes[^1].Values["port"]);
    }

    [Fact]
    public async Task The_attempt_is_recorded_as_an_update_not_an_install()
    {
        // It reuses the installation path deliberately — two code paths that must stay
        // identical are two that will not — so the history row is where the difference has
        // to show, and a user reading it must not see an update reported as an install.
        var history = new FakeOperationHistory();

        await Build(ConfiguredWith(("port", "8080")), history: history).UpdateAsync(new UpdateRequest
        {
            Current = Current(),
            Target = Target(),
        });

        Assert.Single(history.Entries);
        Assert.Equal("update", history.Entries[0].Operation);
        Assert.Equal("2.0.0", history.Entries[0].Version);
    }

    [Fact]
    public async Task Updating_to_a_version_that_is_already_installed_is_refused()
    {
        // Inherited from the installation path, and correct here too: the target root
        // already exists, and an update captures no restore point to put it back with.
        var store = new FakeInstalledPackageStore().With("sample", "1.0.0").With("sample", "2.0.0");

        var report = await Build(ConfiguredWith(("port", "8080")), store).UpdateAsync(new UpdateRequest
        {
            Current = Current(),
            Target = Target(),
        });

        Assert.False(report.Result.IsSuccess);
    }

    [Fact]
    public async Task The_carried_value_reaches_the_service_the_new_version_registers()
    {
        // CR-25's promise is that the user's setting *survives*, and surviving into a
        // stored dictionary is not the same as being in force. For every shipped Package
        // that declares a service, the configured value reaches the tool through the
        // service definition and through nothing else — php.ini carries no port at all —
        // so a carry that stopped at the configuration store would leave the developer's
        // updated runtime listening on the declared default while every screen reported
        // their own number back to them.
        //
        // Driven live on 2026-08-02 (php 8.2.33 -> 8.3.33, port 9123) and pinned here,
        // offline, over the real projection and the shipped declaration.
        var catalog = ShippedCatalog();
        var provider = new PackageCatalogProvider();
        provider.Set(catalog);

        var php = Id("php");
        var declaration = catalog.Find(php).Value!;

        var older = declaration.Versions[^1].Version;
        var newer = declaration.Versions[0].Version;

        var record = new InstallationRecord
        {
            PackageId = php,
            Version = older,
            InstallRoot = Path.Combine(PackagesRoot, "php", older),
            DeclarationRevision = declaration.Revision,
            InstalledAt = DateTimeOffset.UnixEpoch,
            CreatedPaths = [],
        };

        var configuration = new FakePackageConfigurationStore();

        configuration.With(
            new PackageConfiguration
            {
                PackageId = php,
                Version = older,

                // The number the developer chose because the declared one was taken.
                Values = new Dictionary<string, string>(StringComparer.Ordinal) { ["port"] = "9123" },
                DeclarationRevision = declaration.Revision,
            },
            record.InstallRoot);

        var registry = new FakeServiceRegistry();
        var store = new FakeInstalledPackageStore().With("php", older);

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

            // The real projection, so what is asserted is what a declaration actually says.
            new DeclaredServiceSource(provider, TestAppPaths.At(@"C:\DevServer")),
            new FakeDeclaredDependencySource(),
            registry,
            new TestClock(),
            NullLogger<PackageManagerModule>.Instance);

        var report = await packages.UpdateAsync(new UpdateRequest
        {
            Current = record,
            Target = new InstallRequest
            {
                PackageId = php,
                Version = newer,
                PackagesRoot = PackagesRoot,
                Location = declaration.Versions[0].Source,
                IntegrityReference = declaration.Versions[0].Reference,
                Plan = new StepPlan
                {
                    PackageId = php,
                    Operation = "update",
                    DeclarationRevision = declaration.Revision,
                    Steps = [new PlannedStep { Kind = "extractArchive", Label = "1:extractArchive" }],
                },
                DeclarationRevision = declaration.Revision,

                // The declared defaults, exactly as the planner composes them for a caller
                // who supplied nothing. The user's 9123 has to displace the 9000 in here.
                ConfigurationDefaults = declaration.Defaults,
            },
        });

        Assert.True(report.Result.IsSuccess);
        Assert.Contains("port", report.CarriedForward);

        var registration = Assert.Single(registry.Registrations);

        Assert.Equal(ServiceName.Derive(php, newer), registration.Name);
        Assert.Contains(registration.Arguments, argument => argument.Contains("9123", StringComparison.Ordinal));
        Assert.DoesNotContain(
            registration.Arguments,
            argument => argument.Contains(declaration.Defaults["port"], StringComparison.Ordinal));
    }

    /// <summary>The declarations as they are copied beside the executable.</summary>
    private static PackageCatalog ShippedCatalog()
    {
        var directory = Path.Combine(AppContext.BaseDirectory, "Content", "Declarations");

        Assert.True(Directory.Exists(directory), $"Shipped declarations are not at {directory}");

        return PackageCatalog.Load(Directory.EnumerateFiles(directory, "*.json")
            .ToDictionary(file => Path.GetFileName(file), File.ReadAllText, StringComparer.Ordinal));
    }
}
