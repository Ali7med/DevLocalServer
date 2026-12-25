using DevServer.App.DependencyInjection;
using DevServer.App.Services;
using DevServer.App.ViewModels;
using DevServer.Core.Abstractions;
using DevServer.Core.DependencyInjection;
using DevServer.Core.Modules.EnvironmentManager;
using DevServer.Core.Modules.HealthManager;
using DevServer.Core.Modules.PackageManager;
using DevServer.Core.Modules.ProjectManager;
using DevServer.Core.Modules.RepairManager;
using DevServer.Core.Modules.RepositoryManager;
using DevServer.Core.Modules.VersionManager;
using DevServer.Infrastructure.DependencyInjection;
using DevServer.Packages.Declarations;
using DevServer.Packages.DependencyInjection;
using DevServer.Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DevServer.Tests.Architecture;

/// <summary>
/// Verifies that the object graph the application actually builds can be built.
/// </summary>
/// <remarks>
/// <para>
/// This suite exists because of a defect it would have caught months earlier. Every module
/// was built, tested and passing while <b>none of them was registered anywhere</b> — the
/// application could not have resolved one. Nothing noticed, and the reason is structural:
/// <b>a test suite that constructs its own object graph never asks whether the real one can
/// be constructed.</b> Every other test in this project builds its subject by hand, which
/// is right for testing behaviour and blind to exactly this.
/// </para>
/// <para>
/// The presentation group is deliberately absent: it needs a WPF dispatcher and a window,
/// which a test host has no business creating. Everything below it is the part that could
/// silently stop being composable.
/// </para>
/// </remarks>
public sealed class CompositionTests
{
    /// <summary>
    /// Composes the application's non-presentation groups exactly as the composition root
    /// does, with the same validation.
    /// </summary>
    /// <remarks>
    /// <c>ValidateOnBuild</c> is what gives this suite its teeth: it turns a missing or
    /// uninstantiable registration into a failure here rather than into a crash on first
    /// navigation, which is the same reason §14.2 stage 6 switches it on.
    /// </remarks>
    private static ServiceProvider Compose(TemporaryDirectory directory) =>
        Collection(directory)
            // Approval is declared in L3 and realized at the presentation boundary (§5.5):
            // asking the user is the one thing a workflow cannot do for itself. So the
            // domain genuinely does not compose without presentation, and a double stands
            // in for it here. That this is the *only* such dependency is not assumed — the
            // test below proves it, and fails the day a module grows a second one.
            .AddSingleton<IApprovalService>(FakeApprovalService.Approving())
            .BuildServiceProvider(new ServiceProviderOptions
            {
                ValidateOnBuild = true,
                ValidateScopes = true,
            });

    private static ServiceCollection Collection(TemporaryDirectory directory)
    {
        var services = new ServiceCollection();

        services.AddSingleton<IAppPaths>(new TestAppPaths(directory));
        services.AddInfrastructure();
        services.AddPackageDefinitions();
        services.AddModules();

        return services;
    }

    [Fact]
    public void Approval_is_the_only_thing_the_domain_needs_from_the_presentation_layer()
    {
        // A boundary worth pinning rather than discovering. Approval is in L3 and realized
        // in L6 because asking the user is not something a workflow can do; anything *else*
        // a module came to need from presentation would be a workflow reaching for the
        // screen, and it would show up here as a second name in this message.
        using var directory = new TemporaryDirectory();

        var failure = Assert.ThrowsAny<Exception>(() =>
            Collection(directory).BuildServiceProvider(new ServiceProviderOptions
            {
                ValidateOnBuild = true,
                ValidateScopes = true,
            }));

        Assert.Contains(nameof(IApprovalService), failure.Message + failure.InnerException?.Message, StringComparison.Ordinal);

        foreach (var presentationOnly in new[] { "IDialogService", "INavigationService", "IThemeService", "ILocalizationService" })
        {
            Assert.DoesNotContain(presentationOnly, failure.ToString(), StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData(typeof(IPackageOperations))]
    [InlineData(typeof(IRepositoryOperations))]
    [InlineData(typeof(IVersionManager))]
    [InlineData(typeof(IEnvironmentOperations))]
    [InlineData(typeof(IProjectOperations))]
    [InlineData(typeof(IHealthMonitor))]
    [InlineData(typeof(IRepairOperations))]
    public void Every_module_resolves_from_the_container_the_application_builds(Type contract)
    {
        // One theory case per module of Section 6 that exists. A module added without a
        // registration fails here on the day it is added, instead of on the day someone
        // first tries to use it.
        using var directory = new TemporaryDirectory();
        using var services = Compose(directory);

        Assert.NotNull(services.GetRequiredService(contract));
    }

    [Fact]
    public void The_modules_are_reachable_only_through_their_published_contracts()
    {
        // §6.14 rule 5a makes the contract a module's whole public surface. A registration
        // that also offered the concrete type would be the first way past it — resolvable,
        // convenient, and invisible to the module-edge check, because composition is not a
        // reference.
        using var directory = new TemporaryDirectory();
        using var services = Compose(directory);

        Assert.Null(services.GetService(typeof(Core.Modules.PackageManager.Workflow.PackageManagerModule)));
        Assert.Null(services.GetService(typeof(Core.Modules.RepositoryManager.Workflow.RepositoryManagerModule)));
        Assert.Null(services.GetService(typeof(Core.Modules.VersionManager.Workflow.VersionManagerModule)));
    }

    [Theory]
    [InlineData(typeof(IProjectServiceResolver))]
    [InlineData(typeof(ISuppliedServiceControl))]
    [InlineData(typeof(IProjectSites))]
    [InlineData(typeof(IProjectEnvironmentSetup))]
    [InlineData(typeof(IProjectTools))]
    [InlineData(typeof(IDatabases))]
    [InlineData(typeof(ISiteNames))]
    [InlineData(typeof(IProjectBlueprints))]
    [InlineData(typeof(IProjectPreparation))]
    [InlineData(typeof(IProjectLogs))]
    [InlineData(typeof(IProblemFixes))]
    [InlineData(typeof(IProjectImporter))]
    [InlineData(typeof(IDatabaseBackups))]
    [InlineData(typeof(IProjectCreator))]
    [InlineData(typeof(IProjectSettings))]
    [InlineData(typeof(IInstalledServices))]
    [InlineData(typeof(IInstalledChanges))]
    [InlineData(typeof(IKeptDiskUsage))]
    public void The_capabilities_that_belong_to_no_module_resolve_too(Type contract)
    {
        // §8.2 Category A: an outward contract owned by nothing in §6. They are registered
        // beside the modules and not among them, so nothing else in this file would notice if
        // one were dropped — and the module that needs it would fail to resolve at startup,
        // which is the failure `Compose` exists to catch before a user does.
        using var directory = new TemporaryDirectory();
        using var services = Compose(directory);

        Assert.NotNull(services.GetRequiredService(contract));
    }

    [Fact]
    public void What_every_page_asks_for_is_registered()
    {
        // Nothing is made here, so no window and no dispatcher is needed: the container only checks that it
        // could. A page that asks for something nobody registered fails when the user opens it.
        using var directory = new TemporaryDirectory();
        var services = Collection(directory);
        services.AddPresentation();

        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });

        Assert.Same(provider.GetRequiredService<CopiesElsewhere>(), provider.GetRequiredService<CopiesElsewhere>());
        Assert.NotSame(provider.GetRequiredService<PackageList>(), provider.GetRequiredService<PackageList>());
    }

