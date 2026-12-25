using DevServer.App.DependencyInjection;
using DevServer.App.Services;
using DevServer.Core.Abstractions;
using DevServer.Core.Capabilities;
using DevServer.Core.Configuration;
using DevServer.Core.DependencyInjection;
using DevServer.Core.Domain;
using DevServer.Core.Modules.EnvironmentManager;
using DevServer.Core.Modules.HealthManager;
using DevServer.Core.Modules.PackageManager;
using DevServer.Core.Modules.ProjectManager;
using DevServer.Core.Modules.RepairManager;
using DevServer.Core.Modules.RepositoryManager;
using DevServer.Core.Modules.ServiceManager;
using DevServer.Core.Modules.VersionManager;
using DevServer.Core.Results;
using DevServer.Infrastructure.DependencyInjection;
using DevServer.Packages.DependencyInjection;
using DevServer.Tests.Presentation;
using Microsoft.Extensions.DependencyInjection;

namespace DevServer.Tests.Support;

/// <summary>
/// The application as it is composed, over a computer that is only told about: with nothing on it, or with a
/// little of everything a page can show.
/// </summary>
/// <remarks>
/// The doubles are registered first and every group only adds what is missing, so that a page which comes to need
/// something new gets the real one, over a folder that is thrown away.
/// </remarks>
internal static class ScreenServices
{
    public static ServiceProvider Compose(TemporaryDirectory directory, bool filled)
    {
        var services = new ServiceCollection();

        services.AddSingleton<IAppPaths>(new TestAppPaths(directory));
        services.AddLogging();
        AddComputer(services, filled);

        services.AddInfrastructure();
        services.AddPackageDefinitions();
        services.AddModules();
        services.AddPresentation();

        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
    }

    private static PackageId Id(string value) => PackageId.TryCreate(value, out var id) ? id.Value : throw new ArgumentException(value);

    private static PackageSummary Summary(string id, string name, PackageType type, string version) =>
        FakePackageIndexSource.Summary(id, type, version) with { Name = name };

