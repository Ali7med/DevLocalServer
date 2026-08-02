using System.Runtime.InteropServices;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;

namespace DevServer.Infrastructure.Discovery;

/// <summary>
/// The unelevated half of service control: reading, starting and stopping.
/// </summary>
/// <remarks>
/// <para>
/// These three need no administrative privilege against a service this application
/// registered, because the registration verb granted control to the account that asked for
/// it. That is what makes CR-16's "the user starts a service" a control the user can press
/// rather than a consent prompt every time.
/// </para>
/// <para>
/// Interop rather than a service-control package, for the reason `10` requires every
/// dependency to be justified and this one could not be: the four entry points below are the
/// whole surface, and a NuGet reference to obtain them would be a dependency added to save
/// eighty lines in the layer that is supposed to own platform detail.
/// </para>
/// </remarks>
internal static class WindowsServiceControl
{
    private const string Advapi = "advapi32.dll";

    private const uint ScManagerConnect = 0x0001;

    private const uint ServiceQueryConfig = 0x0001;
    private const uint ServiceQueryStatus = 0x0004;
    private const uint ServiceStart = 0x0010;
    private const uint ServiceStop = 0x0020;

    private const uint ControlStop = 0x00000001;

    private const int ErrorServiceDoesNotExist = 1060;
    private const int ErrorInsufficientBuffer = 122;

    /// <summary>How often a pending start or stop is re-read while it settles.</summary>
    private static readonly TimeSpan SettleInterval = TimeSpan.FromMilliseconds(200);

    /// <summary>What the machine holds under one name.</summary>
    /// <remarks>
    /// Answers <see cref="ServiceRegistryEntry.Absent"/> only for the specific Windows code
    /// that means "no such service". Every other failure answers
    /// <see cref="ServiceRegistryEntry.Unreadable"/>, because a query that could not run has
    /// not established that nothing is there — and treating it as absence is how a second
    /// registration comes to be attempted over an entry that already exists.
    /// </remarks>
    internal static ServiceRegistryEntry Query(string name)
    {
        var manager = OpenSCManager(null, null, ScManagerConnect);

        if (manager == IntPtr.Zero)
        {
            return ServiceRegistryEntry.Unreadable;
        }

        try
        {
            var service = OpenService(manager, name, ServiceQueryStatus | ServiceQueryConfig);

            if (service == IntPtr.Zero)
            {
                return Marshal.GetLastWin32Error() == ErrorServiceDoesNotExist
                    ? ServiceRegistryEntry.Absent
                    : ServiceRegistryEntry.Unreadable;
            }

            try
            {
                if (!QueryServiceStatus(service, out var status))
                {
                    return ServiceRegistryEntry.Unreadable;
                }

                return new ServiceRegistryEntry
                {
                    IsRegistered = true,
                    State = StateOf(status.CurrentState),
                    StartType = StartTypeOf(service),
                };
            }
            finally
            {
                _ = CloseServiceHandle(service);
            }
        }
        finally
        {
            _ = CloseServiceHandle(manager);
        }
    }

    /// <summary>Asks for a start and waits for the state to settle. True when it is running.</summary>
    internal static async Task<bool> StartAsync(string name, TimeSpan bound, CancellationToken cancellationToken)
    {
        var manager = OpenSCManager(null, null, ScManagerConnect);

        if (manager == IntPtr.Zero)
        {
            return false;
        }

        try
        {
            var service = OpenService(manager, name, ServiceStart | ServiceQueryStatus);

            if (service == IntPtr.Zero)
            {
                return false;
            }

            try
            {
                if (!StartService(service, 0, null))
                {
                    return false;
                }

                return await SettleAsync(service, ServiceRunState.Running, bound, cancellationToken)
                    .ConfigureAwait(false);
            }
            finally
            {
                _ = CloseServiceHandle(service);
            }
        }
        finally
        {
            _ = CloseServiceHandle(manager);
        }
    }

    /// <summary>Asks for a stop and waits for the state to settle. True when it is stopped.</summary>
    /// <remarks>
    /// The bound expiring answers false and leaves the service alone. Nothing here escalates
    /// to terminating a process: an abruptly killed database server is the partially written
    /// state Rule 13 exists to prevent (`14` §15.4).
    /// </remarks>
    internal static async Task<bool> StopAsync(string name, TimeSpan bound, CancellationToken cancellationToken)
    {
        var manager = OpenSCManager(null, null, ScManagerConnect);

        if (manager == IntPtr.Zero)
        {
            return false;
        }

        try
        {
            var service = OpenService(manager, name, ServiceStop | ServiceQueryStatus);

            if (service == IntPtr.Zero)
            {
                return false;
            }

            try
            {
                if (!ControlService(service, ControlStop, out _))
                {
                    return false;
                }

                return await SettleAsync(service, ServiceRunState.Stopped, bound, cancellationToken)
                    .ConfigureAwait(false);
            }
            finally
            {
                _ = CloseServiceHandle(service);
            }
        }
        finally
        {
            _ = CloseServiceHandle(manager);
        }
    }

