using System.Globalization;
using DevServer.Core.Abstractions;
using DevServer.Core.Capabilities;
using DevServer.Core.Domain;
using DevServer.Core.Modules.PackageManager;
using DevServer.Core.Modules.ServiceManager;
using DevServer.Core.Results;
using DevServer.Tests.Support;
using Xunit;

namespace DevServer.Tests.Capabilities;

/// <summary>Which one thing is offered for a problem, and what it does (CR-68).</summary>
public sealed class ProblemFixesTests
{
    private static readonly PackageId Store = Id("store");
    private static readonly PackageId Runtime = Id("runtime");
    private static readonly PackageId Web = Id("web");

    private readonly Dictionary<PackageId, IReadOnlyList<InstallationRecord>> _installed = [];
    private readonly FakePackageConfigurationStore _configuration = new();
    private readonly FakeServiceOperations _services = new() { Startable = true };
    private readonly FakePackageOperationPlanner _planner = new();
    private readonly FakePackageOperations _packages = new();
    private readonly FakeProjectEnvironmentSetup _setup = new();
    private readonly Settings _settings = new();
    private readonly Installer _installer = new();
    private readonly HashSet<int> _busy = [];

    private static PackageId Id(string value) => PackageId.TryCreate(value, out var id) ? id.Value : default;

    private ProblemFixes Fixes()
    {
        var catalog = new FakePackageIndexSource
        {
            Packages =
            [
                FakePackageIndexSource.Summary("store", PackageType.DatabaseServer) with { Name = "Store" },
                FakePackageIndexSource.Summary("runtime", PackageType.Runtime) with { Name = "Runtime" },
                FakePackageIndexSource.Summary("web", PackageType.WebServer) with { Name = "Web" },
            ],
        };
        var installed = new InstalledServices(catalog, new FakeVersionManager { Installed = _installed }, _configuration);

        return new ProblemFixes(
            catalog, installed, new Listening(), new Needs(), _services, _packages, _planner, _installer, _setup, _settings,
            new FreePorts(installed, new FakeDeclaredValueSource(), new FakePortProbe { InUse = _busy }), new Modules());
    }

    private ServiceSubject Install(PackageId id, string version, int port, bool running = false, string? data = null, params (string Name, string Value)[] more)
    {
        var record = FakeVersionManager.Record(id, version) with { DataDirectory = data };
        _installed[id] = [.. _installed.GetValueOrDefault(id) ?? [], record];

        var values = more.Append(("port", port.ToString(CultureInfo.InvariantCulture))).ToDictionary(value => value.Item1, value => value.Item2);
        _configuration.With(new PackageConfiguration { PackageId = id, Version = version, DeclarationRevision = "1", Values = values }, record.InstallRoot);
        _services.Declaring(record, running ? ServiceRunState.Running : ServiceRunState.Stopped);

        return new ServiceSubject { Installation = record, ConfigurationValues = values };
    }

    private static Problem About(string code, ServiceSubject subject) =>
        Problem.Error(code, ServiceName.Derive(subject.Installation.PackageId, subject.Installation.Version).Value);

    [Fact]
    public async Task A_taken_port_is_replaced_by_one_nothing_uses_or_is_set_to_use()
    {
        var store = Install(Store, "1", 3000);
        Install(Runtime, "8", 3001);
        _busy.UnionWith([3000, 3002]);

        var fix = await Fixes().FindAsync([About(ProblemCodes.ServicePortInUse, store)], new ProblemContext());

        var change = Assert.IsType<ProblemFix.ChangePort>(fix);
        Assert.Equal(("Store 1", 3000, 3003), (change.Name, change.From, change.To));

        // Below 1024 every number is some other service's.
        var web = Install(Web, "1", 80);
        _busy.Add(80);
        Assert.Equal(8080, Assert.IsType<ProblemFix.ChangePort>(await Fixes().FindAsync([About(ProblemCodes.ServicePortInUse, web)], new ProblemContext())).To);
    }

    [Fact]
    public async Task The_new_port_is_not_its_own_other_one()
    {
        var store = Install(Store, "1", 9001, running: false, data: null, ("filesPort", "9002"));
        _busy.Add(9001);

        var fix = await Fixes().FindAsync([About(ProblemCodes.ServicePortInUse, store)], new ProblemContext());

        Assert.Equal(9003, Assert.IsType<ProblemFix.ChangePort>(fix).To);
    }

    [Fact]
    public async Task Everything_that_was_told_the_old_port_is_told_the_new_one()
    {
        var runtime = Install(Runtime, "8", 9000);
        Install(Web, "1", 80, running: true, data: null, ("runtimeAddress", "127.0.0.1:9000"), ("root", @"D:\www"));
        Install(Web, "2", 81, running: false, data: null, ("runtimeAddress", "127.0.0.1:9001"));

        var result = await Fixes().ApplyAsync(new ProblemFix.ChangePort(runtime, "Runtime 8", 9000, 9005));

        Assert.True(result.IsSuccess);
        Assert.Equal(2, _planner.Repairs.Count);
        Assert.All(_planner.Repairs, repair => Assert.True(repair.SettingsOnly));
        Assert.Equal("9005", _planner.Repairs[0].SuppliedValues["port"]);
        Assert.Equal("127.0.0.1:9005", _planner.Repairs[1].SuppliedValues["runtimeAddress"]);
        Assert.Equal(@"D:\www", _planner.Repairs[1].SuppliedValues["root"]);
        Assert.Equal(["restart:web"], _services.Operations.Where(operation => operation.Contains("web", StringComparison.Ordinal)).Select(operation => operation.Split('|', '@')[0]));
        Assert.Equal((Runtime, 9000, 9005), _settings.Moved);
    }

