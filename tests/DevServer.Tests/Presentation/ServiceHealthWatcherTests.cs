using DevServer.App.Services;
using DevServer.Core.Abstractions;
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
            catalog,
            versions,
            new FakePackageConfigurationStore(),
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
