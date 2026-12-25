using DevServer.App.Services;
using DevServer.Core.Abstractions;
using DevServer.Core.Capabilities;
using DevServer.Core.Domain;
using DevServer.Core.Results;
using DevServer.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DevServer.Tests.Presentation;

/// <summary>
/// The signal behind the status icon (task #33): green unless a registered service reports
/// Impaired or TerminatedUnexpectedly, exactly as <c>ServicesViewModel</c> and
/// <c>HomeServiceItem</c> already read those two facts off the same
/// <see cref="Core.Modules.ServiceManager.ServiceReport"/>.
/// </summary>
/// <remarks>
/// These exercise the real background poll rather than a factored-out pure function,
/// because the loop itself — reading immediately on <see cref="IServiceHealthWatcher.Start"/>
/// rather than waiting out the first interval, and only raising
/// <see cref="IServiceHealthWatcher.HealthChanged"/> when the answer actually changes — is
/// as much the behaviour under test as the classification is.
/// </remarks>
public sealed class ServiceHealthWatcherTests
{
    private static PackageId Id(string value)
    {
        Assert.True(PackageId.TryCreate(value, out var id));
        return id.Value;
    }

    private static PackageSummary Summary(string packageId, string name) => new()
    {
        PackageId = Id(packageId),
        Name = name,
        Type = PackageType.WebServer,
        Revision = "1",
        Versions = [],
    };

    private static ServiceHealthWatcher Watcher(
        FakePackageIndexSource catalog,
        FakeVersionManager versions,
        FakeServiceOperations services) =>
        new(
            new InstalledServices(catalog, versions, new FakePackageConfigurationStore()),
            new FakeInstalledChanges(),
            services,
            NullLogger<ServiceHealthWatcher>.Instance);