    [Fact]
    public void A_capability_is_reachable_only_through_its_contract_as_well()
    {
        // The same rule the modules are held to. A resolvable implementation is how a module
        // reaches past §6.11 without adding a reference the edge check can see — and these two
        // exist precisely because those edges were not granted (CR-43, CR-46).
        using var directory = new TemporaryDirectory();
        using var services = Compose(directory);

        Assert.Null(services.GetService(typeof(Core.Capabilities.ProjectServiceResolver)));
        Assert.Null(services.GetService(typeof(Core.Capabilities.SuppliedServiceControl)));
        Assert.Null(services.GetService(typeof(Core.Capabilities.ProjectSites)));
        Assert.Null(services.GetService(typeof(Core.Capabilities.ProjectEnvironmentSetup)));
        Assert.Null(services.GetService(typeof(Core.Capabilities.ProjectTools)));
    }

    [Fact]
    public void A_module_resolved_twice_is_the_same_instance()
    {
        // Singletons, per §8.3: none of them holds per-operation state. Two instances would
        // mean two of everything they hold — including, before long, two readers of one
        // operational store, which Rule 12 forbids (§14.3 rule 6).
        using var directory = new TemporaryDirectory();
        using var services = Compose(directory);

        Assert.Same(
            services.GetRequiredService<IPackageOperations>(),
            services.GetRequiredService<IPackageOperations>());
    }

    [Fact]
    public void The_catalog_is_not_readable_before_startup_loads_it()
    {
        // §14.2 builds the container at stage 6 and reads the catalog at stage 10. Reading
        // in between is a startup-ordering defect, and the alternative — an empty catalog
        // until it is filled — makes that defect look exactly like a machine with nothing
        // installed. §17.2 reserves exceptions for defects, and this is one.
        using var directory = new TemporaryDirectory();
        using var services = Compose(directory);

        var provider = services.GetRequiredService<PackageCatalogProvider>();

        Assert.False(provider.IsLoaded);
        Assert.Throws<InvalidOperationException>(() => provider.Current);
    }

    [Fact]
    public void The_catalog_is_shared_by_everything_that_reads_it()
    {
        // The provider is a singleton because the catalog is shipped content read once. A
        // second instance would be an unloaded catalog that throws on first use, from a
        // registration nobody would think to look at.
        using var directory = new TemporaryDirectory();
        using var services = Compose(directory);

        Assert.Same(
            services.GetRequiredService<PackageCatalogProvider>(),
            services.GetRequiredService<PackageCatalogProvider>());
    }

    [Fact]
    public async Task The_index_answers_once_the_catalog_is_loaded()
    {
        // Startup stage 10 in miniature: compose, load, read. If the provider were not the
        // instance the index holds, this is where that would show.
        using var directory = new TemporaryDirectory();
        using var services = Compose(directory);

        services.GetRequiredService<PackageCatalogProvider>().Set(PackageCatalog.Load([]));

        var index = services.GetRequiredService<IPackageIndexSource>();

        Assert.True((await index.ReadAsync()).IsSuccess);
    }
}