    private static void AddComputer(ServiceCollection services, bool filled)
    {
        var web = FakeVersionManager.Record(Id("nginx"), "1.31.3");
        var runtime = FakeVersionManager.Record(Id("php"), "8.6.1");
        var older = FakeVersionManager.Record(Id("php"), "8.5.9");
        var store = FakeVersionManager.Record(Id("mysql"), "8.4.11") with { DataDirectory = @"D:\data\mysql" };
        var mail = FakeVersionManager.Record(Id("mailpit"), "1.35.1");
        var outside = FakeOutsideServers.Server("sqlserver", "SQLEXPRESS");
        InstallationRecord[] installed = filled ? [web, runtime, older, store, mail] : [];

        var byPackage = installed
            .GroupBy(record => record.PackageId)
            .ToDictionary(group => group.Key, IReadOnlyList<InstallationRecord> (group) => [.. group]);

        PackageSummary[] catalog = filled
            ?
            [
                Summary("nginx", "nginx", PackageType.WebServer, "1.31.3"),
                Summary("php", "PHP", PackageType.Runtime, "8.6.1"),
                Summary("mysql", "MySQL", PackageType.DatabaseServer, "8.4.11"),
                Summary("mailpit", "Mailpit", PackageType.DevelopmentTool, "1.35.1"),
                Summary("composer", "Composer", PackageType.CommandLineTool, "2.9.1"),
            ]
            : [];

        services.AddSingleton<IPackageIndexSource>(new FakePackageIndexSource { Packages = catalog });
        services.AddSingleton<IVersionManager>(new FakeVersionManager
        {
            Installed = byPackage,
            DefaultVersions = filled ? new Dictionary<PackageId, string> { [runtime.PackageId] = runtime.Version } : [],
        });

        services.AddSingleton<IRepositoryOperations>(new FakeRepositoryOperations
        {
            Found =
            [
                .. catalog.Select(package => new PackageSearchResult
                {
                    PackageId = package.PackageId,
                    Name = package.Name,
                    Type = package.Type,
                    DescriptionCode = "PackageDescription_MySql",
                    LatestVersion = package.Versions[0].Version,
                    ObtainableVersionCount = 1,
                }),
            ],
            Versions = catalog.ToDictionary(
                package => package.PackageId,
                IReadOnlyList<AvailableVersion> (package) =>
                [
                    new AvailableVersion { Version = package.Versions[0].Version, InLocalCache = false, Availability = VersionAvailability.Obtainable },
                    new AvailableVersion { Version = "1.0.0", InLocalCache = true, Availability = VersionAvailability.Cached, Ended = true },
                ]),
        });

        services.AddSingleton<IPackageOperations>(new FakePackageOperations
        {
            Installed = byPackage.ToDictionary(entry => entry.Key, IReadOnlyList<string> (entry) => [.. entry.Value.Select(record => record.Version)]),
            Updates = catalog.ToDictionary(package => package.PackageId, package => ServersViewModelTests.NoUpdate(package.PackageId.Value)),
        });

        var values = new Dictionary<string, string>(StringComparer.Ordinal) { ["port"] = "3308" };
        var configuration = new FakePackageConfigurationStore();

        foreach (var record in installed)
        {
            configuration.With(
                new PackageConfiguration
                {
                    PackageId = record.PackageId,
                    Version = record.Version,
                    Values = record == mail ? new Dictionary<string, string>(values) { ["mailPort"] = "1025" } : values,
                    DeclarationRevision = "1",
                },
                record.InstallRoot);
        }

        services.AddSingleton<IPackageConfigurationStore>(configuration);
        services.AddSingleton<IDeclaredValueSource>(new FakeDeclaredValueSource { Said = { ["mailPort"] = new DeclaredSetting(DeclaredValueKind.Port, "mail") } });
        services.AddSingleton<IPackageOperationPlanner>(new FakePackageOperationPlanner
        {
            Requires = new DeclaredValues { Values = filled ? [FakeDeclaredValueSource.Value("port", "3308")] : [], RequiresDataDirectory = filled },
            WritesSettings = filled ? [@"D:\packages\mysql\8.4.11\my.ini"] : [],
        });

        var running = new FakeServiceOperations { Startable = true };
        running.Unstartable.Add("mysql");

        if (filled)
        {
            running.Declaring(web, ServiceRunState.Running, requirementNotRunning: true, problems: [Problem.Warning(ProblemCodes.ServiceRequirementNotRunning, "DevServer_nginx_1-31-3")]);
            running.Declaring(runtime, ServiceRunState.Running);
            running.Declaring(older, ServiceRunState.Stopped, terminatedUnexpectedly: true, problems: [Problem.Error(ProblemCodes.ServiceTerminatedUnexpectedly, "DevServer_php_8-5-9")]);
            running.Declaring(store, ServiceRunState.Stopped);
            running.Declaring(mail, ServiceRunState.Stopped);
            running.Declaring(outside.Record, ServiceRunState.Running);
        }

        services.AddSingleton<IServiceOperations>(running);
        services.AddSingleton<IOutsideServers>(filled ? new FakeOutsideServers(outside with { Package = outside.Package! with { Name = "SQL Server" } }) : new FakeOutsideServers());

        var kept = new FakeArtifactCache();
        kept.Kept.AddRange(filled
            ?
            [
                new KeptDownload(store.PackageId.Value, store.Version, 281_000_000), new KeptDownload("mariadb", "11.8.8", 96_000_000),
                new KeptDownload(runtime.PackageId.Value, runtime.Version, 39_000_000), new KeptDownload(runtime.PackageId.Value, "8.4.1", 34_000_000),
            ]
            : []);
        services.AddSingleton<IArtifactCache>(kept);

        AddProjects(services, filled);
        AddTheRest(services, filled, store);
    }