    /// <summary>Polls <see cref="IServiceHealthWatcher.Current"/> until it matches or times out.</summary>
    private static async Task<ServiceHealthSnapshot> WaitForAsync(
        IServiceHealthWatcher watcher,
        Func<ServiceHealthSnapshot, bool> predicate)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);

        while (DateTime.UtcNow < deadline)
        {
            if (predicate(watcher.Current))
            {
                return watcher.Current;
            }

            await Task.Delay(20);
        }

        throw new TimeoutException(
            $"The watcher never reached the expected state. Last seen: IsHealthy={watcher.Current.IsHealthy}, " +
            $"Problem={watcher.Current.Problem}, Service={watcher.Current.ServiceDisplayName}.");
    }

    /// <summary>One server on a port, with everything that decides whether the list is read again.</summary>
    private static (ServiceHealthWatcher Watcher, FakeVersionManager Versions, FakeServiceOperations Services, FakeInstalledChanges Changes) Kept(
        bool readable = true, bool installed = true)
    {
        var record = FakeVersionManager.Record(Id("php"), "8.3.0");
        var versions = new FakeVersionManager
        {
            Installed = new Dictionary<PackageId, IReadOnlyList<InstallationRecord>> { [Id("php")] = installed ? [record] : [] },
        };
        var settings = new FakePackageConfigurationStore { FailReads = !readable }.With(
            new PackageConfiguration
            {
                PackageId = record.PackageId, Version = record.Version, DeclarationRevision = "1", Values = new Dictionary<string, string>(),
            },
            record.InstallRoot);
        var services = new FakeServiceOperations().Declaring(record, ServiceRunState.Running);
        var changes = new FakeInstalledChanges();

        return (
            new ServiceHealthWatcher(
                new InstalledServices(new FakePackageIndexSource { Packages = [Summary("php", "PHP")] }, versions, settings),
                changes, services, NullLogger<ServiceHealthWatcher>.Instance),
            versions, services, changes);
    }

    [Fact]
    public async Task What_is_installed_is_read_again_only_after_something_was_written_and_the_state_is_asked_every_time()
    {
        var (watcher, versions, services, changes) = Kept();

        await watcher.PollOnceAsync(default);
        await watcher.PollOnceAsync(default);
        await watcher.PollOnceAsync(default);

        // Twice at first: which files to look at is known only from the first reading.
        Assert.Equal(2, versions.AllAsked);
        Assert.Empty(versions.Queries);
        Assert.True(watcher.Current.IsHealthy);

        // The state of the server is no part of what is kept.
        services.Declaring(FakeVersionManager.Record(Id("php"), "8.3.0"), ServiceRunState.Stopped, terminatedUnexpectedly: true);
        await watcher.PollOnceAsync(default);
        Assert.False(watcher.Current.IsHealthy);
        Assert.Equal(2, versions.AllAsked);

        changes.Write();
        await watcher.PollOnceAsync(default);
        await watcher.PollOnceAsync(default);
        Assert.Equal(3, versions.AllAsked);
    }

    [Fact]
    public async Task A_setting_that_is_saved_while_the_list_is_read_is_seen_at_the_next_look()
    {
        // By hand or by the program AI tools start, in the moment between the reading of the file and
        // the look at when it was written. The old port was then asked about until something else changed.
        var installed = new OneInstallation();
        using var watcher = new ServiceHealthWatcher(
            installed, installed, new FakeServiceOperations().Declaring(OneInstallation.Record, ServiceRunState.Running), NullLogger<ServiceHealthWatcher>.Instance);

        installed.WhenRead = () => installed.File = "9001";
        await watcher.PollOnceAsync(default);
        installed.WhenRead = () => installed.File = "9002";
        await watcher.PollOnceAsync(default);
        installed.WhenRead = null;
        await watcher.PollOnceAsync(default);
        Assert.Equal(["9000", "9001", "9002"], installed.Read);

        // And now it is known, and not read any more.
        await watcher.PollOnceAsync(default);
        await watcher.PollOnceAsync(default);
        Assert.Equal(3, installed.Read.Count);
    }

    /// <summary>One installation and its settings file, which is written when a test says so.</summary>
    private sealed class OneInstallation : IInstalledServices, IInstalledChanges
    {
        public static readonly InstallationRecord Record = FakeVersionManager.Record(Id("php"), "8.3.0");

        public string File { get; set; } = "9000";

        public List<string> Read { get; } = [];

        /// <summary>Called when the file has been read and nobody knows its content yet.</summary>
        public Action? WhenRead { get; set; }

        public InstalledStamp Stamp(IReadOnlyList<InstallationRecord> records) => new("1", records.Count == 0 ? string.Empty : File);

        public Task<IReadOnlyList<InstalledService>> ListAsync(CancellationToken cancellationToken = default)
        {
            Read.Add(File);
            WhenRead?.Invoke();

            return Task.FromResult<IReadOnlyList<InstalledService>>(
            [
                new InstalledService
                {
                    Subject = new Core.Modules.ServiceManager.ServiceSubject { Installation = Record },
                    Settings = OperationResult<PackageConfiguration>.Success(new PackageConfiguration
                    {
                        PackageId = Record.PackageId, Version = Record.Version, DeclarationRevision = "1", Values = new Dictionary<string, string>(),
                    }),
                },
            ]);
        }

        public Task<IReadOnlyList<InstalledService>> OfAsync(PackageId package, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    [Fact]
    public async Task A_server_that_ends_by_itself_is_told_of_once_for_each_time_and_not_when_it_had_ended_before()
    {
        var (watcher, _, services, _) = Kept();
        var told = new List<string>();
        watcher.Ended += (_, names) => told.AddRange(names);
        var record = FakeVersionManager.Record(Id("php"), "8.3.0");

        async Task LookAsync(ServiceRunState state, bool terminated)
        {
            services.Declaring(record, state, terminatedUnexpectedly: terminated);
            await watcher.PollOnceAsync(default);
            await watcher.PollOnceAsync(default);
        }

        // It had ended when DevServer was opened. The menu says so, and nothing has just happened.
        await LookAsync(ServiceRunState.Stopped, terminated: true);
        Assert.Empty(told);

        await LookAsync(ServiceRunState.Running, terminated: false);
        await LookAsync(ServiceRunState.Stopped, terminated: true);
        Assert.Single(told);

        // Stopped by the user is no news either.
        await LookAsync(ServiceRunState.Running, terminated: false);
        await LookAsync(ServiceRunState.Stopped, terminated: false);
        Assert.Single(told);

        await LookAsync(ServiceRunState.Running, terminated: false);
        await LookAsync(ServiceRunState.Stopped, terminated: true);
        Assert.Equal(2, told.Count);
    }

    [Theory]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, true, true)]
    public async Task A_list_that_may_be_wrong_only_for_now_is_not_kept(bool readable, bool installed, bool unknown)
    {
        // The store answers with nothing when it could not be read, and the light would stay green for good.
        var (watcher, versions, _, changes) = Kept(readable, installed);
        changes.Unknown = unknown;

        await watcher.PollOnceAsync(default);
        await watcher.PollOnceAsync(default);

        Assert.Equal(2, versions.AllAsked);
    }

    [Fact]
    public async Task Nothing_installed_is_green()
    {
        using var watcher = Watcher(
            new FakePackageIndexSource(),
            new FakeVersionManager(),
            new FakeServiceOperations());

        watcher.Start();

        var snapshot = await WaitForAsync(watcher, _ => true);

        Assert.True(snapshot.IsHealthy);
        Assert.Equal(ServiceHealthProblemKind.None, snapshot.Problem);
    }

    [Fact]
    public async Task A_service_running_normally_stays_green()
    {
        var record = FakeVersionManager.Record(Id("redis"), "7.4.0");

        using var watcher = Watcher(
            new FakePackageIndexSource { Packages = [Summary("redis", "Redis")] },
            new FakeVersionManager
            {
                Installed = new Dictionary<PackageId, IReadOnlyList<InstallationRecord>>
                {
                    [Id("redis")] = [record],
                },
            },
            new FakeServiceOperations().Declaring(record, ServiceRunState.Running));

        watcher.Start();

        // No red state to wait for; give the immediate poll a moment to land and assert it
        // never turned the signal off.
        await Task.Delay(200);

        Assert.True(watcher.Current.IsHealthy);
    }

    [Fact]
    public async Task A_service_terminated_unexpectedly_turns_the_signal_red()
    {
        var record = FakeVersionManager.Record(Id("php"), "8.3.0");

        using var watcher = Watcher(
            new FakePackageIndexSource { Packages = [Summary("php", "PHP FastCGI")] },
            new FakeVersionManager
            {
                Installed = new Dictionary<PackageId, IReadOnlyList<InstallationRecord>>
                {
                    [Id("php")] = [record],
                },
            },
            new FakeServiceOperations().Declaring(record, ServiceRunState.Stopped, terminatedUnexpectedly: true));

        watcher.Start();

        var snapshot = await WaitForAsync(watcher, s => !s.IsHealthy);

        Assert.Equal(ServiceHealthProblemKind.Terminated, snapshot.Problem);
        Assert.Equal("PHP FastCGI", snapshot.ServiceDisplayName);
    }

    [Fact]
    public async Task A_service_running_without_something_it_needs_turns_the_signal_red_as_impaired()
    {
        var record = FakeVersionManager.Record(Id("nginx"), "1.30.4");

        using var watcher = Watcher(
            new FakePackageIndexSource { Packages = [Summary("nginx", "nginx")] },
            new FakeVersionManager
            {
                Installed = new Dictionary<PackageId, IReadOnlyList<InstallationRecord>>
                {
                    [Id("nginx")] = [record],
                },
            },
            new FakeServiceOperations().Declaring(record, ServiceRunState.Running, requirementNotRunning: true));

        watcher.Start();

        var snapshot = await WaitForAsync(watcher, s => !s.IsHealthy);

        Assert.Equal(ServiceHealthProblemKind.Impaired, snapshot.Problem);
        Assert.Equal("nginx", snapshot.ServiceDisplayName);
    }

    [Fact]
    public async Task An_installation_with_no_registered_service_never_turns_the_signal_red()
    {
        // Not registered is the ordinary state of most installs (CR-3(a)), not a fault — so
        // even a report carrying a stale TerminatedUnexpectedly flag must read as green once
        // IsRegistered is false, the same gate `11`'s owner asked for in words.
        var record = FakeVersionManager.Record(Id("nginx"), "1.30.4");

        using var watcher = Watcher(
            new FakePackageIndexSource { Packages = [Summary("nginx", "nginx")] },
            new FakeVersionManager
            {
                Installed = new Dictionary<PackageId, IReadOnlyList<InstallationRecord>>
                {
                    [Id("nginx")] = [record],
                },
            },
            new FakeServiceOperations().Declaring(
                record,
                ServiceRunState.NotRegistered,
                isRegistered: false,
                terminatedUnexpectedly: true));

        watcher.Start();

        await Task.Delay(200);

        Assert.True(watcher.Current.IsHealthy);
    }

    [Fact]
    public async Task HealthChanged_is_raised_with_the_new_snapshot_when_the_signal_changes()
    {
        var record = FakeVersionManager.Record(Id("php"), "8.3.0");

        using var watcher = Watcher(
            new FakePackageIndexSource { Packages = [Summary("php", "PHP FastCGI")] },
            new FakeVersionManager
            {
                Installed = new Dictionary<PackageId, IReadOnlyList<InstallationRecord>>
                {
                    [Id("php")] = [record],
                },
            },
            new FakeServiceOperations().Declaring(record, ServiceRunState.Stopped, terminatedUnexpectedly: true));

        ServiceHealthSnapshot? raised = null;
        watcher.HealthChanged += (_, snapshot) => raised = snapshot;

        watcher.Start();

        await WaitForAsync(watcher, s => !s.IsHealthy);

        // The state is there a moment before the event that announces it.
        for (var attempt = 0; attempt < 200 && raised is null; attempt++)
        {
            await Task.Delay(10);
        }

        Assert.NotNull(raised);
        Assert.False(raised!.IsHealthy);
        Assert.Equal(ServiceHealthProblemKind.Terminated, raised.Problem);
    }

    [Fact]
    public void Dispose_before_Start_is_safe()
    {
        var watcher = Watcher(new FakePackageIndexSource(), new FakeVersionManager(), new FakeServiceOperations());

        watcher.Dispose();
    }

    [Fact]
    public void Start_is_idempotent()
    {
        using var watcher = Watcher(new FakePackageIndexSource(), new FakeVersionManager(), new FakeServiceOperations());

        watcher.Start();
        watcher.Start();
    }
}
