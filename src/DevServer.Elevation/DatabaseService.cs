using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;

namespace DevServer.Elevation;

/// <summary>Starts and stops the service of an SQL Server that is installed on this computer (CR-107).</summary>
/// <remarks>
/// Whoever can start and stop any service can switch off what protects the computer. So this accepts the names one
/// installer gives its services and no other, whatever it is asked.
/// </remarks>
internal static partial class DatabaseService
{
    /// <summary>A large one that was cut off reads its log first.</summary>
    private static readonly TimeSpan Longest = TimeSpan.FromSeconds(90);

    private const uint Connect = 0x0001;
    private const uint QueryStatus = 0x0004;
    private const uint Dependents = 0x0008;
    private const uint StartIt = 0x0010;
    private const uint StopIt = 0x0020;
    private const uint ControlStop = 1;
    private const uint ActiveOnly = 1;
    private const uint Stopped = 1;
    private const uint Running = 4;
    private const int AlreadyRunning = 1056;
    private const int NotActive = 1062;
    private const int MoreData = 234;

    internal static bool IsAllowed(string name) => Allowed().IsMatch(name);

    internal static int Start(string name) => On(name, StartIt | QueryStatus, (_, service) =>
        StartService(service, 0, IntPtr.Zero) || Marshal.GetLastPInvokeError() == AlreadyRunning
            ? Await(service, Running)
            : Program.NotWritable);

    internal static int Stop(string name) => On(name, StopIt | QueryStatus | Dependents, (manager, service) =>
    {
        // Windows does not stop one that another service needs. Those are its own: the agent that runs its jobs.
        foreach (var other in DependentsOf(service))
        {
            using var dependent = OpenService(manager, other, StopIt | QueryStatus);

            if (dependent.IsInvalid || End(dependent) != Program.Ok)
            {
                return Program.NotWritable;
            }
        }

        return End(service);
    });

    private static int End(ServiceHandle service) =>
        ControlService(service, ControlStop, out _) || Marshal.GetLastPInvokeError() == NotActive
            ? Await(service, Stopped)
            : Program.NotWritable;

    private static int On(string name, uint access, Func<ServiceHandle, ServiceHandle, int> work)
    {
        if (!IsAllowed(name))
        {
            return Program.BadArguments;
        }

        using var manager = OpenSCManager(null, null, Connect);

        if (manager.IsInvalid)
        {
            return Program.NotWritable;
        }

        using var service = OpenService(manager, name, access);

        return service.IsInvalid ? Program.NotWritable : work(manager, service);
    }

    private static int Await(ServiceHandle service, uint wanted)
    {
        for (var end = Environment.TickCount64 + (long)Longest.TotalMilliseconds; Environment.TickCount64 < end; Thread.Sleep(200))
        {
            if (!QueryServiceStatus(service, out var status))
            {
                return Program.NotWritable;
            }

            if (status.CurrentState == wanted)
            {
                return Program.Ok;
            }

            // It gave up while it was starting.
            if (wanted == Running && status.CurrentState == Stopped)
            {
                return Program.NotWritable;
            }
        }

        return Program.NotWritable;
    }

    private static List<string> DependentsOf(ServiceHandle service)
    {
        var names = new List<string>();

        if (EnumDependentServices(service, ActiveOnly, IntPtr.Zero, 0, out var size, out _) || Marshal.GetLastPInvokeError() != MoreData)
        {
            return names;
        }

        var buffer = Marshal.AllocHGlobal((int)size);

        try
        {
            if (EnumDependentServices(service, ActiveOnly, buffer, size, out _, out var count))
            {
                names.AddRange(Enumerable.Range(0, (int)count)
                    .Select(index => Marshal.PtrToStringUni(Marshal.PtrToStructure<ListedService>(buffer + (index * Marshal.SizeOf<ListedService>())).Name))
                    .OfType<string>());
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }

        return names;
    }

    [GeneratedRegex(@"\AMSSQL(?:SERVER|\$[A-Za-z_][A-Za-z0-9_$#]{0,15})\z", RegexOptions.IgnoreCase)]
    private static partial Regex Allowed();

    [DllImport("advapi32.dll", EntryPoint = "OpenSCManagerW", SetLastError = true, CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern ServiceHandle OpenSCManager(string? machine, string? database, uint access);

    [DllImport("advapi32.dll", EntryPoint = "OpenServiceW", SetLastError = true, CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern ServiceHandle OpenService(ServiceHandle manager, string service, uint access);

    [DllImport("advapi32.dll", EntryPoint = "StartServiceW", SetLastError = true, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool StartService(ServiceHandle service, uint count, IntPtr arguments);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ControlService(ServiceHandle service, uint control, out ServiceStatus status);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryServiceStatus(ServiceHandle service, out ServiceStatus status);

    [DllImport("advapi32.dll", EntryPoint = "EnumDependentServicesW", SetLastError = true, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumDependentServices(ServiceHandle service, uint state, IntPtr services, uint size, out uint needed, out uint count);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseServiceHandle(IntPtr handle);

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

    [StructLayout(LayoutKind.Sequential)]
    private struct ListedService
    {
        public IntPtr Name;
        public IntPtr DisplayName;
        public ServiceStatus Status;
    }

    private sealed class ServiceHandle() : SafeHandle(IntPtr.Zero, ownsHandle: true)
    {
        public override bool IsInvalid => handle == IntPtr.Zero;

        protected override bool ReleaseHandle() => CloseServiceHandle(handle);
    }
}