    private static void AddProjects(ServiceCollection services, bool filled)
    {
        var shop = ProjectsViewModelTests.SampleProject("shop");
        var blog = ProjectsViewModelTests.SampleProject("blog");
        var half = ProjectsViewModelTests.SampleProject("half");
        var environment = new DevelopmentEnvironment
        {
            Id = EnvironmentId.New(),
            Name = "PHP 8.6",
            Supplies = [new SuppliedPackage { PackageId = Id("php"), Version = "8.6.1" }],
            CreatedAt = DateTimeOffset.UnixEpoch,
        };

        var projects = new FakeProjectOperations();
        var environments = new FakeEnvironmentOperations();
        var sites = new FakeProjectSites();
        var importer = new FakeProjectImporter();

        if (filled)
        {
            projects.With(shop).With(blog).With(half);
            projects.Unfinished.Add(half.Id);
            projects.Elsewhere(shop.Id, running: true);
            projects.AssignEnvironmentAsync(shop.Id, environment.Id);
            environments.With(environment);
            environments.Reports[environment.Id] = new EnvironmentReport { EnvironmentId = environment.Id, Status = EnvironmentStatus.Ready };
            sites.Addresses[shop.Id] = new Uri("https://shop.test/");
            importer.Found.Add(new ImportSource
            {
                Tool = new FoundTool { Name = "Another tool", Folder = @"C:\other", Sites = [@"C:\other\site"], Databases = [] },
                Sites = [new ImportSite("site", @"C:\other\site", null, "site")],
                Databases = ["site", "old"],
            });
        }

        services.AddSingleton<IProjectOperations>(projects);
        services.AddSingleton<IEnvironmentOperations>(environments);
        services.AddSingleton<IProjectSites>(sites);
        services.AddSingleton<IProjectImporter>(importer);
        services.AddSingleton<IProjectCreator>(new FakeProjectCreator
        {
            Needs = { ["acme"] = new NewProjectNeeds([new WantedPackage(Id("php")), new WantedPackage(Id("nginx")), new WantedPackage(Id("composer"))], new WantedPackage(Id("mariadb")))
            {
                Choices =
                [
                    new DatabaseChoice(new SuppliedPackage { PackageId = Id("mysql"), Version = "8.4.11" }, "MySQL 8.4.11"),
                    new DatabaseChoice(new SuppliedPackage { PackageId = Id("sqlserver"), Version = "SQLEXPRESS" }, "SQL Server SQLEXPRESS", "pdo_sqlsrv"),
                ],
            } },
        });
        services.AddSingleton<IPackageInstaller>(new Installer());

        // Never what is really installed here: the pictures would differ from one computer to the next.
        services.AddSingleton<IEditors>(new TrayMenuTests.Editors());
        services.AddSingleton<ISiteCheck>(new Site());
        services.AddSingleton<IProjectTools>(new FakeProjectTools());
        services.AddSingleton<IProjectTypeSource>(new FakeProjectTypes());
        services.AddSingleton<IProjectPreparation>(new Preparation(filled ? blog.Id : default));
        services.AddSingleton<IProjectLogs>(new ProjectLogs(filled ? shop.Id : default, filled ? blog.Id : default));
        services.AddSingleton<IProjectBlueprints>(new FakeProjectBlueprints { Blueprint = filled ? new ProjectBlueprint { Packages = [] } : null });
        services.AddSingleton<ISharedSites>(new FakeSharedSites());
        services.AddSingleton<ISiteNames>(new FakeSiteNames { IsOn = filled });
        services.AddSingleton<IProjectEnvironmentSetup>(new FakeProjectEnvironmentSetup
        {
            Runtime = filled ? new ProjectRuntime { PackageId = Id("php"), Name = "PHP", Version = "8.6.1", Installed = ["8.6.1", "8.5.9"] } : null,
        });
        services.AddSingleton<IProjectProcesses>(new FakeProjectProcesses
        {
            Processes = filled
                ?
                [
                    new ProjectProcess { Id = ProjectProcess.App, Command = "npm run dev", IsOn = true, IsRunning = true },
                    new ProjectProcess { Id = "own-1", Name = "queue", Command = "php artisan queue:work", IsOn = false },
                ]
                : [],
        });
    }

