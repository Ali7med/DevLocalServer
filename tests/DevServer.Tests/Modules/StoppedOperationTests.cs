using DevServer.Core.Abstractions;
using DevServer.Core.Capabilities;
using DevServer.Core.Domain;
using DevServer.Core.Modules.PackageManager;
using DevServer.Core.Modules.PackageManager.Workflow;
using DevServer.Core.Modules.VersionManager.Workflow;
using DevServer.Core.Results;
using DevServer.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DevServer.Tests.Modules;

/// <summary>
/// What Stop does and does not reach, and what a repair that did not succeed leaves of the service.
/// </summary>
/// <remarks>
/// The doubles answer a cancelled token the way what they stand for does. They used to ignore it,
/// and an undo that was cancelled together with the work it had to undo passed every test.
/// </remarks>
public sealed class StoppedOperationTests : IDisposable
{
    private const string OldPort = "9000";
    private const string NewPort = "9001";

    private static readonly PackageId Package = PackageId.TryCreate("sample", out var id) ? id.Value : default;
    private static readonly ServiceName Name = ServiceName.Derive(Package, "1.0.0");
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "sample", "1.0.0");

    private readonly CancellationTokenSource _stop = new();
    private readonly FakeRestorePointService _points = new();
    private readonly FakeOperationHistory _history = new();
    private readonly FakeInstalledPackageStore _store = new FakeInstalledPackageStore();
    private readonly FakeInstallationRemover _remover = new();
    private readonly FakeUserPathRegistry _userPath = new();
    private readonly FakePackageConfigurationStore _configuration = new();
    private readonly PackageActivity _activity = new();
    private FakeServiceRegistry _registry = new();

    public StoppedOperationTests()
    {
        _registry.Seed(Name, ServiceRunState.Running);
        _configuration.With(Saved(OldPort), Root);
    }

    public void Dispose() => _stop.Dispose();

    private static PackageConfiguration Saved(string port) => new()
    {
        PackageId = Package,
        Version = "1.0.0",
        Values = new Dictionary<string, string> { ["port"] = port },
        DeclarationRevision = "1",
    };

    private static InstallationRecord Record() => new()
    {
        PackageId = Package,
        Version = "1.0.0",
        InstallRoot = Root,
        DeclarationRevision = "1",
        InstalledAt = DateTimeOffset.UnixEpoch,
        CreatedPaths = [Path.Combine(Root, "server.exe")],
    };

    private static RepairRequest Repair(string kind = "renderTemplate", params string[] more) => new()
    {
        InstallationRecord = Record(),
        Plan = Plan("repair", [kind, .. more]),
        ConfigurationValues = new Dictionary<string, string> { ["port"] = NewPort },
        ConfigurationFiles = ["server.ini"],
    };

    private static StepPlan Plan(string operation, params string[] kinds) => new()
    {
        PackageId = Package,
        Operation = operation,
        DeclarationRevision = "1",
        Steps = [.. kinds.Select((kind, index) => new PlannedStep { Kind = kind, Label = $"{index + 1}:{kind}", ModifiesEnvironment = true })],
        Values = new Dictionary<string, string>(),
    };

    private IPackageOperations Build(
        FakeStepExecutor? executor = null,
        FakeRepositoryOperations? repository = null,
        FakeApprovalService? approval = null) =>
        new PackageManagerModule(
            executor ?? new FakeStepExecutor(),
            approval ?? FakeApprovalService.Approving(),
            new FakeEnvironmentProbe(),
            _points,
            _history,
            _remover,
            new FakeInstallationVerifier(),
            repository ?? new FakeRepositoryOperations(),
            new FakeStepPlanResolver(),
            _configuration,
            _store,
            new VersionManagerModule(_store, new FakeDeclaredRequirementSource(), _userPath),
            _userPath,
            new OnItsPort(),
            new FakeDeclaredDependencySource(),
            _registry,
            new TestClock(),
            NullLogger<PackageManagerModule>.Instance,
            _activity);

    private void AssertTheServiceIsAsItWas()
    {
        Assert.Equal(ServiceRunState.Running, _registry.Query(Name).State);

        // Never written again with the new port, and never taken away in between.
        Assert.Empty(_registry.Registrations);
        Assert.Empty(_registry.Deregistrations);
        Assert.Equal(OldPort, _configuration.ReadAsync(Package, "1.0.0", Root).Result.Value!.Values["port"]);
    }

    // ---- a repair, or settings that are saved ----

    [Fact]
    public async Task Stop_during_a_repair_puts_back_the_files_the_service_and_the_history()
    {
        var executor = new FakeStepExecutor { OnExecuting = _ => _stop.Cancel() };

        var report = await Build(executor).RepairAsync(Repair("extractArchive"), _stop.Token);

        // The program's files may be half replaced, which the user has to be told.
        Assert.True(report.Result.IsPartial);
        Assert.Contains(report.Result.Problems, problem => problem.Code == ProblemCodes.OperationStoppedPartway);
        Assert.Single(_points.RestoreAttempts);
        Assert.Empty(_points.Points);
        AssertTheServiceIsAsItWas();

        var entry = Assert.Single(_history.Entries);
        Assert.Equal(OperationOutcome.PartiallyCompleted, entry.Outcome);
        Assert.Equal(ProblemCodes.OperationStoppedPartway, entry.ProblemCode);
        Assert.Null(entry.RestorePointId);
    }

    [Fact]
    public async Task Settings_that_were_stopped_before_anything_was_written_are_simply_cancelled()
    {
        var executor = new FakeStepExecutor { OnExecuting = _ => _stop.Cancel() };

        var report = await Build(executor).RepairAsync(Repair(), _stop.Token);

        Assert.True(report.Result.IsCancelled);
        AssertTheServiceIsAsItWas();

        // The history has no word of its own for it, and this is the one that means the user said no.
        Assert.Equal(OperationOutcome.Declined, Assert.Single(_history.Entries).Outcome);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Settings_that_cannot_be_written_leave_the_server_running_with_the_old_ones(bool locksRoot)
    {
        _registry = new FakeServiceRegistry { LocksInstallRoot = locksRoot };
        _registry.Seed(Name, ServiceRunState.Running);

        var report = await Build(new FakeStepExecutor { FailAt = "1:renderTemplate" }).RepairAsync(Repair());

        Assert.False(report.Result.IsSuccess);
        Assert.Equal([Name.Value], _registry.Stops);
        Assert.Equal([Name.Value], _registry.Starts);
        Assert.Equal(ServiceRunState.Running, _registry.Query(Name).State);

        // Where the entry has to go to unlock the folder, it comes back as it was.
        Assert.Equal(locksRoot ? [OldPort] : [], _registry.Registrations.Select(registration => registration.Arguments[0]));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("1:renderTemplate")]
    public async Task A_server_is_held_for_as_long_as_the_repair_has_its_files_and_no_longer(string? failAt)
    {
        var during = false;
        var executor = new FakeStepExecutor { OnExecuting = _ => during = _activity.IsHeld(Name), FailAt = failAt };

        await Build(executor).RepairAsync(Repair());

        Assert.True(during);
        Assert.False(_activity.IsHeld(Name));
    }

    [Fact]
    public async Task A_server_that_was_not_running_is_not_started_by_a_repair_that_failed()
    {
        _registry.Seed(Name, ServiceRunState.Stopped);

        await Build(new FakeStepExecutor { FailAt = "1:renderTemplate" }).RepairAsync(Repair());

        Assert.True(_registry.Query(Name).IsRegistered);
        Assert.Empty(_registry.Starts);
    }

    [Fact]
    public async Task A_server_that_does_not_come_back_is_said()
    {
        _registry.StartFailure = Problem.Error(ProblemCodes.ServiceStartFailed, Name.Value);

        var report = await Build(new FakeStepExecutor { OnExecuting = _ => _stop.Cancel() }).RepairAsync(Repair(), _stop.Token);

        // Cancelled would be shown as nothing at all.
        Assert.False(report.Result.IsCancelled);
        Assert.Contains(report.Result.Problems, problem => problem.Code == ProblemCodes.ServiceStartFailed);
    }

    [Fact]
    public async Task A_repair_that_is_declined_or_has_nothing_to_work_with_does_not_touch_the_server()
    {
        await Build(approval: FakeApprovalService.Refusing()).RepairAsync(Repair());
        await Build(repository: new FakeRepositoryOperations { Fails = true }).RepairAsync(Repair() with { Artifact = Artifact });
        await Build(repository: new FakeRepositoryOperations { IsStopped = true }).RepairAsync(Repair() with { Artifact = Artifact });

        Assert.Empty(_registry.Stops);
        AssertTheServiceIsAsItWas();
        Assert.Equal(
            [OperationOutcome.Declined, OperationOutcome.Failed, OperationOutcome.Declined],
            _history.Entries.Select(entry => entry.Outcome));
    }

    [Fact]
    public async Task A_server_that_will_not_stop_is_left_alone_and_the_repair_says_so()
    {
        _registry.StopFailure = Problem.Error(ProblemCodes.ServiceStopFailed, Name.Value);
        var executor = new FakeStepExecutor();

        var report = await Build(executor).RepairAsync(Repair());

        Assert.False(report.Result.IsSuccess);
        Assert.Empty(executor.Executed);
        AssertTheServiceIsAsItWas();
    }

    [Fact]
    public async Task Settings_that_were_saved_are_what_the_service_is_started_with_from_then_on()
    {
        var report = await Build().RepairAsync(Repair());

        Assert.True(report.Result.IsSuccess);
        Assert.Equal(NewPort, Assert.Single(_registry.Registrations).Arguments[0]);
        Assert.Equal(NewPort, (await _configuration.ReadAsync(Package, "1.0.0", Root)).Value!.Values["port"]);
        Assert.Empty(_registry.Deregistrations);
    }

    [Fact]
    public async Task A_repair_that_is_given_no_settings_keeps_the_ones_the_service_has()
    {
        // The Repair Manager's own request carries none.
        await Build().RepairAsync(Repair() with { ConfigurationValues = new Dictionary<string, string>() });

        Assert.Equal(OldPort, Assert.Single(_registry.Registrations).Arguments[0]);
    }

    [Fact]
    public async Task Stop_when_the_last_file_is_written_finishes_the_repair()
    {
        var executor = new FakeStepExecutor { OnExecuted = _ => _stop.Cancel() };

        var report = await Build(executor).RepairAsync(Repair(), _stop.Token);

        Assert.True(report.Result.IsSuccess);
        Assert.Empty(report.Result.Problems);
        Assert.Equal(NewPort, Assert.Single(_registry.Registrations).Arguments[0]);
        Assert.Equal(OperationOutcome.Succeeded, Assert.Single(_history.Entries).Outcome);
        Assert.Empty(_points.Points);
    }

    // ---- a removal ----

    [Fact]
    public async Task Stop_during_the_deletion_finishes_the_removal()
    {
        await _store.AddAsync(Record());
        _userPath.Register(Root);
        _remover.OnDeleted = _stop.Cancel;

        var report = await Build().RemoveAsync(new RemovalRequest { InstallationRecord = Record() }, _stop.Token);

        Assert.True(report.Result.IsSuccess);
        Assert.Empty(await _store.GetAllAsync());
        Assert.Empty(_userPath.Entries);
        Assert.False(_registry.Query(Name).IsRegistered);
        Assert.Empty(_points.Points);
        Assert.Equal(OperationOutcome.Succeeded, Assert.Single(_history.Entries).Outcome);
    }

    [Fact]
    public async Task Stop_before_the_deletion_deletes_nothing_and_leaves_the_server_running()
    {
        await _store.AddAsync(Record());
        var executor = new FakeStepExecutor { OnExecuted = _ => _stop.Cancel() };
        var request = new RemovalRequest
        {
            InstallationRecord = Record(),
            Steps = [new ResolvedStep { Kind = "invoke", Label = "1:invoke", Parameters = new Dictionary<string, string>(), ModifiesEnvironment = true }],
        };

        var report = await Build(executor).RemoveAsync(request, _stop.Token);

        // Its own uninstaller has run, so it is not as if nothing had happened.
        Assert.True(report.Result.IsPartial);
        Assert.Equal(["derived"], report.Result.IncompleteSteps);
        Assert.Contains(report.Result.Problems, problem => problem.Code == ProblemCodes.OperationStoppedPartway);
        Assert.Empty(_remover.Deleted);
        Assert.Single(await _store.GetAllAsync());
        Assert.Empty(_registry.Stops);
        Assert.Single(_points.RestoreAttempts);
        Assert.Single(_history.Entries);
    }

    [Fact]
    public async Task Stop_before_there_is_a_restore_point_is_cancelled_and_recorded()
    {
        _stop.Cancel();

        var report = await Build().RemoveAsync(new RemovalRequest { InstallationRecord = Record() }, _stop.Token);

        Assert.True(report.Result.IsCancelled);
        Assert.Empty(_remover.Deleted);
        Assert.Equal(OperationOutcome.Declined, Assert.Single(_history.Entries).Outcome);
    }

    // ---- an installation ----

    [Fact]
    public async Task Stop_when_the_files_are_in_place_finishes_the_installation()
    {
        _registry = new FakeServiceRegistry();
        var executor = new FakeStepExecutor { OnExecuted = _ => _stop.Cancel() };

        var report = await Build(executor).InstallAsync(Install(), cancellationToken: _stop.Token);

        Assert.True(report.Result.IsSuccess);
        Assert.Empty(report.Result.Problems);
        Assert.Single(await _store.GetAllAsync());
        Assert.Equal([report.InstalledRoot!], _userPath.Entries);
        Assert.True(_registry.Query(Name).IsRegistered);
        Assert.Equal(OperationOutcome.Succeeded, Assert.Single(_history.Entries).Outcome);
    }

    [Fact]
    public async Task Stop_while_an_installation_is_unpacked_is_cancelled_and_recorded_as_that()
    {
        _registry = new FakeServiceRegistry();
        var executor = new FakeStepExecutor { OnExecuting = _ => _stop.Cancel() };

        var report = await Build(executor).InstallAsync(Install(), cancellationToken: _stop.Token);

        Assert.True(report.Result.IsCancelled);
        Assert.Empty(await _store.GetAllAsync());
        Assert.Empty(_registry.Registrations);
        Assert.Equal(OperationOutcome.Declined, Assert.Single(_history.Entries).Outcome);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Stop_while_the_only_copy_is_written_over_is_not_as_if_nothing_had_happened(bool wasThere)
    {
        // Git and .NET keep one version, and a newer one is unpacked over it.
        _registry = new FakeServiceRegistry();

        if (wasThere)
        {
            await _store.AddAsync(Record() with { Version = "0.9.0" });
        }

        var executor = new FakeStepExecutor { OnExecuting = _ => _stop.Cancel() };
        var request = Install() with
        {
            Placement = PackagePlacement.Shared,
            SharedProgramsRoot = Path.Combine(Path.GetTempPath(), "shared"),
        };

        var report = await Build(executor).InstallAsync(request, cancellationToken: _stop.Token);

        Assert.Equal(wasThere, report.Result.IsPartial);
        Assert.Equal(!wasThere, report.Result.IsCancelled);
        Assert.Equal(
            wasThere ? OperationOutcome.PartiallyCompleted : OperationOutcome.Declined,
            Assert.Single(_history.Entries).Outcome);
    }

    private static readonly DeclaredArtifact Artifact = new() { Location = "sample-1.0.0.zip", IntegrityReference = "sample/1.0.0" };

    private static InstallRequest Install() => new()
    {
        PackageId = Package,
        Version = "1.0.0",
        Location = "https://example.invalid/sample-1.0.0.zip",
        IntegrityReference = "sample/1.0.0",
        PackagesRoot = Path.Combine(Path.GetTempPath(), "packages"),
        DeclarationRevision = "1",
        OnPath = true,
        ConfigurationDefaults = new Dictionary<string, string> { ["port"] = OldPort },
        Plan = Plan("install", "extractArchive"),
    };

    /// <summary>A server that is told its port when it is started, and is none without one.</summary>
    private sealed class OnItsPort : IDeclaredServiceSource
    {
        public DeclaredService? Service(InstallationRecord record, IReadOnlyDictionary<string, string> configurationValues) =>
            configurationValues.TryGetValue("port", out var port)
                ? new DeclaredService
                {
                    DisplayName = "Sample",
                    StartType = ServiceStartType.Manual,
                    Account = ServiceAccount.LocalSystem,
                    Executable = Path.Combine(record.InstallRoot, "server.exe"),
                    Arguments = [port],
                    ReadinessTimeout = TimeSpan.Zero,
                }
                : null;
    }
}