    /// <summary>Waits for the service to reach a state, or for the bound to pass.</summary>
    private static async Task<bool> SettleAsync(
        IntPtr service,
        ServiceRunState wanted,
        TimeSpan bound,
        CancellationToken cancellationToken)
    {
        var deadline = DateTimeOffset.UtcNow + bound;

        while (DateTimeOffset.UtcNow < deadline)
        {
            if (!QueryServiceStatus(service, out var status))
            {
                return false;
            }

            var state = StateOf(status.CurrentState);

            if (state == wanted)
            {
                return true;
            }

            // A service that has settled on the other state is not going to reach this one by
            // being waited on longer. Returning immediately is what turns "it refused to
            // start" into an answer rather than into the full bound of silence.
            if (state is not (ServiceRunState.Starting or ServiceRunState.Stopping))
            {
                return false;
            }

            await Task.Delay(SettleInterval, cancellationToken).ConfigureAwait(false);
        }

        return false;
    }

    /// <summary>Reads how Windows is set to start the service, or nothing.</summary>
    /// <remarks>
    /// Asked of the machine rather than taken from the declaration. The declared start type
    /// was a proposal made at installation; what is stored is what the user has since chosen,
    /// and CR-4 revision 2 makes that theirs.
    /// </remarks>
    private static ServiceStartType? StartTypeOf(IntPtr service)
    {
        if (QueryServiceConfig(service, IntPtr.Zero, 0, out var needed) ||
            Marshal.GetLastWin32Error() != ErrorInsufficientBuffer ||
            needed == 0)
        {
            return null;
        }

        var buffer = Marshal.AllocHGlobal((int)needed);

        try
        {
            if (!QueryServiceConfig(service, buffer, needed, out _))
            {
                return null;
            }

            var config = Marshal.PtrToStructure<QueryServiceConfigW>(buffer);

            return config.StartType switch
            {
                2 => ServiceStartType.Automatic,
                3 => ServiceStartType.Manual,
                4 => ServiceStartType.Disabled,

                // Boot-time and system-time start belong to kernel drivers. Nothing this
                // application registers can hold one, so meeting one means the name is held
                // by something else — reported as no answer rather than mapped to a guess.
                _ => null,
            };
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private static ServiceRunState StateOf(uint state) => state switch
    {
        1 => ServiceRunState.Stopped,
        2 => ServiceRunState.Starting,
        3 => ServiceRunState.Stopping,
        4 => ServiceRunState.Running,

        // Paused and the two pause transitions. This application never pauses anything, so a
        // paused service is one somebody else acted on; it is not running and it is not
        // stopped, and Unknown is the honest answer rather than the nearest.
        _ => ServiceRunState.Unknown,
    };

    // ---- interop ----

    [StructLayout(LayoutKind.Sequential)]
    private struct ServiceStatus
    {
        public uint ServiceType;
        public uint CurrentState;
        public uint ControlsAccepted;
        public uint Win32ExitCode;
        public uint ServiceSpecificExitCode;
        public uint CheckPoint;
        public uint WaitHint;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct QueryServiceConfigW
    {
        public uint ServiceType;
        public uint StartType;
        public uint ErrorControl;
        public IntPtr BinaryPathName;
        public IntPtr LoadOrderGroup;
        public uint TagId;
        public IntPtr Dependencies;
        public IntPtr ServiceStartName;
        public IntPtr DisplayName;
    }

    [DllImport(Advapi, CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr OpenSCManager(string? machineName, string? databaseName, uint access);

    [DllImport(Advapi, CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr OpenService(IntPtr manager, string serviceName, uint desiredAccess);

    [DllImport(Advapi, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseServiceHandle(IntPtr handle);

    [DllImport(Advapi, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryServiceStatus(IntPtr service, out ServiceStatus status);

    [DllImport(Advapi, CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool StartService(IntPtr service, int argumentCount, string[]? arguments);

    [DllImport(Advapi, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ControlService(IntPtr service, uint control, out ServiceStatus status);

    [DllImport(Advapi, EntryPoint = "QueryServiceConfigW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryServiceConfig(IntPtr service, IntPtr config, uint size, out uint bytesNeeded);
}