    private static void AddTheRest(ServiceCollection services, bool filled, InstallationRecord store)
    {
        var databases = new FakeDatabases();
        var connections = new FakeDatabaseConnections();
        var backups = new FakeDatabaseBackups();
        var dumps = new FakeDumps { IsOn = filled };
        var tools = new FakeWebTools();

        if (filled)
        {
            var server = databases.Add(store.PackageId, store.Version, running: true, "shop", "blog");
            databases.Servers[0] = server with
            {
                Declared = server.Declared with { Import = new DeclaredDatabaseImport { Program = new DatabaseCommand("client.exe", ["{database}"]) } },
            };
            databases.Kinds.AddRange([new DatabaseKind(store.PackageId, "MySQL", 3306, "root"), new DatabaseKind(Id("postgresql"), "PostgreSQL", 5432, "postgres") { IsInstalled = false },
                new DatabaseKind(Id("sqlserver"), "SQL Server", 1433, string.Empty) { IsOutside = true },
                new DatabaseKind(Id("mongodb"), "MongoDB", 27017, string.Empty) { IsInstalled = false, Needs = Id("mongodb-tools"), Programs = "MongoDB Database Tools", OffersEncryption = true }]);

            foreach (var (name, answers) in new[] { ("Shop online", true), ("Office", false) })
            {
                var connection = new DatabaseConnection
                {
                    PackageId = store.PackageId, Id = $"connection-{answers}", IsAdded = true, Name = name, Host = "db.example.com", Port = 3306, User = "shop", Password = "x",
                };
                connections.Kept.Add(connection);
                databases.Add(connection, answers, "orders");
            }

            var documents = databases.Add(Id("mongodb"), "8.0.40", running: true, "app");
            databases.Servers[^1] = documents with { Name = "MongoDB", HasPrograms = false, Declared = documents.Declared with { User = string.Empty, MakesItself = true } };

            backups.Backups.Add(new DatabaseBackup
            {
                PackageId = store.PackageId, Version = store.Version, Database = "shop", TakenAt = DateTimeOffset.UnixEpoch,
                Reason = BackupReason.Scheduled, SizeInBytes = 4096, File = "old",
            });
            dumps.Catch(FakeDumps.Dump("array(1)", label: "user"), FakeDumps.Dump("2", ended: true));
            tools.Pages.Add(Id("mailpit"));
            tools.Installed[store.PackageId] = [new WebTool(Id("adminer"), "Adminer")];
        }

        services.AddSingleton<IDatabases>(databases);
        services.AddSingleton<IDatabaseConnections>(connections);
        services.AddSingleton<IDatabaseBackups>(backups);
        services.AddSingleton<IDumps>(dumps);
        services.AddSingleton<IWebTools>(tools);
        services.AddSingleton<ISuppliedServiceControl>(new FakeSuppliedServiceControl());
        services.AddSingleton<IServiceUses>(new FakeServiceUses());
        services.AddSingleton<IRepairOperations>(new FakeRepairOperations());
        services.AddSingleton<IDiagnosticsHistory>(new FakeDiagnosticsHistory());
        services.AddSingleton<IDownloads>(new Transfers(filled));
        services.AddSingleton<ILogFiles>(new Logs());
        services.AddSingleton<IApplicationUpdater>(new Updater(filled));
        services.AddSingleton<IWindowsPreferences>(new FakeWindowsPreferences());
        services.AddSingleton<IStartWithWindows>(new FakeStartWithWindows());
        services.AddSingleton<ILocalHttps>(new FakeLocalHttps { IsOn = filled });
        services.AddSingleton<IUserPathRegistry>(new FakeUserPathRegistry());
        services.AddSingleton<IMachinePathRegistry>(new FakeMachinePathRegistry());
        services.AddSingleton<IPortProbe>(new FakePortProbe());
        services.AddSingleton<IProviderReleases>(new FakeProviderReleases());
        services.AddSingleton<IDeclaredRuntimeAddressSource>(new FakeDeclaredRuntimeAddressSource());
        services.AddSingleton<IRuntimeAddresses>(new Runtimes());
        services.AddSingleton<IPackageModules>(new Modules(filled));
        services.AddSingleton<IUserSettingsFiles>(new SettingsFiles());
        services.AddSingleton<IProjectUpdates>(new FakeProjectUpdates());
        services.AddSingleton<IApplicationSettingsService>(new FakeApplicationSettingsService { Current = new ApplicationSettings { ShowAdvanced = filled } });
        services.AddSingleton<IDiskUsageReporter>(new FakeDiskUsageReporter()
            .Answer(DiskArea.InstalledPackages, OperationResult<long>.Success(1_500_000_000))
            .Answer(DiskArea.RetrievedArtifacts, OperationResult<long>.Success(0)));

        var fixes = new FakeFixes
        {
            Installs = true,
            Explanation = new ServiceFailure
            {
                Name = "MySQL 8.4.11", Said = "unknown variable 'max_conections=200'.", Log = @"C:\logs\mysql.log", SettingsFile = @"D:\packages\mysql\8.4.11\my.ini",
            },
        };
        fixes.Fixable.UnionWith([ProblemCodes.ServiceStartFailed, ProblemCodes.ServiceRequirementNotRunning, ProblemCodes.ServicePortInUse]);
        services.AddSingleton<IFixes>(fixes);
        services.AddSingleton<IDialogService>(new FakeDialogService { ConfirmResult = true, PickedFile = @"D:\from a client\client-shop-2026-12-24.sql.gz" });
        services.AddSingleton<ITerminalService>(new FakeTerminalService());

        services.AddSingleton<IHealthMonitor>(new FakeHealthMonitor
        {
            Findings = filled
                ?
                [
                    new DiagnosticFinding
                    {
                        Category = DiagnosticCategory.MissingPackage, Code = ProblemCodes.DiagnosticInstallationFilesMissing, Severity = ProblemSeverity.Error,
                        Component = "mysql", Repair = new RecommendedRepair { Action = RepairAction.RepairInstallation, Target = "mysql", Version = store.Version },
                    },
                    new DiagnosticFinding
                    {
                        Category = DiagnosticCategory.PortConflict, Code = ProblemCodes.DiagnosticPortInUse, Severity = ProblemSeverity.Warning, Component = "nginx:80",
                    },
                ]
                : [],
        });
    }

