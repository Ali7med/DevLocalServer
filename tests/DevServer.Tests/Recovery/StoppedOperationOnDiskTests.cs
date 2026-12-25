using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.PackageManager;
using DevServer.Core.Modules.PackageManager.Workflow;
using DevServer.Core.Modules.VersionManager.Workflow;
using DevServer.Core.Results;
using DevServer.Infrastructure.DependencyInjection;
using DevServer.Infrastructure.Discovery;
using DevServer.Tests.ServiceHost;
using DevServer.Tests.Support;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DevServer.Tests.Recovery;

/// <summary>
/// Stop, with everything it has to get past being the real thing: the restore point on disk, the
/// history and the record in SQLite, the deletion of real files and a server that really runs.
/// </summary>
[Collection(OperationalStoreCollection.Name)]
public sealed class StoppedOperationOnDiskTests : IAsyncLifetime
{
    private const string Edited = "; the developer's own edit\nport = 9000\n";

    private static readonly PackageId Package = PackageId.TryCreate("sample", out var id) ? id.Value : default;
    private static readonly ServiceName Name = ServiceName.Derive(Package, "1.0.0");

    private readonly CancellationTokenSource _stop = new();
    private readonly TemporaryDirectory _directory = new();
    private readonly ServiceProvider _services;
    private readonly UserServiceRegistry _registry;
    private readonly InstallationRecord _record;
    private readonly string _settings;

    public StoppedOperationOnDiskTests()
    {
        var paths = new TestAppPaths(_directory);
        paths.EnsureDirectories();

        var services = new ServiceCollection();
        services.AddSingleton<IAppPaths>(paths);
        services.AddLogging();
        services.AddInfrastructure();
        _services = services.BuildServiceProvider();

        _registry = new UserServiceRegistry(
            paths, Get<IJsonFileStore>(), Get<IInstalledPackageStore>(), NullLogger<UserServiceRegistry>.Instance, UserServiceRegistryTests.Host());

        var root = Path.Combine(paths.PackagesDirectory, "sample", "1.0.0");
        Directory.CreateDirectory(root);
        _settings = Path.Combine(root, "server.ini");
        File.WriteAllText(_settings, Edited);
        File.WriteAllText(Path.Combine(root, "server.exe"), "the program");

        _record = new InstallationRecord
        {
            PackageId = Package,
            Version = "1.0.0",
            InstallRoot = root,
            DeclarationRevision = "1",
            InstalledAt = DateTimeOffset.UnixEpoch,

            // Listed, because that is where the deletion looks at the token.
            CreatedPaths = [Path.Combine(root, "server.exe")],
        };
    }

    public async Task InitializeAsync()
    {
        Assert.True((await Get<IOperationalStore>().InitializeAsync()).IsSuccess);
        Assert.True((await Get<IInstalledPackageStore>().AddAsync(_record)).IsSuccess);
        Assert.True((await _registry.RegisterAsync(new ServiceRegistration
        {
            Name = Name,
            DisplayName = "Sample",
            StartType = ServiceStartType.Manual,
            Account = ServiceAccount.LocalSystem,
            Executable = Path.Combine(Environment.SystemDirectory, "waitfor.exe"),
            Arguments = ["/T", "600", "DevServerTest" + Guid.NewGuid().ToString("N")],
            WorkingDirectory = _directory.Path,
        })).IsSuccess);
        Assert.True((await _registry.StartAsync(Name)).IsSuccess);
    }

    public async Task DisposeAsync()
    {
        await _registry.StopAsync(Name);
        await _services.DisposeAsync();
        SqliteConnection.ClearAllPools();
        _directory.Dispose();
        _stop.Dispose();
    }

    private T Get<T>()
        where T : notnull => _services.GetRequiredService<T>();

    private IPackageOperations Build(IStepExecutor? executor = null, bool stops = true)
    {
        var installed = Get<IInstalledPackageStore>();

        return new PackageManagerModule(
            executor ?? new FakeStepExecutor(),
            FakeApprovalService.Approving(),
            new FakeEnvironmentProbe(),
            Get<IRestorePointService>(),
            Get<IOperationHistory>(),
            stops ? new StoppingRemover(Get<IInstallationRemover>(), _stop) : Get<IInstallationRemover>(),
            Get<IInstallationVerifier>(),
            new FakeRepositoryOperations(),
            new FakeStepPlanResolver(),
            Get<IPackageConfigurationStore>(),
            installed,
            new VersionManagerModule(installed, new FakeDeclaredRequirementSource(), new FakeUserPathRegistry()),
            new FakeUserPathRegistry(),
            new FakeDeclaredServiceSource().Declaring(Package),
            new FakeDeclaredDependencySource(),
            _registry,
            new TestClock(),
            NullLogger<PackageManagerModule>.Instance);
    }

    private async Task<OperationHistoryEntry> RecordedAsync() =>
        Assert.Single((await Get<IOperationHistory>().QueryAsync(new OperationHistoryQuery())).Value!);

