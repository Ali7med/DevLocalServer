using DevServer.Core.Abstractions;
using DevServer.Core.Capabilities;
using DevServer.Core.Modules.EnvironmentManager;
using DevServer.Core.Modules.EnvironmentManager.Workflow;
using DevServer.Core.Modules.HealthManager;
using DevServer.Core.Modules.HealthManager.Workflow;
using DevServer.Core.Modules.PackageManager;
using DevServer.Core.Modules.PackageManager.Workflow;
using DevServer.Core.Modules.ProjectManager;
using DevServer.Core.Modules.ProjectManager.Workflow;
using DevServer.Core.Modules.RepairManager;
using DevServer.Core.Modules.RepairManager.Workflow;
using DevServer.Core.Modules.RepositoryManager;
using DevServer.Core.Modules.RepositoryManager.Workflow;
using DevServer.Core.Modules.ServiceManager;
using DevServer.Core.Modules.ServiceManager.Workflow;
using DevServer.Core.Modules.VersionManager;
using DevServer.Core.Modules.VersionManager.Workflow;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace DevServer.Core.DependencyInjection;

/// <summary>
/// The registration group for the modules of Section 6.
/// </summary>
/// <remarks>
/// <para>
/// 14-SOLUTION_ARCHITECTURE.md §9.2 groups registration per project. It matters most here:
/// a module's <em>constructor</em> is an implementation detail — the Package Manager's has
/// changed with almost every slice — and a composition root that listed those dependencies
/// would change with each of them, in a file that has nothing to do with the work.
/// </para>
/// <para>
/// Each module is registered against its <b>published contract only</b>. §6.14 rule 5a
/// makes the contract the module's whole public surface, and a registration that also
/// offered the concrete type would be the first way past it — resolvable, tempting, and
/// invisible to the module-edge check because it is composition rather than a reference.
/// </para>
/// <para>
/// Singletons: none of them holds per-operation state (§8.3). What they hold is
/// collaborators, and the state lives in the stores those collaborators talk to.
/// </para>
/// </remarks>
public static class CoreServiceRegistration
{
    /// <summary>Registers the application's modules.</summary>
    /// <remarks>
    /// The Version Manager is registered before the Package Manager only for reading order;
    /// the container resolves by need, and `02` already fixes the one direction that edge
    /// may run in.
    /// </remarks>
    public static IServiceCollection AddModules(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddSingleton<IVersionManager, VersionManagerModule>();

        // A capability, and read by nearly everything below.
        services.TryAddSingleton<IInstalledServices, InstalledServices>();

        // No module edges out of it (§6.6), which is why it can be registered without
        // anything else in this file being present.
        services.TryAddSingleton<IRepositoryOperations, RepositoryManagerModule>();

        // The one edge `02` draws into the Repository Manager starts here, and it is now a
        // constructor dependency rather than a line in a diagram.
        services.TryAddSingleton<IPackageOperations, PackageManagerModule>();

        // Detection only. `02` gives the Health Manager edges into the Configuration,
        // Service and Package Managers and one responsibility — identifying problems — and
        // its contract offers no way to change anything, so a caller wanting a repair has
        // to go through the Repair Manager and its approval.
        services.TryAddSingleton<IHealthMonitor, HealthManagerModule>();

        // The tenth module (CR-2, §6.10). Its one edge is the Package Manager registered
        // above; it has none to the Service Manager even now that CR-3 is answered and the
        // module exists, because the states that depend on services still arrive as an
        // argument rather than as a dependency. §6.11 permits no such edge, and an answered
        // clarification request is not a licence to draw one.
        services.TryAddSingleton<IEnvironmentOperations, EnvironmentManagerModule>();

        // `14` §6.1. It registers without any other module in this file being present, and
        // that is worth stating rather than noticing: `02` permits it two edges, and it
        // declares neither. Both are buildable now that CR-3 is answered, and neither has a
        // consumer here yet: starting a Project through the Service Manager is T-308's
        // Project half, and an edge declared before the work that needs it is an edge with no
        // consumer (Rule 8).
        services.TryAddSingleton<IProjectOperations, ProjectManagerModule>();

        // `14` §6.3 and §6.13, unblocked by CR-3, CR-16 and CR-34. A leaf: §6.11 permits it
        // no edges and it declares none — everything it needs about a Package arrives as an
        // argument, and everything it needs from the machine is an outward capability. It is
        // registered after the modules that could have been tempted to reach for it, and
        // none of them does.
        services.TryAddSingleton<IServiceOperations, ServiceManagerModule>();

        // The edges `02` draws out of the Repair Manager — Health, Package, Service — are
        // constructor dependencies here rather than lines in a diagram. The Health Manager
        // one is what verification is: the rule that raised the finding is re-run, instead
        // of the repair being asked whether it worked (`14` §13.4).
        services.TryAddSingleton<IRepairOperations, RepairManagerModule>();

        return services.AddCapabilities();
    }