    private sealed class Transfers(bool filled) : IDownloads
    {
        private const long Megabyte = 1024 * 1024;

        public event EventHandler? Changed
        {
            add { }
            remove { }
        }

        public event EventHandler<DownloadRecord>? Ended
        {
            add { }
            remove { }
        }

        public IReadOnlyList<DownloadState> Current { get; } = filled
            ?
            [
                new DownloadState
                {
                    Id = Guid.NewGuid(), Subject = new DownloadSubject("PHP", "8.6.2", Id("php")), Address = new Uri("https://example.test/files/php.zip"),
                    StartedAt = DateTimeOffset.UnixEpoch, BytesReceived = 30 * Megabyte, TotalBytes = 120 * Megabyte, Rate = Megabyte,
                    Rates = [Megabyte, 2 * Megabyte, Megabyte], AverageRate = Megabyte, HighestRate = 2 * Megabyte,
                },
            ]
            : [];

        public IDownload Begin(DownloadSubject subject, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public void Stop(Guid id)
        {
        }

        public void Pause(Guid id)
        {
        }

        public void Resume(Guid id)
        {
        }

        public Task<OperationResult<IReadOnlyList<DownloadRecord>>> EarlierAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(OperationResult<IReadOnlyList<DownloadRecord>>.Success(filled ? [Earlier(DownloadOutcome.Completed), Earlier(DownloadOutcome.Failed)] : []));

        public Task<OperationResult> ForgetAsync(CancellationToken cancellationToken = default) => Task.FromResult(OperationResult.Success());

        private static DownloadRecord Earlier(DownloadOutcome outcome) => new()
        {
            Id = Guid.NewGuid(), Subject = new DownloadSubject("MySQL", "8.4.11", Id("mysql")), Address = new Uri("https://example.test/files/mysql.zip"),
            StartedAt = DateTimeOffset.UnixEpoch, Took = TimeSpan.FromSeconds(4), BytesReceived = 4 * Megabyte, TotalBytes = 8 * Megabyte,
            Outcome = outcome, ProblemCode = outcome == DownloadOutcome.Failed ? ProblemCodes.RepositoryRetrievalFailed : null,
        };
    }

