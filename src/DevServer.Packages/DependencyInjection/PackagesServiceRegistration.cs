using DevServer.Core.Abstractions;
using DevServer.Packages.Declarations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace DevServer.Packages.DependencyInjection;

/// <summary>
/// The Package Definition registration group.
/// </summary>
/// <remarks>
/// 14-SOLUTION_ARCHITECTURE.md §9.2: registration is grouped per project, so each project
/// declares its own services and the composition root composes the groups. Here that is
/// load-bearing rather than tidy — the constructor of an interpreter is an implementation
/// detail that changes, and a composition root that named it would change with it.
/// </remarks>
public static class PackagesServiceRegistration
{
    /// <summary>Registers the declaration interpreter and the catalog it reads.</summary>
    /// <remarks>
    /// The provider is a singleton because the catalog is shipped content read once, at
    /// §14.2 stage 10 — and because a second instance would be an empty catalog that throws
    /// on first use, from a registration nobody would think to look at.
    /// </remarks>
    public static IServiceCollection AddPackageDefinitions(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddSingleton<PackageCatalogProvider>();
        services.TryAddSingleton<IPackageIndexSource, CatalogIndexSource>();

        // The other projection this layer owes the Core. Port-conflict detection needs to
        // know what an installation will bind, and only a declaration says — reading it in
        // the Core would put `port` into the Core's vocabulary (Rule 3).
        services.TryAddSingleton<IServiceEndpointSource, DeclaredServiceEndpointSource>();
        services.TryAddSingleton<IDeclaredRequirementSource, DeclaredRequirementSource>();

        // `13` slice 2.10's declared half. The opposite direction from the projection
        // above: this answers what one Package itself requires and conflicts with, read
        // once here so a dependency check can be composed without the Core knowing what a
        // declaration looks like.
        services.TryAddSingleton<IDeclaredDependencySource, DeclaredDependencySource>();

        // CR-3's half of the same arrangement. Registering a Windows service needs a display
        // name, a start type, an account and a resolved command — all of them declared, none
        // of them readable outside this layer. The name is the one fact this projection does
        // not answer: it is derived by the application (CR-34 consequence 2).
        services.TryAddSingleton<IDeclaredServiceSource, DeclaredServiceSource>();

        // CR-29b's remaining half. A plan request has always carried the values a
        // declaration substitutes, and nothing told a caller which ones belonged in it —
        // so an operation needing a port was approved and then refused at resolution. The
        // planner below depends on this rather than working it out again, so what a screen
        // is shown and what a plan is refused against cannot drift apart.
        services.TryAddSingleton<IDeclaredValueSource, DeclaredValueSource>();

        // CR-39. A web server should not ask the developer for its runtime's address when the
        // catalog already states it: this projection walks the Package's declared dependency to
        // its declared service and offers 127.0.0.1:{that port}. It reads the same endpoint
        // projection the port-conflict rule does, so the port has one reading in this layer.
        services.TryAddSingleton<IDeclaredRuntimeAddressSource, DeclaredRuntimeAddressSource>();

        // CR-54. Versions the providers have published since this application was built.
        services.TryAddSingleton<IProviderReleases, ProviderReleases>();

        // CR-58. Where a Package keeps the program people type.
        services.TryAddSingleton<IDeclaredCommandSource, DeclaredCommandSource>();

        // CR-26. The kinds of Project the application recognises.
        services.TryAddSingleton<IProjectTypeSource, DeclaredProjectTypes>();
        services.TryAddSingleton<IPageProblemSource, DeclaredPageProblems>();

        // CR-67. The tools a Project can come from.
        services.TryAddSingleton<IOtherToolSource, DeclaredOtherTools>();
        services.TryAddSingleton<IEditorSource, DeclaredEditors>();

        // CR-56. Which Packages are pages to open in a browser.
        services.TryAddSingleton<IDeclaredToolSource, DeclaredToolSource>();

        // CR-62. The parts of a Package that are turned on one by one.
        services.TryAddSingleton<IDeclaredModuleSource, DeclaredModuleSource>();

        // CR-65. The programs a database brings for working with what is inside it.
        services.TryAddSingleton<IDeclaredDatabaseSource, DeclaredDatabaseSource>();

        // CR-107. The servers with an installer of their own.
        services.TryAddSingleton<DeclaredOutsideServers>();
        services.TryAddSingleton<IOutsideServers>(provider => provider.GetRequiredService<DeclaredOutsideServers>());

        // CR-63. Which logs a Package writes.
        services.TryAddSingleton<IDeclaredLogSource, DeclaredLogSource>();
        services.TryAddSingleton<IDeclaredDumpSource, DeclaredDumpSource>();
        services.TryAddSingleton<IDeclaredTunnelSource, DeclaredTunnelSource>();

        // CR-53. How a web server serves one site per Project.
        services.TryAddSingleton<IDeclaredSiteSource, DeclaredSiteSource>();

        // The two halves of an operation, split by the ordering `14` §12.5 fixes rather
        // than by preference. The planner composes the request a caller hands the module;
        // the resolver turns its plan into steps once the artifact has been retrieved and
        // verified — which happens inside the operation, after the user approves, so no
        // caller could ever have produced those steps itself.
        //
        // Registered here rather than in the composition root because both read the
        // catalog, and a root that named them would have to know that (§9.2).
        services.TryAddSingleton<IPackageOperationPlanner, DeclaredOperationPlanner>();
        services.TryAddSingleton<IStepPlanResolver, DeclaredStepPlanResolver>();

        return services;
    }
}
