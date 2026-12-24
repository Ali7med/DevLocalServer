using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.PackageManager;
using DevServer.Core.Modules.PackageManager.Workflow;
using DevServer.Core.Modules.VersionManager.Workflow;
using DevServer.Core.Results;
using DevServer.Infrastructure.Packages.Steps;
using DevServer.Packages.Declarations;
using DevServer.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DevServer.Tests.Modules;

/// <summary>
/// The three consequences CR-3 named, each built rather than assumed: a removal deregisters,
/// a failed registration is undone inside the operation, and neither happens for a Package
/// that has no service.
/// </summary>
/// <remarks>
/// <para>
/// These run against the Package Manager's published contract rather than against the
/// registrar, because the question is not whether a helper class works — it is whether the
/// <em>operations</em> do these things. A registrar tested in isolation would go on passing
/// while a workflow forgot to call it, which is precisely the shape of the defect CR-3(a)
/// describes: an operation that cleaned up its files and forgot the registration referring
/// to them.
/// </para>
/// <para>
/// The prompt itself is not exercised, and cannot be. What is exercised is every outcome the
/// prompt can produce — accepted, declined, failed, half-finished — because the contract
/// reports each of them as a distinct condition rather than as a boolean.
/// </para>
/// </remarks>
public sealed class ServiceRegistrationTests
{
    private static PackageId Id(string value = "sample")
    {
        Assert.True(PackageId.TryCreate(value, out var id));
        return id!.Value;
    }

    private static InstallationRecord Record() => new()
    {
        PackageId = Id(),
        Version = "1.0.0",
        InstallRoot = Path.Combine(Path.GetTempPath(), "sample", "1.0.0"),
        DeclarationRevision = "1",
        InstalledAt = DateTimeOffset.UnixEpoch,
        CreatedPaths = [],
    };

    private static ServiceName Name() => ServiceName.Derive(Id(), "1.0.0");

    private static IPackageOperations Build(
        FakeServiceRegistry registry,
        FakeDeclaredServiceSource declared,
        FakeInstalledPackageStore? store = null,
        FakeApprovalService? approval = null) =>
        new PackageManagerModule(
            new FakeStepExecutor(),
            approval ?? FakeApprovalService.Approving(),
            new FakeEnvironmentProbe(),
            new FakeRestorePointService(),
            new FakeOperationHistory(),
            new FakeInstallationRemover(),
            new FakeInstallationVerifier(),
            new FakeRepositoryOperations(),
            new FakeStepPlanResolver(),
            new FakePackageConfigurationStore(),
            store ??= new FakeInstalledPackageStore(),
            new VersionManagerModule(store, new FakeDeclaredRequirementSource(), new FakeUserPathRegistry()),
            new FakeUserPathRegistry(),
            declared,
            new FakeDeclaredDependencySource(),
            registry,
            new TestClock(),
            NullLogger<PackageManagerModule>.Instance);

    // ---- CR-3(a): removal must deregister ----

    [Fact]
    public async Task A_removal_takes_the_service_entry_off_before_it_deletes_the_files()
    {
        // The defect CR-3(a) names, and the reason it is worse than the abandoned PATH entry
        // this repository already shipped once: a service entry that survives its files is
        // retried by Windows at every boot.
        var registry = new FakeServiceRegistry();
        registry.Seed(Name(), ServiceRunState.Stopped);

        var report = await Build(registry, new FakeDeclaredServiceSource().Declaring(Id()))
            .RemoveAsync(new RemovalRequest { InstallationRecord = Record() });

        Assert.True(report.Result.IsSuccess);
        Assert.Equal([Name().Value], registry.Deregistrations);
    }

    [Fact]
    public async Task A_removal_hands_the_helper_the_install_root_so_deregistration_can_restore_write()
    {
        // CR-36. Registration tightens the install root so the interactive user can no longer
        // replace the binary a LocalSystem service runs; deregistration loosens it, and the
        // removal deregisters before it deletes. For the helper to loosen the right directory,
        // the workflow has to hand it the root — this is that hand-off, asserted where the
        // removal actually happens rather than trusted to have been wired.
        var registry = new FakeServiceRegistry();
        registry.Seed(Name(), ServiceRunState.Stopped);

        await Build(registry, new FakeDeclaredServiceSource().Declaring(Id()))
            .RemoveAsync(new RemovalRequest { InstallationRecord = Record() });

        Assert.Equal([Record().InstallRoot], registry.DeregistrationRoots);
    }