    /// <summary>Nothing is installed by a test that looks at pages. What would be is said.</summary>
    private sealed class Installer : IPackageInstaller
    {
        private static readonly Dictionary<string, (string Name, long Bytes)> Known = new()
        {
            ["php"] = ("PHP 8.6.1", 33_000_000), ["nginx"] = ("nginx 1.31.3", 2_000_000), ["composer"] = ("Composer 2.9.1", 3_000_000), ["mariadb"] = ("MariaDB 11.8.4", 92_000_000),
        };

        public Task<OperationResult<IReadOnlyList<ApprovalItem>>> PreviewAsync(IReadOnlyList<WantedPackage> wanted, CancellationToken cancellationToken = default) =>
            Task.FromResult(OperationResult<IReadOnlyList<ApprovalItem>>.Success(
                [.. wanted.Select(package => Known[package.PackageId.Value]).Select(known => new ApprovalItem(
                    known.Name,
                    new ApprovalRequest
                    {
                        OperationCode = "PackageInstall", Component = known.Name, Effects = [new ApprovalEffect { Kind = ApprovalEffectKind.Create, Target = @"C:\packages" }],
                    },
                    known.Bytes))]));

        public Task<OperationResult<IReadOnlyList<InstallationRecord>>> InstallAsync(
            IReadOnlyList<WantedPackage> wanted, IProgress<InstallProgress>? progress = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    /// <summary>A site whose first page is an error the first time it is asked for, and then answers.</summary>
    private sealed class Site : ISiteCheck
    {
        private int _asked;

        public Task<SiteFinding?> CheckAsync(ProjectId projectId, CancellationToken cancellationToken = default) => Task.FromResult<SiteFinding?>(
            Interlocked.Increment(ref _asked) == 1
                ? new SiteFinding
                {
                    State = SiteState.Fails, Status = 500, Milliseconds = 310, File = @"app\Models\Order.php", Line = 42,
                    Message = "SQLSTATE[42S02]: Base table or view not found: 1146 Table 'shop.orders' doesn't exist", Remedy = new SiteRemedy.MakeTables(),
                }
                : new SiteFinding { State = SiteState.Answers, Status = 200, Milliseconds = 120 });
    }

    /// <summary>One project that came from elsewhere and lacks something of every kind. The others lack nothing.</summary>
    private sealed class Preparation(ProjectId lacking) : IProjectPreparation
    {
        public void Forget()
        {
        }

        public Task<OperationResult> MakeTablesAsync(
            ProjectId projectId, IProgress<BlueprintProgress>? progress = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<IReadOnlyList<WantedPackage>> PackagesAsync(ProjectId projectId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<WantedPackage>>([]);

        public Task<ProjectReadiness> LookAsync(ProjectId projectId, CancellationToken cancellationToken = default) => Task.FromResult(new ProjectReadiness
        {
            IsKnown = true,
            Needs = projectId != lacking ? [] :
            [
                new ProjectNeed(ProjectNeedKind.Package, "Composer"),
                new ProjectNeed(ProjectNeedKind.Folder, "vendor"),
                new ProjectNeed(ProjectNeedKind.Program, "pnpm", CanBeBrought: false, "npm install -g pnpm"),
                new ProjectNeed(ProjectNeedKind.Settings, ".env", Detail: ".env.example"),
                new ProjectNeed(ProjectNeedKind.Database, "blog"),
            ],
        });

        public Task<OperationResult<BlueprintOutcome>> PrepareAsync(
            ProjectId projectId, IProgress<BlueprintProgress>? progress = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    /// <summary>One project whose log has a stack trace in it, and one whose settings keep it from being written.</summary>
    private sealed class ProjectLogs(ProjectId writing, ProjectId silent) : IProjectLogs
    {
        public Task<IReadOnlyList<ProjectLog>> OfAsync(Project project, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<ProjectLog>>(
            project.Id == writing ? [new ProjectLog { Name = "storage/logs/laravel.log", Set = "laravel", Path = Logs.WithTrace }]
            : project.Id == silent
                ? [new ProjectLog
                {
                    Name = "wp-content/debug.log", Set = "debug", Path = @"C:\projects\blog\wp-content", State = ProjectLogState.Off,
                    Off = ["WP_DEBUG", "WP_DEBUG_LOG"], SetIn = "wp-config.php",
                }]
            : []);

        public Task<OperationResult> TurnOnAsync(Project project, CancellationToken cancellationToken = default) => Task.FromResult(OperationResult.Success());
    }

    private sealed class Logs : ILogFiles
    {
        internal const string WithTrace = @"C:\projects\shop\storage\logs\laravel.log";

        private static readonly string[] Written = ["starting", "[warning] this is old", "[error] port 80 is taken"];

        private static readonly string[] Trace =
        [
            "[2026-12-24 07:00:00] local.ERROR: Class \"Redis\" not found {\"exception\":\"[object] (Error(code: 0): Class \\\"Redis\\\" not found at C:\\\\projects\\\\shop\\\\app\\\\Cart.php:12)",
            "[stacktrace]",
            "#0 C:\\projects\\shop\\routes\\web.php(20): App\\Cart->total()",
            "#1 {main}",
            "\"}",
            "[2026-12-24 07:00:05] local.INFO: an order came in",
        ];

        public Task<IReadOnlyList<LogFile>> OfAsync(InstallationRecord record, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<LogFile>>([new LogFile(LogKind.Errors, $@"C:\logs\{record.PackageId.Value}-{record.Version}.log")]);

        public LogFile OfService(ServiceName name) => new(LogKind.Service, $@"C:\logs\{name.Value}.log");

        public Task<LogFile?> OwnAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<LogFile?>(new LogFile(LogKind.Service, @"C:\logs\devserver.log"));

        public LogStamp? StampOf(string path) => new LogStamp(1, default);

        public Task<LogTail?> ReadAsync(string path, long from = 0, CancellationToken cancellationToken = default) =>
            Task.FromResult<LogTail?>(new LogTail(path == WithTrace ? Trace : Written, false, new LogStamp(1, default), 1, false, false));
    }

    private sealed class Updater(bool filled) : IApplicationUpdater
    {
        public Task<OperationResult<ApplicationUpdate?>> CheckAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(OperationResult<ApplicationUpdate?>.Success(
                filled ? new ApplicationUpdate { Version = new Version(9, 0, 0), Page = new Uri("https://example.test/") } : null));

        public Task<OperationResult> InstallAsync(ApplicationUpdate update, IProgress<double>? progress = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class Runtimes : IRuntimeAddresses
    {
        public Task<IReadOnlyList<RuntimeAddress>> ForAsync(PackageId package, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<RuntimeAddress>>([]);
    }

    private sealed class Modules(bool filled) : IPackageModules
    {
        public Task<PackageModules?> ReadAsync(InstallationRecord record, CancellationToken cancellationToken = default) =>
            Task.FromResult(filled
                ? new PackageModules("extensions", [new PackageModule { Name = "curl", IsPresent = true }, new PackageModule { Name = "redis", IsPresent = false }])
                : null);
    }

    private sealed class SettingsFiles : IUserSettingsFiles
    {
        public IReadOnlyList<string> Among(IReadOnlyList<string> files) => files;
    }
}
