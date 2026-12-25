using DevServer.Core.Abstractions;
using DevServer.Core.Capabilities;
using DevServer.Infrastructure.Certificates;
using DevServer.Infrastructure.Configuration;
using DevServer.Infrastructure.Discovery;
using DevServer.Infrastructure.History;
using DevServer.Infrastructure.Packages;
using DevServer.Infrastructure.Projects;
using DevServer.Infrastructure.Recovery;
using DevServer.Infrastructure.Repository;
using DevServer.Infrastructure.Paths;
using DevServer.Infrastructure.Storage;
using DevServer.Infrastructure.Updates;
using DevServer.Infrastructure.Time;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Serilog;

namespace DevServer.Infrastructure.DependencyInjection;

/// <summary>
/// The Infrastructure registration group.
/// </summary>
/// <remarks>
/// 14-SOLUTION_ARCHITECTURE.md §9.2: registration is grouped per project, so each project
/// declares its own services and the composition root simply composes the groups. This
/// keeps one project's implementation details out of another project's registration.
/// </remarks>
public static class InfrastructureServiceRegistration
{
    /// <summary>
    /// Registers the platform adapters that implement the Core contracts.
    /// </summary>
    /// <remarks>
    /// <see cref="LoggingBootstrapper"/> must have been initialized before this is called,
    /// so that the sink is already configured when the first logger is resolved.
    /// </remarks>
    public static IServiceCollection AddInfrastructure(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddLogging(builder => builder.AddSerilog(Log.Logger, dispose: false));

        // Stateless, or owning exactly one application-wide resource: singleton is correct
        // and none of them carries per-operation state (14-SOLUTION_ARCHITECTURE.md §8.3).
        services.TryAddSingleton<IClock, SystemClock>();
        services.TryAddSingleton<IAppPaths, AppPaths>();

        // How much disk the areas above hold. Beside IAppPaths because it reads its layout
        // from it and from nothing else — the one place that knows where anything is kept
        // stays the one place.
        services.TryAddSingleton<IDiskUsageReporter, DiskUsageReporter>();
        services.TryAddSingleton<IJsonFileStore, JsonFileStore>();
        services.TryAddSingleton<IApplicationSettingsService, ApplicationSettingsService>();
        services.TryAddSingleton<IOperationalStore, SqliteOperationalStore>();
        services.TryAddSingleton<IInstalledPackageStore, SqliteInstalledPackageStore>();
        services.TryAddSingleton<IInstalledChanges, InstalledChanges>();
        services.TryAddSingleton<IDownloadHistory, SqliteDownloadHistory>();

        // SQLite for the same reason as Registered Projects (`10`): a record the
        // application creates and manages through its own interface, not a file a user
        // edits. What is *not* here is the status — it is derived, because a stored one
        // stays "Ready" for an Environment whose Packages have since been removed.
        services.TryAddSingleton<IEnvironmentStore, SqliteEnvironmentStore>();

        // Registered Projects, which `10` names among the SQLite responsibilities, and for
        // the same reason as the Environment above: what is stored is the registration, and
        // the status is derived — a stored one stays "Running" for a Project whose
        // components have since stopped.
        services.TryAddSingleton<SqliteProjectStore>();
        services.TryAddSingleton<IProjectStore>(provider => provider.GetRequiredService<SqliteProjectStore>());
        services.TryAddSingleton<IStartedProjects>(provider => provider.GetRequiredService<SqliteProjectStore>());

        // Project Configuration: JSON, one file per Project, under the application's own
        // configuration directory (CR-5 fixes the format, `04` fixes the location). Never
        // inside the user's source tree — a settings file written there would modify the
        // project files `04` protects, on the user's first configuration change.
        services.TryAddSingleton<IProjectConfigurationStore, JsonProjectConfigurationStore>();

        // Two contracts over the user's own directory rather than one, so that every
        // ordinary path holds only the half that reads. The remover is reachable from
        // removal alone, under an explicit request and an approval (`04`, slice 3.10).
        services.TryAddSingleton<IProjectInspector, FileSystemProjectInspector>();
        services.TryAddSingleton<IProjectFileRemover, FileProjectFileRemover>();
        services.TryAddSingleton<IRecycleBin, WindowsRecycleBin>();

        // Reads the shipped declarations and templates. The Package Definition layer
        // interprets them and performs no IO itself (§5.6), so the two halves meet here,
        // in the composition root, rather than inside the interpreter.
        services.TryAddSingleton<IDeclarationSource, FileDeclarationSource>();

        // Removal deletes what the installation record says was created, never what a
        // declaration currently claims (§10.4). The record lives in the operational store
        // and the deleting is file work, so the two meet here rather than in the module.
        services.TryAddSingleton<IInstallationRemover, FileInstallationRemover>();
        services.TryAddSingleton<IInstallationVerifier, FileInstallationVerifier>();

        // Operation History is queryable state, so SQLite (`10`); restore points are file
        // content, so files. The two records CR-12 keeps apart are kept apart here too —
        // one is asked questions, the other is copied back.
        services.TryAddSingleton<IOperationHistory, SqliteOperationHistory>();

        // Diagnostics History, kept apart from Operation History for the reason CR-12
        // separates them: one records what this application did, the other what it found.
        services.TryAddSingleton<IDiagnosticsHistory, SqliteDiagnosticsHistory>();
        services.TryAddSingleton<IRestorePointService, FileRestorePointService>();

        // Configuration values, JSON, inside the versioned root (CR-5). SQLite holds the
        // installation record; these are the values a developer opens and edits, and `10`
        // forbids human-editable configuration in SQLite.
        services.TryAddSingleton<IPackageConfigurationStore, JsonPackageConfigurationStore>();
        services.TryAddSingleton<IUserSettingsFiles, UserSettingsFiles>();
        services.TryAddSingleton<IWindowsPreferences, WindowsPreferences>();
        services.TryAddSingleton<IStartWithWindows, StartWithWindows>();
        services.TryAddSingleton<IEditors, InstalledEditors>();
        services.TryAddSingleton<IPackageModules, InstalledModules>();
        services.TryAddSingleton<ILogFiles, Logging.LogFiles>();
        services.TryAddSingleton<IProblemReports, Reports.ProblemReports>();
        services.TryAddSingleton<ITunnels, Sharing.Tunnels>();
        services.TryAddSingleton<IPublicNames, Sharing.PublicNames>();
        services.TryAddSingleton<IDumpListener, Debugging.DumpListener>();
        services.TryAddSingleton<IPageVisitor, Debugging.PageVisitor>();


        // CR-65. What making a new Project does on disk.
        services.TryAddSingleton<IDatabaseCommands, Databases.DatabaseCommands>();
        services.TryAddSingleton<IRescueFiles, Databases.RescueFiles>();

        // CR-109. How the user signs in to the servers, and those the user added.
        services.TryAddSingleton<IDatabaseConnections, Databases.DatabaseConnections>();
        services.TryAddSingleton<IAddressProbe, AddressProbe>();
        services.TryAddSingleton<IProjectBuilder, ProjectBuilder>();
        services.TryAddSingleton<IProjectFolder, ProjectFolder>();
        services.TryAddSingleton<IProjectLogFiles, ProjectLogFiles>();
        services.TryAddSingleton<IProjectBlueprintFile, ProjectBlueprintFile>();
        services.TryAddSingleton<IOtherToolReader, OtherToolReader>();
        services.TryAddSingleton<IDatabaseBackupFiles, Databases.DatabaseBackupFiles>();

        // CR-53. Writes the Projects' sites into a web server's settings.
        services.TryAddSingleton<SitePublisher>();
        services.TryAddSingleton<ISitePublisher>(provider => provider.GetRequiredService<SitePublisher>());
        services.TryAddSingleton<ISiteReader>(provider => provider.GetRequiredService<SitePublisher>());

        // CR-55. HTTPS for those sites, once the user turned it on.
        services.TryAddSingleton<ICertificateTrust, WindowsCertificateTrust>();
        services.TryAddSingleton<ILocalHttps, LocalHttps>();

        // The one type that actually touches the machine on a Package's behalf.
        services.TryAddSingleton<IStepExecutor, StepExecutor>();

        // CR-17's two stages, realized. Registered here because discovery is the one thing
        // the Package Manager cannot do for itself: the module decides what to look for and
        // this decides how a Windows session is asked. The seam beneath it exists so the
        // rules — containment, one failing source never costing the other two — can be
        // verified without depending on what happens to be installed on the machine running
        // the tests, which is the only kind of discovery test that survives (Rule 12).
        //
        // The line that was missing while T-208 was recorded complete: DiscoveryWorkflow
        // was built and tested against a double, so nothing noticed that the contract had
        // no realization — the container could not be built at all, and discovery would
        // have found nothing on any real machine. CompositionTests is what notices now.
        services.TryAddSingleton<IEnvironmentFacts, WindowsEnvironmentFacts>();
        services.TryAddSingleton<IEnvironmentProbe, WindowsEnvironmentProbe>();

        // CR-30. Writes HKEY_CURRENT_USER only, so it needs no privilege and stays inside
        // the boundary CR-13 drew.
        services.TryAddSingleton<IUserPathRegistry, UserPathRegistry>();

        // CR-13 revision 2. Writes the machine block by launching the elevated helper, so
        // every call may raise a consent prompt and may be declined.
        services.TryAddSingleton<IMachinePathRegistry, ElevatedMachinePathRegistry>();
        services.TryAddSingleton<IHostNames, WindowsHostNames>();

        // CR-49. Services are the user's own programs: no member of this elevates or prompts.
        services.TryAddSingleton<UserServiceRegistry>();

        // CR-107. And the servers Windows runs, which somebody else installed: for those Windows asks.
        services.TryAddSingleton<IWindowsServices, WindowsServices>();
        services.TryAddSingleton<IServiceRegistry>(provider => provider.GetService<IOutsideServers>() is { } outside
            ? new OutsideServiceRegistry(provider.GetRequiredService<UserServiceRegistry>(), outside, provider.GetRequiredService<IWindowsServices>())
            : provider.GetRequiredService<UserServiceRegistry>());

        // Port-conflict detection, `07`. Reads the machine's listener table and binds
        // nothing — a probe that bound the port to test it would become the conflict.
        services.TryAddSingleton<IPortProbe, TcpPortProbe>();

        // The two independent origins of Section 12.6 meet here: the index is shipped
        // content, the artifact is the vendor's. Registering them apart is what keeps them
        // apart — a single service supplying both would verify nothing (C45).
        services.TryAddSingleton<IIntegrityIndex, ShippedIntegrityIndex>();
        services.TryAddSingleton<IArtifactSource, HttpArtifactSource>();

        // CR-54. The providers' own version lists, and what the last reading of them found.
        services.TryAddSingleton<IProviderDocumentSource, HttpProviderDocumentSource>();
        services.TryAddSingleton<IProviderReleaseStore, JsonProviderReleaseStore>();

        // One type decides the cache layout. Availability reporting has to answer "is this
        // already here" without downloading, and a second piece of code composing the same
        // path is how two layouts come to exist — they agree in testing and disagree on the
        // machine of whoever changed their download directory.
        services.TryAddSingleton<IArtifactCache, FileArtifactCache>();

        // Which repositories exist, and in what order they are consulted. JSON, per `10`:
        // it is configuration a user edits, and `06`'s offline case is a user switching the
        // official repository off.
        services.TryAddSingleton<IRepositoryDefinitionStore, JsonRepositoryDefinitionStore>();

        // Infinite by design, not by oversight. HttpClient's 100-second default applies to
        // the whole operation including reading the body, so a large artifact would abort
        // part-way through a download that was working. Per-operation cancellation already
        // travels on the caller's token, which is the bound that belongs to the caller.
        services.TryAddSingleton(_ => new HttpClient { Timeout = Timeout.InfiniteTimeSpan });

        // CR-52. Newer releases of this application itself.
        services.TryAddSingleton<IApplicationUpdater, GitHubApplicationUpdater>();

        return services;
    }
}