    [Fact]
    public async Task Stop_during_a_repair_puts_the_users_file_back_records_it_and_the_server_runs_again()
    {
        var executor = new FakeStepExecutor
        {
            OnExecuting = _ =>
            {
                // Half-way through: the running server is down and its file is overwritten.
                Assert.Equal(ServiceRunState.Stopped, _registry.Query(Name).State);
                File.WriteAllText(_settings, "half of it");
                _stop.Cancel();
            },
        };

        var report = await Build(executor).RepairAsync(
            new RepairRequest
            {
                InstallationRecord = _record,
                ConfigurationFiles = ["server.ini"],
                Steps = [new ResolvedStep { Kind = "extractArchive", Label = "1:extractArchive", Parameters = new Dictionary<string, string>(), ModifiesEnvironment = true }],
            },
            _stop.Token);

        Assert.True(report.Result.IsPartial);
        Assert.Equal(Edited, File.ReadAllText(_settings));
        Assert.Single(await Get<IInstalledPackageStore>().GetAllAsync());
        Assert.Empty(await Get<IRestorePointService>().ListAsync(Package));
        Assert.Equal(ServiceRunState.Running, _registry.Query(Name).State);

        var entry = await RecordedAsync();
        Assert.Equal((OperationOutcome.PartiallyCompleted, ProblemCodes.OperationStoppedPartway), (entry.Outcome, entry.ProblemCode));
    }

    [Fact]
    public async Task Stop_during_a_removal_leaves_neither_files_nor_a_record_of_them()
    {
        var report = await Build().RemoveAsync(new RemovalRequest { InstallationRecord = _record }, _stop.Token);

        Assert.True(_stop.IsCancellationRequested);
        Assert.True(report.Result.IsSuccess, string.Join("; ", report.Result.Problems.Select(problem => problem.Code)));
        Assert.False(Directory.Exists(_record.InstallRoot));
        Assert.Empty(await Get<IInstalledPackageStore>().GetAllAsync());
        Assert.Empty(await Get<IRestorePointService>().ListAsync(Package));
        Assert.False(_registry.Query(Name).IsRegistered);
        Assert.Equal(OperationOutcome.Succeeded, (await RecordedAsync()).Outcome);
    }

    /// <summary>The real deletion, with Stop pressed as it begins.</summary>
    [Fact]
    public async Task A_removal_a_file_in_use_stops_can_be_finished_later_and_the_server_is_still_known()
    {
        var inUse = Path.Combine(_record.InstallRoot, "server.log");
        await File.WriteAllTextAsync(inUse, "a line");

        await using (new FileStream(inUse, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var refused = await Build(stops: false).RemoveAsync(new RemovalRequest { InstallationRecord = _record });
            Assert.False(refused.Result.IsSuccess);
        }

        Assert.Single(await Get<IInstalledPackageStore>().GetAllAsync());
        Assert.Equal((true, ServiceRunState.Stopped), (_registry.Query(Name).IsRegistered, _registry.Query(Name).State));

        var removed = await Build(stops: false).RemoveAsync(new RemovalRequest { InstallationRecord = _record });
        Assert.True(removed.Result.IsSuccess);
        Assert.False(Directory.Exists(_record.InstallRoot));
        Assert.False(_registry.Query(Name).IsRegistered);
    }

    [Fact]
    public async Task Stop_while_a_first_installation_is_unpacked_leaves_no_folder_behind()
    {
        var packages = Path.Combine(_directory.Path, "others");
        var root = Path.Combine(packages, "sample", "2.0.0");
        var executor = new FakeStepExecutor
        {
            OnExecuting = _ =>
            {
                Directory.CreateDirectory(Path.Combine(root, "bin"));
                File.WriteAllText(Path.Combine(root, "bin", "server.exe"), "half of it");
                _stop.Cancel();
            },
        };

        var report = await Build(executor, stops: false).InstallAsync(
            new InstallRequest
            {
                PackageId = Package,
                Version = "2.0.0",
                Location = "https://example.invalid/sample.zip",
                IntegrityReference = "sample/2.0.0",
                PackagesRoot = packages,
                DeclarationRevision = "1",
                ConfigurationDefaults = new Dictionary<string, string>(),
                Plan = new StepPlan
                {
                    PackageId = Package,
                    Operation = "install",
                    DeclarationRevision = "1",
                    Steps = [new PlannedStep { Kind = "extractArchive", Label = "1:extractArchive", ModifiesEnvironment = true }],
                    Values = new Dictionary<string, string>(),
                },
            },
            cancellationToken: _stop.Token);

        Assert.True(report.Result.IsCancelled);
        Assert.Equal(root, report.InstalledRoot);
        Assert.False(Directory.Exists(root));
    }

    private sealed class StoppingRemover(IInstallationRemover inner, CancellationTokenSource stop) : IInstallationRemover
    {
        public bool HasRoot(InstallationRecord record) => inner.HasRoot(record);

        public Task<RemovalOutcome> DeleteAsync(InstallationRecord record, CancellationToken cancellationToken = default)
        {
            stop.Cancel();
            return inner.DeleteAsync(record, cancellationToken);
        }
    }
}