    [Fact]
    public async Task An_installation_carries_the_declared_environment_to_the_registration()
    {
        // CR-42, at the seam the Core owns: whatever the projection reports as a service's
        // environment is handed to the registration unchanged, so the elevated helper can
        // write it into the image path. Not interpreted here, only carried — the same
        // restraint the arguments get.
        var registry = new FakeServiceRegistry();

        var environment = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["PHP_FCGI_MAX_REQUESTS"] = "0",
        };

        await Build(registry, new FakeDeclaredServiceSource().Declaring(Id(), environment: environment))
            .InstallAsync(Install());

        var registration = Assert.Single(registry.Registrations);

        Assert.Equal("0", registration.Environment["PHP_FCGI_MAX_REQUESTS"]);
    }

    [Fact]
    public async Task A_removal_stops_a_running_service_before_deregistering_it()
    {
        // `17` §4.6 records that the format cannot express "stop this, then delete it" and
        // says the lifecycle belongs elsewhere. This is where it is answered: a running
        // service holds its own files open, so a removal that skipped the stop would delete
        // part of the root and fail on the rest.
        var registry = new FakeServiceRegistry();
        registry.Seed(Name(), ServiceRunState.Running);

        await Build(registry, new FakeDeclaredServiceSource().Declaring(Id()))
            .RemoveAsync(new RemovalRequest { InstallationRecord = Record() });

        Assert.Equal([Name().Value], registry.Stops);
        Assert.Equal([Name().Value], registry.Deregistrations);
    }

    [Fact]
    public async Task A_removal_that_cannot_deregister_deletes_nothing()
    {
        // Elevation declined, or the Service Control Manager refused. Deleting anyway would
        // *produce* the stranded entry rather than prevent it, so the operation is refused
        // and the machine is exactly as it was. The user can remove again and accept the
        // prompt; nothing is lost by asking twice.
        var registry = new FakeServiceRegistry
        {
            DeregistrationFailure = Problem.Warning(ProblemCodes.ElevationDeclined, Name().Value),
        };

        registry.Seed(Name(), ServiceRunState.Stopped);

        var remover = new FakeInstallationRemover();

        var report = await new PackageManagerModule(
            new FakeStepExecutor(),
            FakeApprovalService.Approving(),
            new FakeEnvironmentProbe(),
            new FakeRestorePointService(),
            new FakeOperationHistory(),
            remover,
            new FakeInstallationVerifier(),
            new FakeRepositoryOperations(),
            new FakeStepPlanResolver(),
            new FakePackageConfigurationStore(),
            new FakeInstalledPackageStore(),
            new VersionManagerModule(
                new FakeInstalledPackageStore(),
                new FakeDeclaredRequirementSource(),
                new FakeUserPathRegistry()),
            new FakeUserPathRegistry(),
            new FakeDeclaredServiceSource().Declaring(Id()),
            new FakeDeclaredDependencySource(),
            registry,
            new TestClock(),
            NullLogger<PackageManagerModule>.Instance)
            .RemoveAsync(new RemovalRequest { InstallationRecord = Record() });

        Assert.False(report.Result.IsSuccess);
        Assert.Empty(remover.Deleted);
    }

    [Fact]
    public async Task A_removal_of_a_package_with_no_service_asks_the_helper_for_nothing()
    {
        // Most of the shipped catalog. Driven by a query the machine answers without
        // privilege, so removing a command line tool raises no consent prompt at all — which
        // is what makes it safe to call this unconditionally instead of branching on which
        // Packages are servers (Rule 3).
        var registry = new FakeServiceRegistry();

        var report = await Build(registry, new FakeDeclaredServiceSource())
            .RemoveAsync(new RemovalRequest { InstallationRecord = Record() });

        Assert.True(report.Result.IsSuccess);
        Assert.Empty(registry.Deregistrations);
        Assert.Empty(registry.Stops);
    }

    [Fact]
    public async Task A_removal_deregisters_even_when_the_declaration_is_no_longer_shipped()
    {
        // The installation this most needs to work for. A Package whose declaration a later
        // application update dropped still has an entry on the machine, and a version of this
        // that read the declaration first would fail on exactly that case — leaving behind
        // the entry it exists to remove.
        var registry = new FakeServiceRegistry();
        registry.Seed(Name(), ServiceRunState.Stopped);

        await Build(registry, new FakeDeclaredServiceSource())
            .RemoveAsync(new RemovalRequest { InstallationRecord = Record() });

        Assert.Equal([Name().Value], registry.Deregistrations);
    }

    // ---- CR-40 consequence 4: removing the runtime removes the service it declared ----

    /// <summary>
    /// Every shipped Package that declares a controllable service, with a version.
    /// </summary>
    /// <remarks>
    /// Read from the files that ship rather than listed, so a Package that starts declaring
    /// a service is covered on the day it does. That is the point: CR-40 consequence 4 says
    /// this "is already required and this shape makes it automatic", and automatic is a
    /// claim about every declaration rather than about the one it was written for.
    /// </remarks>
    public static TheoryData<string, string> EveryShippedServiceDeclaration
    {
        get
        {
            var directory = Path.Combine(AppContext.BaseDirectory, "Content", "Declarations");

            Assert.True(Directory.Exists(directory), $"Shipped declarations were not copied to {directory}.");

            var catalog = PackageCatalog.Load(
                Directory.EnumerateFiles(directory, "*.json")
                    .ToDictionary(file => Path.GetFileName(file) ?? file, File.ReadAllText, StringComparer.Ordinal));

            var data = new TheoryData<string, string>();

            foreach (var declaration in catalog.Declarations)
            {
                if (declaration.Operations.Values
                    .SelectMany(steps => steps)
                    .OfType<DefineServiceStep>()
                    .Any())
                {
                    data.Add(declaration.Id.Value, declaration.Versions[0].Version);
                }
            }

            Assert.NotEmpty(data);

            return data;
        }
    }

    [Theory]
    [MemberData(nameof(EveryShippedServiceDeclaration))]
    public async Task Removing_a_shipped_package_that_declares_a_service_takes_its_entry_away(
        string packageId,
        string version)
    {
        // CR-3(a) already required this and CR-40 consequence 4 says the runtime's own
        // service inherits it. Written rather than assumed, because "it generalises" is the
        // sentence under which the abandoned PATH entry shipped: the deregistration is
        // driven by the derived name and the machine query, and this is the assertion that
        // the derivation and the query line up for the declarations that actually ship.
        var id = Id(packageId);
        var name = ServiceName.Derive(id, version);

        var registry = new FakeServiceRegistry();
        registry.Seed(name, ServiceRunState.Running);

        var record = new InstallationRecord
        {
            PackageId = id,
            Version = version,
            InstallRoot = Path.Combine(Path.GetTempPath(), packageId, version),
            DeclarationRevision = "1",
            InstalledAt = DateTimeOffset.UnixEpoch,
            CreatedPaths = [],
        };

        var report = await Build(registry, new FakeDeclaredServiceSource().Declaring(id))
            .RemoveAsync(new RemovalRequest { InstallationRecord = record });

        Assert.True(report.Result.IsSuccess);

        // Stopped first, because a running service holds its own files open — and then the
        // entry is gone, which is the half whose absence Windows retries at every boot.
        Assert.Equal([name.Value], registry.Stops);
        Assert.Equal([name.Value], registry.Deregistrations);
    }

    // ---- CR-3(b): a failed registration is undone inside the operation ----

    [Fact]
    public async Task An_installation_registers_the_service_the_package_declares()
    {
        var registry = new FakeServiceRegistry();

        var report = await Build(registry, new FakeDeclaredServiceSource().Declaring(Id()))
            .InstallAsync(Install());

        Assert.True(report.Result.IsSuccess);

        var registration = Assert.Single(registry.Registrations);
        Assert.Equal(Name().Value, registration.Name.Value);

        // The working directory is the versioned root this installation actually created, not
        // a path composed here. A Windows service inherits the system directory, so a tool
        // resolving a relative path out of its own configuration would resolve it there — a
        // failure that reads as a corrupt installation.
        Assert.Equal(report.InstalledRoot, registration.WorkingDirectory);
    }

    [Fact]
    public async Task An_installation_whose_registration_fails_is_still_an_installation()
    {
        // CR-13 revision 2 consequence 4: elevation stays refusable. The files are in place
        // and working; what the user does not have is a service they can control. Reporting a
        // failed installation would be false and would invite them to install it again.
        var registry = new FakeServiceRegistry
        {
            RegistrationFailure = Problem.Warning(ProblemCodes.ElevationDeclined, Name().Value),
        };

        var report = await Build(registry, new FakeDeclaredServiceSource().Declaring(Id()))
            .InstallAsync(Install());

        Assert.True(report.Result.IsSuccess);
        Assert.Contains(report.Result.Problems, problem => problem.Code == ProblemCodes.ElevationDeclined);
    }

    [Fact]
    public async Task A_registration_that_leaves_an_entry_behind_is_reported_as_stranded()
    {
        // The one outcome CR-3(b) rules out: a service the user did not get and cannot see.
        // The helper undoes what it created inside the elevated process; this checks that it
        // did, because an unverified rollback is exactly how that entry survives.
        var registry = new FakeServiceRegistry
        {
            RegistrationFailure = Problem.Error(ProblemCodes.ServiceRegistrationFailed, Name().Value),
            RegistrationStrandsEntry = true,
        };

        var report = await Build(registry, new FakeDeclaredServiceSource().Declaring(Id()))
            .InstallAsync(Install());

        Assert.Contains(
            report.Result.Problems,
            problem => problem.Code == ProblemCodes.ServiceRegistrationRolledBack);
    }

    [Fact]
    public async Task An_installation_of_a_package_with_no_service_registers_nothing()
    {
        var registry = new FakeServiceRegistry();

        await Build(registry, new FakeDeclaredServiceSource()).InstallAsync(Install());

        Assert.Empty(registry.Registrations);
    }

    [Fact]
    public async Task Registering_is_idempotent_so_an_existing_entry_raises_no_second_prompt()
    {
        // The name is derived from identity and version, so an entry already carrying it
        // describes this installation at this root. There is nothing to change — which is
        // what lets a repair re-declare a service (`17` §4.2) without a consent dialog.
        var registry = new FakeServiceRegistry();
        registry.Seed(Name(), ServiceRunState.Running);

        await Build(registry, new FakeDeclaredServiceSource().Declaring(Id())).InstallAsync(Install());

        Assert.Empty(registry.Registrations);
    }

    // ---- what the user is asked to approve ----

    [Fact]
    public async Task An_installation_that_will_register_a_service_says_so_before_it_asks()
    {
        // CR-13 revision 2 consequence 2: the Windows consent prompt is a second approval and
        // not a substitute for this one. The prompt names an executable and says nothing about
        // a Package, so an installation whose only warning was the prompt would have the user
        // consent to something described in the operating system's words.
        var approval = FakeApprovalService.Approving();
        var registry = new FakeServiceRegistry();

        await Build(registry, new FakeDeclaredServiceSource().Declaring(Id()), approval: approval)
            .InstallAsync(Install());

        var request = approval.LastRequest;
        Assert.NotNull(request);

        Assert.Contains(request.Effects, effect => effect.Kind == ApprovalEffectKind.RegisterService);
    }

    [Fact]
    public async Task An_installation_with_no_service_never_mentions_one()
    {
        // An approval that named a Windows service for every Package would train the user to
        // stop reading it, which costs more than the line is worth.
        var approval = FakeApprovalService.Approving();

        await Build(new FakeServiceRegistry(), new FakeDeclaredServiceSource(), approval: approval)
            .InstallAsync(Install());

        var request = approval.LastRequest;
        Assert.NotNull(request);

        Assert.DoesNotContain(request.Effects, effect => effect.Kind == ApprovalEffectKind.RegisterService);
    }

    [Fact]
    public async Task A_removal_names_the_deregistration_it_is_going_to_perform()
    {
        var approval = FakeApprovalService.Approving();
        var registry = new FakeServiceRegistry();
        registry.Seed(Name(), ServiceRunState.Stopped);

        await Build(registry, new FakeDeclaredServiceSource().Declaring(Id()), approval: approval)
            .RemoveAsync(new RemovalRequest { InstallationRecord = Record() });

        var request = approval.LastRequest;
        Assert.NotNull(request);

        Assert.Contains(request.Effects, effect => effect.Kind == ApprovalEffectKind.DeregisterService);
    }

    // ---- CR-36: a repair loosens its root before the file steps and re-tightens after ----

    [Fact]
    public async Task A_repair_of_a_service_bearing_package_loosens_its_root_then_re_registers()
    {
        // CR-36 repair completion. A repair re-runs extractArchive/renderTemplate as unelevated
        // writes into the installed root; if this installation's service is registered, that
        // root was tightened at registration and those writes would fail. So the repair
        // deregisters first — which loosens the root through the elevated helper and hands it
        // the install root to restore write — and re-registers as its terminal defineService,
        // which re-tightens. Mirroring removal. Remove the loosen from RepairWorkflow and the
        // deregistration assertions below go empty.
        var registry = new FakeServiceRegistry { LocksInstallRoot = true };
        registry.Seed(Name(), ServiceRunState.Stopped);

        var report = await Build(registry, new FakeDeclaredServiceSource().Declaring(Id()))
            .RepairAsync(new RepairRequest
            {
                InstallationRecord = Record(),
                Plan = RepairPlan(),
                Artifact = RepairArtifact(),
            });

        Assert.True(report.Result.IsSuccess);

        // Loosened before the file steps: deregistered, with the install root handed to the
        // helper so it could restore write.
        Assert.Equal([Name().Value], registry.Deregistrations);
        Assert.Equal([Record().InstallRoot], registry.DeregistrationRoots);

        // Re-tightened: the terminal defineService registered the service again.
        Assert.Contains(registry.Registrations, registration => registration.Name.Value == Name().Value);
    }

    [Fact]
    public async Task A_repair_of_a_package_with_no_registered_service_loosens_nothing()
    {
        // CR-36 stays query-driven: a repair of a Package that never registered a service
        // deregisters nothing and registers nothing, so the completion adds no elevation prompt
        // to the repair of a command line tool (Rule 3, no branch on tool identity).
        var registry = new FakeServiceRegistry();

        var report = await Build(registry, new FakeDeclaredServiceSource())
            .RepairAsync(new RepairRequest
            {
                InstallationRecord = Record(),
                Plan = RepairPlan(),
                Artifact = RepairArtifact(),
            });

        Assert.True(report.Result.IsSuccess);
        Assert.Empty(registry.Deregistrations);
        Assert.Empty(registry.Registrations);
    }

    [Fact]
    public async Task An_update_installs_into_a_new_root_and_never_loosens()
    {
        // CR-36 and CR-23: an update installs into a *new* versioned root that carries no
        // registration, so its extractArchive precedes any tightening — there is nothing
        // tightened to loosen, and the repair completion must not make one. Proven rather than
        // reasoned: an update of a service-bearing Package deregisters nothing and registers the
        // new version's service once, at the end, on the fresh root.
        var registry = new FakeServiceRegistry();

        var report = await Build(registry, new FakeDeclaredServiceSource().Declaring(Id()))
            .UpdateAsync(new UpdateRequest
            {
                Current = Record(),
                Target = UpdateTarget(),
            });

        Assert.True(report.Result.IsSuccess);
        Assert.Empty(registry.Deregistrations);
        Assert.Contains(
            registry.Registrations,
            registration => registration.Name.Value == ServiceName.Derive(Id(), "2.0.0").Value);
    }

    /// <summary>A repair plan whose single step re-extracts the archive, as a declaration writes it.</summary>
    private static StepPlan RepairPlan() => new()
    {
        PackageId = Id(),
        Operation = "repair",
        DeclarationRevision = "1",
        Steps = [new PlannedStep { Kind = "extractArchive", Label = "1:extractArchive" }],
        Values = new Dictionary<string, string>(StringComparer.Ordinal),
    };

    /// <summary>The artifact that repair's extractArchive step consumes.</summary>
    private static DeclaredArtifact RepairArtifact() => new()
    {
        Location = "sample-1.0.0.zip",
        IntegrityReference = "sample/1.0.0",
    };

    /// <summary>The new version an update installs, into its own versioned root.</summary>
    private static InstallRequest UpdateTarget() => new()
    {
        PackageId = Id(),
        Version = "2.0.0",
        Location = "https://example.invalid/sample-2.0.0.zip",
        IntegrityReference = "sample/2.0.0",
        PackagesRoot = Path.Combine(Path.GetTempPath(), "packages"),
        DeclarationRevision = "2",
        Plan = new StepPlan
        {
            PackageId = Id(),
            Operation = "update",
            DeclarationRevision = "2",
            Steps = [new PlannedStep { Kind = "extractArchive", Label = "1:extractArchive" }],
            Values = new Dictionary<string, string>(StringComparer.Ordinal),
        },
    };

    private static InstallRequest Install() => new()
    {
        PackageId = Id(),
        Version = "1.0.0",
        Location = "https://example.invalid/sample-1.0.0.zip",
        IntegrityReference = "sample/1.0.0",
        PackagesRoot = Path.Combine(Path.GetTempPath(), "packages"),
        DeclarationRevision = "1",
        Plan = new StepPlan
        {
            PackageId = Id(),
            Operation = "install",
            DeclarationRevision = "1",
            Steps = [new PlannedStep { Kind = "extractArchive", Label = "1:extractArchive" }],
            Values = new Dictionary<string, string>(StringComparer.Ordinal),
        },
    };
}