    /// <summary>Registers the capability contracts that belong to no module (§8.2 Category A).</summary>
    /// <remarks>
    /// <para>
    /// <b>Why they are registered here and not with the modules above.</b> Every line above
    /// registers a module against its published contract; these two register something that is
    /// deliberately not a module — CR-43's answer, and the same shape applied one operation
    /// further along for CR-46. Listing them among the modules would make them look like an
    /// eleventh and twelfth, which is exactly the reading `14` §6 is arranged to prevent.
    /// </para>
    /// <para>
    /// It is called from <see cref="AddModules"/> rather than left for the composition root to
    /// remember, because a module that depends on one of these will not resolve without it, and
    /// "the container failed to build" is a worse way to learn that than not being able to
    /// forget in the first place.
    /// </para>
    /// </remarks>
    private static IServiceCollection AddCapabilities(this IServiceCollection services)
    {
        // CR-43's answer. It composes what the Project Manager cannot reach — the Version
        // Manager, the package configuration store and the declared dependencies — into the
        // subjects the Service Manager accepts, so that §6.11's permitted edges for that module
        // stay at three. It starts nothing; the Project Manager acts through the Service Manager
        // edge it already has, which is what records who asked (CR-4).
        services.TryAddSingleton<IProjectServiceResolver, ProjectServiceResolver>();

        // The same shape for CR-46's activation. The Environment Manager has one edge and none
        // to the Service Manager (§6.11), so starting the services an Environment supplies
        // happens through this instead of through an edge that would have to be granted. It is a
        // contract the owner did not name, recorded as such in `14` §21.
        services.TryAddSingleton<ISuppliedServiceControl, SuppliedServiceControl>();

        // CR-53. The Service Manager asks it before a start, so that no way of starting a web
        // server serves out-of-date sites.
        services.TryAddSingleton<IProjectSites, ProjectSites>();

        // CR-57. A capability, because choosing an Environment for a Project needs the Version
        // Manager, which the Project Manager has no edge to (§6.11).
        services.TryAddSingleton<IProjectEnvironmentSetup, ProjectEnvironmentSetup>();

        // CR-78. The commands that run with a Project. The Project Manager starts them, so nothing they
        // are made of may ask it anything: what they need of a Project they read from its store.
        services.TryAddSingleton<IProjectProcesses, ProjectProcesses>();

        // CR-75. The Projects go along with an update.
        services.TryAddSingleton<IProjectUpdates, ProjectUpdates>();

        // CR-58. What a Project's terminal finds first.
        services.TryAddSingleton<IProjectTools, ProjectTools>();

        // CR-56. The pages that manage a database. Two contracts, because serving them is asked
        // for by the Service Manager and opening them asks it in turn.
        services.TryAddSingleton<IWebToolSites, WebToolSites>();
        services.TryAddSingleton<IWebTools, WebTools>();
        services.TryAddSingleton<IServiceUses, ServiceUses>();

        // CR-65. The databases inside the installed servers.
        services.TryAddSingleton<IDatabases, Databases>();
        services.TryAddSingleton<IProjectSettings, ProjectSettings>();

        // CR-108. And what can be read of them when a server does not start any more.
        services.TryAddSingleton<IDatabaseRescue, DatabaseRescue>();

        // CR-70. The Projects' names under .test.
        services.TryAddSingleton<ISiteNames, SiteNames>();

        // CR-69. A Project's environment in one file, and built from it.
        services.TryAddSingleton<IProjectBlueprints, ProjectBlueprints>();
        services.TryAddSingleton<IProjectPreparation, ProjectPreparation>();
        services.TryAddSingleton<IProjectLogs, ProjectLogs>();
        services.TryAddSingleton<ISiteCheck, SiteCheck>();

        // CR-68. The one thing to do about a problem, and what it needs for that.
        services.TryAddSingleton<IFreePorts, FreePorts>();
        services.TryAddSingleton<IPackageInstaller, PackageInstaller>();
        services.TryAddSingleton<IProblemFixes, ProblemFixes>();
        services.TryAddSingleton<IServiceFailures, ServiceFailures>();

        // CR-67. Sites and databases from another tool.
        services.TryAddSingleton<IProjectImporter, ProjectImporter>();

        // CR-66. Copies of them, made on request and on a schedule.
        services.TryAddSingleton<IDatabaseBackups, DatabaseBackups>();
        services.TryAddSingleton<IProjectDatabases, ProjectDatabases>();
        services.TryAddSingleton<IDumps, Dumps>();

        // CR-85. What is downloaded, whoever does it.
        services.TryAddSingleton<IDownloads, Downloads>();
        services.TryAddSingleton<IPackageActivity, PackageActivity>();
        services.TryAddSingleton<IRunningWork, RunningWork>();
        services.TryAddSingleton<IProjectActivity>(_ => new ProjectActivity());
        services.TryAddSingleton<IKeptDiskUsage, KeptDiskUsage>();
        services.TryAddSingleton<ISharedSites, SharedSites>();
        services.TryAddSingleton<IProjectCreator, ProjectCreator>();

        // CR-59. Where an installed runtime answers, for the Package that hands it work.
        services.TryAddSingleton<IRuntimeAddresses, RuntimeAddresses>();

        return services;
    }
}