    [Fact]
    public async Task Stopping_once_the_port_has_moved_still_tells_everything_the_new_one()
    {
        var runtime = Install(Runtime, "8", 9000);
        Install(Web, "1", 80, running: true, data: null, ("runtimeAddress", "127.0.0.1:9000"));
        using var stop = new CancellationTokenSource();
        _packages.OnRepair = stop.Cancel;

        var result = await Fixes().ApplyAsync(new ProblemFix.ChangePort(runtime, "Runtime 8", 9000, 9005), cancellationToken: stop.Token);

        Assert.True(result.IsSuccess);
        Assert.Equal("127.0.0.1:9005", _planner.Repairs[1].SuppliedValues["runtimeAddress"]);
        Assert.Contains("restart:web", _services.Operations);
        Assert.Equal((Runtime, 9000, 9005), _settings.Moved);
    }

    [Fact]
    public async Task Stopping_a_repair_that_had_already_worked_does_not_leave_the_server_down()
    {
        var store = Install(Store, "1", 3000, running: true);
        using var stop = new CancellationTokenSource();
        _packages.OnRepair = stop.Cancel;

        var result = await Fixes().ApplyAsync(new ProblemFix.Repair(store, "Store 1", SettingsOnly: true), cancellationToken: stop.Token);

        Assert.True(result.IsSuccess);
        Assert.Contains("restart:store", _services.Operations);
    }

    [Fact]
    public async Task Another_version_on_the_same_data_is_stopped_because_a_second_port_would_not_help()
    {
        var older = Install(Store, "1", 3000, running: false, data: @"D:\data");
        Install(Store, "2", 3000, running: true, data: @"D:\data");
        _busy.Add(3000);

        var fix = await Fixes().FindAsync([About(ProblemCodes.ServicePortInUse, older)], new ProblemContext());

        Assert.Equal("Store 2", Assert.IsType<ProblemFix.StopOther>(fix).Name);
        Assert.True((await Fixes().ApplyAsync(fix!)).IsSuccess);
        Assert.Equal("2", Assert.Single(_services.Stops).Installation.Version);
    }

    [Fact]
    public async Task What_a_running_service_lacks_is_started_and_it_is_the_one_it_talks_to()
    {
        Install(Runtime, "9", 9001);
        Install(Runtime, "8", 9000);
        var web = Install(Web, "1", 80, running: true, data: null, ("runtimeAddress", "127.0.0.1:9000"));

        var fix = await Fixes().FindAsync([About(ProblemCodes.ServiceRequirementNotRunning, web)], new ProblemContext());

        Assert.Equal("Runtime 8", Assert.IsType<ProblemFix.StartOther>(fix).Name);
        Assert.True((await Fixes().ApplyAsync(fix!)).IsSuccess);
        Assert.Equal("8", Assert.Single(_services.Starts).Subject.Installation.Version);
    }

    [Theory]
    [InlineData(ProblemCodes.ServiceTerminatedUnexpectedly, false)]
    [InlineData(ProblemCodes.ServiceNotReady, false)]
    [InlineData(ProblemCodes.DatabaseProgramMissing, false)]
    [InlineData(ProblemCodes.SitesNotIncluded, true)]
    public async Task A_service_that_will_not_start_is_repaired(string code, bool settingsOnly)
    {
        var store = Install(Store, "1", 3000);

        var fix = await Fixes().FindAsync([Problem.Warning("something.else"), new Problem { Code = code, Severity = ProblemSeverity.Error }], new ProblemContext { Service = store });

        var repair = Assert.IsType<ProblemFix.Repair>(fix);
        Assert.Equal(("Store 1", settingsOnly), (repair.Name, repair.SettingsOnly));

        await Fixes().ApplyAsync(repair);
        Assert.Equal(settingsOnly, Assert.Single(_planner.Repairs).SettingsOnly);
        Assert.Equal("3000", _planner.Repairs[0].SuppliedValues["port"]);
    }

    [Fact]
    public async Task Diagnostics_names_a_package_and_a_port()
    {
        Install(Store, "1", 3000, running: true);
        Install(Store, "2", 3001);

        var port = await Fixes().FindAsync([Problem.Warning(ProblemCodes.DiagnosticPortInUse, "store:3001")], new ProblemContext());
        Assert.Equal("Store 2", Assert.IsType<ProblemFix.ChangePort>(port).Name);

        var ended = await Fixes().FindAsync([Problem.Warning(ProblemCodes.DiagnosticServiceTerminatedUnexpectedly, "store")], new ProblemContext());
        Assert.Equal("Store 2", Assert.IsType<ProblemFix.StartOther>(ended).Name);
    }

