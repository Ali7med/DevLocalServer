using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Results;

namespace DevServer.Tests.Support;

/// <summary>
/// The Service Control Manager, held in memory.
/// </summary>
/// <remarks>
/// <para>
/// The real one registers machine-wide services under a privileged account and raises a
/// consent prompt for every write. A suite that used it would leave real service entries on
/// the developer's machine, one per run, pointing at directories the test had already
/// deleted — which is precisely the defect CR-3(a) exists to prevent, produced by the tests
/// written to check for it.
/// </para>
/// <para>
/// It records every call as well as holding state, because most of what is worth asserting
/// here is about calls that should <em>not</em> have happened: a removal of a Package with no
/// service must not deregister anything, and a repair of an intact service must not
/// re-register it. An in-memory registry that only held state could not tell either of those
/// from success.
/// </para>
/// </remarks>
internal sealed class FakeServiceRegistry : IServiceRegistry
{
    private readonly Dictionary<string, ServiceRegistryEntry> _entries =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Whether it is the kind whose registration locks the root (CR-36). The user's own is not.</summary>
    public bool LocksInstallRoot { get; init; }

    /// <summary>Every registration that was attempted, in order.</summary>
    public List<ServiceRegistration> Registrations { get; } = [];

    /// <summary>Every name deregistration was attempted for, in order.</summary>
    public List<string> Deregistrations { get; } = [];

    /// <summary>Every install root deregistration was handed for its access-restore (CR-36), in order.</summary>
    public List<string> DeregistrationRoots { get; } = [];

    /// <summary>Every name a start was asked for, in order.</summary>
    public List<string> Starts { get; } = [];

    /// <summary>Every name a stop was asked for, in order.</summary>
    public List<string> Stops { get; } = [];

    /// <summary>When set, every registration fails with it and creates nothing.</summary>
    public Problem? RegistrationFailure { get; set; }

    /// <summary>
    /// When set, a failed registration leaves an entry behind.
    /// </summary>
    /// <remarks>
    /// The case CR-3(b) rules out, so it has to be producible: the helper created something
    /// and could not take it back. Without this the rollback check in
    /// <c>ServiceRegistrar</c> would be code no test could reach.
    /// </remarks>
    public bool RegistrationStrandsEntry { get; set; }

    /// <summary>When set, every deregistration fails with it and removes nothing.</summary>
    public Problem? DeregistrationFailure { get; set; }

    /// <summary>When set, every start fails with it.</summary>
    public Problem? StartFailure { get; set; }

    /// <summary>When set, every stop fails with it and the service stays running.</summary>
    public Problem? StopFailure { get; set; }

    /// <summary>Puts an entry on the machine without going through registration.</summary>
    /// <remarks>
    /// For the states a test needs to start from rather than arrive at — a service already
    /// running, one somebody disabled in the Services applet, one whose state cannot be read.
    /// </remarks>
    public void Seed(ServiceName name, ServiceRunState state, ServiceStartType startType = ServiceStartType.Manual) =>
        _entries[name.Value] = new ServiceRegistryEntry
        {
            IsRegistered = state != ServiceRunState.NotRegistered,
            State = state,
            StartType = startType,
        };

    /// <summary>Makes the machine unquestionable about one name.</summary>
    public void SeedUnreadable(ServiceName name) => _entries[name.Value] = ServiceRegistryEntry.Unreadable;

    public ServiceRegistryEntry Query(ServiceName name) =>
        _entries.TryGetValue(name.Value, out var entry) ? entry : ServiceRegistryEntry.Absent;

    public Task<OperationResult> RegisterAsync(
        ServiceRegistration registration,
        CancellationToken cancellationToken = default)
    {
        Registrations.Add(registration);

        // A file written through the JSON store, which answers a cancelled token with a result.
        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromResult(OperationResult.Cancelled());
        }

        if (RegistrationFailure is { } failure)
        {
            if (RegistrationStrandsEntry)
            {
                Seed(registration.Name, ServiceRunState.Stopped, registration.StartType);
            }

            return Task.FromResult(OperationResult.Failure(failure));
        }

        Seed(registration.Name, ServiceRunState.Stopped, registration.StartType);

        return Task.FromResult(OperationResult.Success());
    }

    public Task<OperationResult> DeregisterAsync(
        ServiceName name,
        string installRoot,
        CancellationToken cancellationToken = default)
    {
        Deregistrations.Add(name.Value);
        DeregistrationRoots.Add(installRoot);

        if (DeregistrationFailure is { } failure)
        {
            return Task.FromResult(OperationResult.Failure(failure));
        }

        _entries.Remove(name.Value);

        return Task.FromResult(OperationResult.Success());
    }

    public Task<OperationResult> StartAsync(ServiceName name, CancellationToken cancellationToken = default)
    {
        Starts.Add(name.Value);

        // The real one reads its entry with this token first, and then has nothing to start from.
        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromResult(OperationResult.Failure(Problem.Error(ProblemCodes.ServiceStartFailed, name.Value)));
        }

        if (StartFailure is { } failure)
        {
            return Task.FromResult(OperationResult.Failure(failure));
        }

        Seed(name, ServiceRunState.Running, _entries.GetValueOrDefault(name.Value)?.StartType ?? ServiceStartType.Manual);

        return Task.FromResult(OperationResult.Success());
    }

    public Task<OperationResult> StopAsync(ServiceName name, CancellationToken cancellationToken = default)
    {
        Stops.Add(name.Value);

        // The real one has asked the program to stop by now, and gives up waiting for it.
        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled<OperationResult>(cancellationToken);
        }

        if (StopFailure is { } failure)
        {
            return Task.FromResult(OperationResult.Failure(failure));
        }

        Seed(name, ServiceRunState.Stopped, _entries.GetValueOrDefault(name.Value)?.StartType ?? ServiceStartType.Manual);
        WhileStopping?.Invoke();

        return Task.FromResult(OperationResult.Success());
    }

    /// <summary>Told when a service that was asked to stop has, and nobody knows it yet.</summary>
    public Action? WhileStopping { get; set; }

    /// <summary>Stops a service behind this application's back.</summary>
    /// <remarks>
    /// The crash CR-34 consequence 4 requires to be detected: the machine says stopped and
    /// nothing asked it to stop. Named for what it represents rather than for what it does,
    /// because a test calling <c>Seed(..., Stopped)</c> would read as setting up a state
    /// rather than as simulating a death.
    /// </remarks>
    public void Crash(ServiceName name) => Seed(name, ServiceRunState.Stopped);
}
