using System.Security;
using System.Security.Principal;

namespace DevServer.App.Startup;

/// <summary>
/// Ensures one running instance per user, and lets a second launch activate the first
/// instead of starting alongside it.
/// </summary>
/// <remarks>
/// <para>
/// 14-SOLUTION_ARCHITECTURE.md CR-4/CR-18 (answered). Two instances would share one
/// operational store and control the same child processes while each believed it owned
/// them — a direct breach of C21, C22 and Rule 12. Section 14.2 stage 9 already declares
/// a storage failure fatal, so whether that store is opened exclusively is a startup
/// decision, not a preference.
/// </para>
/// <para>
/// The exclusion is per <em>user</em>, not per machine: the store lives in the user's own
/// application data, so two users signed into one machine have separate stores and may
/// each run an instance. The mutex name is therefore scoped to the session's user, and
/// the objects live in the local namespace rather than <c>Global\</c>.
/// </para>
/// <para>
/// Activation is a named event — a signal, not a channel. It carries no data and exposes
/// no surface, which is why it does not reintroduce the service boundary Section 2.1
/// rules out.
/// </para>
/// </remarks>
public sealed class SingleInstanceGuard : IDisposable
{
    private readonly Mutex _mutex;
    private readonly EventWaitHandle _activation;
    private readonly EventWaitHandle _exit;
    private readonly bool _isOwner;

    private RegisteredWaitHandle? _registration;
    private RegisteredWaitHandle? _exitRegistration;
    private bool _disposed;

    private SingleInstanceGuard(Mutex mutex, EventWaitHandle activation, EventWaitHandle exit, bool isOwner)
    {
        _exit = exit;
        _mutex = mutex;
        _activation = activation;
        _isOwner = isOwner;
    }

    /// <summary>True when this process is the one that may continue starting.</summary>
    public bool IsPrimary => _isOwner;

    /// <summary>
    /// Claims ownership for this process, or discovers that another instance already
    /// holds it.
    /// </summary>
    /// <param name="applicationId">
    /// A stable identifier for the application. Combined with the user's identity to
    /// produce the object names.
    /// </param>
    public static SingleInstanceGuard Acquire(string applicationId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(applicationId);

        var scope = UserScope();

        // Ownership is decided by who *created* the kernel object, not by who can wait on
        // it. A mutex is re-entrant for the thread that owns it, so WaitOne would tell one
        // thread it holds the instance twice — correct across processes only by accident
        // of how the type happens to be called, and wrong the moment it is called twice
        // in one process. `createdNew` is false whenever the object already exists
        // anywhere on the machine for this user, which is the question actually being
        // asked.
        //
        // The handle is held for the lifetime of the guard rather than acquired and
        // released: the object exists exactly as long as some process holds a handle, so
        // a crashed instance releases the claim automatically when its handles close.
        // There is no abandoned-mutex state to recover from.
        var mutex = new Mutex(
            initiallyOwned: false,
            name: $@"Local\{applicationId}.{scope}.instance",
            createdNew: out var isOwner);

        var activation = new EventWaitHandle(
            initialState: false,
            mode: EventResetMode.AutoReset,
            name: $@"Local\{applicationId}.{scope}.activate");

        var exit = new EventWaitHandle(
            initialState: false,
            mode: EventResetMode.AutoReset,
            name: $@"Local\{applicationId}.{scope}.exit");

        return new SingleInstanceGuard(mutex, activation, exit, isOwner);
    }

    /// <summary>
    /// Asks the instance that owns the mutex to bring its window forward. Called by the
    /// process that did not win ownership, immediately before it exits.
    /// </summary>
    public void SignalPrimary() => _activation.Set();

    /// <summary>
    /// Registers <paramref name="onActivationRequested"/> to run whenever another launch
    /// signals this instance. Only meaningful on the primary.
    /// </summary>
    /// <remarks>
    /// The callback arrives on a thread-pool thread; marshalling to the user-interface
    /// thread is the caller's responsibility, because this type holds no dispatcher and
    /// must stay free of presentation concerns.
    /// </remarks>
    public void ListenForActivation(Action onActivationRequested)
    {
        ArgumentNullException.ThrowIfNull(onActivationRequested);

        if (!_isOwner || _registration is not null)
        {
            return;
        }

        _registration = ThreadPool.RegisterWaitForSingleObject(
            _activation,
            (_, timedOut) =>
            {
                if (!timedOut)
                {
                    onActivationRequested();
                }
            },
            state: null,
            timeout: Timeout.InfiniteTimeSpan,
            executeOnlyOnce: false);
    }

    /// <summary>Asks the running instance to close. Called by <c>DevServer.exe --shutdown</c>.</summary>
    public void RequestExit() => _exit.Set();

    /// <summary>Runs <paramref name="onExitRequested"/> when another launch asks this one to close.</summary>
    /// <remarks>Arrives on a thread-pool thread, like <see cref="ListenForActivation"/>.</remarks>
    public void ListenForExit(Action onExitRequested)
    {
        ArgumentNullException.ThrowIfNull(onExitRequested);

        if (!_isOwner || _exitRegistration is not null)
        {
            return;
        }

        _exitRegistration = ThreadPool.RegisterWaitForSingleObject(
            _exit,
            (_, _) => onExitRequested(),
            state: null,
            timeout: Timeout.InfiniteTimeSpan,
            executeOnlyOnce: true);
    }

    /// <summary>
    /// A name that distinguishes users on the same machine without putting a readable
    /// account name into a kernel object name.
    /// </summary>
    private static string UserScope()
    {
        try
        {
            return WindowsIdentity.GetCurrent().User?.Value ?? Environment.UserName;
        }
        catch (SecurityException)
        {
            // An identity that cannot be read is not a reason to refuse to start. The
            // fallback still separates users on any normally configured machine, and the
            // consequence of it being wrong is a refused second launch, not data loss.
            return Environment.UserName;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        _registration?.Unregister(waitObject: null);
        _registration = null;
        _exitRegistration?.Unregister(waitObject: null);
        _exitRegistration = null;

        // Closing the handles is the whole release: the kernel objects live exactly as
        // long as a handle to them does, so nothing is left claimed after exit — including
        // after a crash, where the operating system closes them for us.
        _activation.Dispose();
        _exit.Dispose();
        _mutex.Dispose();
    }
}