    [Fact]
    public async Task A_project_whose_environment_is_gone_gets_one_of_what_is_there()
    {
        var project = ProjectId.New();

        var fix = await Fixes().FindAsync([Problem.Error(ProblemCodes.EnvironmentPackageNotInstalled)], new ProblemContext { Project = project });

        Assert.Equal(project, Assert.IsType<ProblemFix.ChooseEnvironment>(fix).Project);
        Assert.True((await Fixes().ApplyAsync(fix!)).IsSuccess);
        Assert.Equal([project], _setup.Asked);

        _setup.Outcome = new ProjectEnvironmentOutcome { Missing = [["Runtime"]] };
        Assert.False((await Fixes().ApplyAsync(fix!)).IsSuccess);
    }

    [Fact]
    public async Task What_is_missing_is_installed_the_first_of_each_group()
    {
        var fix = Assert.IsType<ProblemFix.Install>(await Fixes().InstallingAsync([["Runtime"], ["Web", "Store"]]));

        Assert.Equal(["Runtime", "Web"], fix.Names);
        Assert.True((await Fixes().ApplyAsync(fix)).IsSuccess);
        Assert.Equal([new WantedPackage(Runtime), new WantedPackage(Web)], _installer.Wanted);
        Assert.Null(await Fixes().InstallingAsync([["Nobody knows this"]]));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_module_is_switched_on_beside_the_others_and_what_runs_is_started_again(bool runs)
    {
        var subject = Install(Runtime, "1", 9000, running: runs, more: ("modules", "one,two"));

        Assert.True((await Fixes().ApplyAsync(new ProblemFix.TurnOnModule(subject, "Runtime 1", "three", IsFetched: true))).IsSuccess);

        var written = Assert.Single(_planner.Repairs);
        Assert.Equal(("one,two,three", "9000", true), (written.SuppliedValues["modules"], written.SuppliedValues["port"], written.SettingsOnly));
        Assert.Equal(["three"], written.ModulesToFetch);
        Assert.Equal(runs ? ["restart:runtime"] : [], _services.Operations);

        // It was switched on in the meantime.
        Assert.True((await Fixes().ApplyAsync(new ProblemFix.TurnOnModule(subject, "Runtime 1", "TWO", IsFetched: false))).IsSuccess);
        Assert.Single(_planner.Repairs);
    }

    private sealed class Modules : IPackageModules
    {
        public Task<PackageModules?> ReadAsync(InstallationRecord record, CancellationToken cancellationToken = default) =>
            Task.FromResult<PackageModules?>(new PackageModules("modules", []));
    }

    [Theory]
    [InlineData(ProblemCodes.DatabaseCommandFailed)]
    [InlineData(ProblemCodes.ProjectFolderTaken)]
    [InlineData(ProblemCodes.EnvironmentPackageNotInstalled)]
    public async Task Nothing_is_offered_where_nothing_would_help(string code)
    {
        Install(Store, "1", 3000);

        Assert.Null(await Fixes().FindAsync([Problem.Error(code, "store")], new ProblemContext()));
    }

    private sealed class Listening : IServiceEndpointSource
    {
        public IReadOnlyList<DeclaredEndpoint> Endpoints(PackageId packageId, IReadOnlyDictionary<string, string> configurationValues) =>
            configurationValues.TryGetValue("port", out var port)
                ? [new DeclaredEndpoint { Port = int.Parse(port, CultureInfo.InvariantCulture), ServiceLabel = "service" }]
                : [];
    }

    private sealed class Needs : IDeclaredDependencySource
    {
        public OperationResult<DeclaredDependencies> Own(PackageId packageId) => OperationResult<DeclaredDependencies>.Success(new DeclaredDependencies
        {
            Requires = packageId == Web ? [new PackageRequirement { PackageId = Runtime, Minimum = "8" }] : [],
            ConflictsWith = [],
        });
    }

    private sealed class Settings : IProjectSettings
    {
        public (PackageId, int, int) Moved { get; private set; }

        public Task<OperationResult> WriteAsync(ProjectId projectId, ProjectDatabase? database, ProjectSettingsUse use, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<OperationResult> MovePortAsync(PackageId package, int from, int to, CancellationToken cancellationToken = default)
        {
            Moved = (package, from, to);
            return Task.FromResult(OperationResult.Success());
        }
    }

    private sealed class Installer : IPackageInstaller
    {
        public Task<OperationResult<IReadOnlyList<ApprovalItem>>> PreviewAsync(
            IReadOnlyList<WantedPackage> wanted, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public IReadOnlyList<WantedPackage> Wanted { get; private set; } = [];

        public Task<OperationResult<IReadOnlyList<InstallationRecord>>> InstallAsync(
            IReadOnlyList<WantedPackage> wanted, IProgress<InstallProgress>? progress = null, CancellationToken cancellationToken = default)
        {
            Wanted = wanted;
            return Task.FromResult(OperationResult<IReadOnlyList<InstallationRecord>>.Success([]));
        }
    }
}
