using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Results;

namespace DevServer.Infrastructure.Discovery;

/// <summary>Asks Windows' own service manager, and has the elevated helper start and stop one service (CR-107).</summary>
/// <remarks>The manager and not the machine's registry, which nothing here reads (CR-17).</remarks>
public sealed partial class WindowsServices : IWindowsServices
{
    private const uint Connect = 0x0001;
    private const uint Enumerate = 0x0004;
    private const uint QueryConfig = 0x0001;
    private const uint QueryStatus = 0x0004;
    private const uint OwnAndShared = 0x0030;
    private const uint Any = 0x0003;
    private const int DoesNotExist = 1060;

    /// <summary>The most Windows writes about one service, or in one answer of a list.</summary>
    private const int ConfigurationSize = 8 * 1024;
    private const int ListSize = 256 * 1024;

    /// <inheritdoc />
    public IReadOnlyList<WindowsService> Named(Regex name)
    {
        ArgumentNullException.ThrowIfNull(name);

        using var manager = OpenSCManager(null, null, Connect | Enumerate);

        return manager.IsInvalid ? [] :
        [
            .. NamesIn(manager)
                .Where(service => name.IsMatch(service))
                .Order(StringComparer.OrdinalIgnoreCase)
                .Select(service => new WindowsService(service, ProgramOf(ConfigurationOf(manager, service).Path))),
        ];
    }

    /// <inheritdoc />
    public ServiceRegistryEntry Query(string service)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(service);

        using var manager = OpenSCManager(null, null, Connect);

        if (manager.IsInvalid)
        {
            return ServiceRegistryEntry.Unreadable;
        }

        using var handle = OpenService(manager, service, QueryStatus);

        if (handle.IsInvalid)
        {
            return Marshal.GetLastPInvokeError() == DoesNotExist ? ServiceRegistryEntry.Absent : ServiceRegistryEntry.Unreadable;
        }

        return !QueryServiceStatus(handle, out var status) ? ServiceRegistryEntry.Unreadable : new ServiceRegistryEntry
        {
            IsRegistered = true,
            State = StateOf(status.CurrentState),
            StartType = StartTypeOf(ConfigurationOf(manager, service).StartType),

            // Others start and stop it too. That it does not run is never news about this application.
            WasAskedToStop = true,
        };
    }

    /// <inheritdoc />
    public Task<OperationResult> StartAsync(string service, CancellationToken cancellationToken = default) =>
        AskAsync("service-start", service, ProblemCodes.WindowsServiceNotStarted, cancellationToken);

    /// <inheritdoc />
    public Task<OperationResult> StopAsync(string service, CancellationToken cancellationToken = default) =>
        AskAsync("service-stop", service, ProblemCodes.WindowsServiceNotStopped, cancellationToken);

    private static async Task<OperationResult> AskAsync(string verb, string service, string refused, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(service);

        var result = await ElevatedHelper.RunAsync(verb, [service], refused, service, cancellationToken).ConfigureAwait(false);

        // What is said elsewhere about a refused question is about a search path.
        return result.Problems.Any(problem => problem.Code == ProblemCodes.ElevationDeclined)
            ? OperationResult.Failure(Problem.Warning(ProblemCodes.WindowsServiceDeclined, service))
            : result;
    }

    internal static ServiceRunState StateOf(uint state) => state switch
    {
        1 => ServiceRunState.Stopped,
        2 => ServiceRunState.Starting,
        3 => ServiceRunState.Stopping,
        4 => ServiceRunState.Running,
        _ => ServiceRunState.Unknown,
    };

    internal static ServiceStartType? StartTypeOf(uint? start) => start switch
    {
        2 => ServiceStartType.Automatic,
        3 => ServiceStartType.Manual,
        4 => ServiceStartType.Disabled,
        _ => null,
    };

    /// <summary>What stands before the first argument, with or without quotes.</summary>
    internal static string ProgramOf(string command) =>
        Program().Match(command) is { Success: true } match ? match.Groups["path"].Value : string.Empty;

    private static List<string> NamesIn(ServiceHandle manager)
    {
        var names = new List<string>();
        var buffer = Marshal.AllocHGlobal(ListSize);
        var each = Marshal.SizeOf<ListedService>();
        uint next = 0;

        try
        {
            bool isWhole;

            do
            {
                isWhole = EnumServicesStatus(manager, OwnAndShared, Any, buffer, ListSize, out _, out var count, ref next);

                for (var index = 0; index < count; index++)
                {
                    if (Marshal.PtrToStringUni(Marshal.PtrToStructure<ListedService>(buffer + (index * each)).Name) is { } name)
                    {
                        names.Add(name);
                    }
                }
            }
            while (!isWhole && next != 0);
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }

        return names;
    }

    private static (string Path, uint? StartType) ConfigurationOf(ServiceHandle manager, string service)
    {
        using var handle = OpenService(manager, service, QueryConfig);

        if (handle.IsInvalid)
        {
            return (string.Empty, null);
        }

        var buffer = Marshal.AllocHGlobal(ConfigurationSize);

        try
        {
            if (!QueryServiceConfig(handle, buffer, ConfigurationSize, out _))
            {
                return (string.Empty, null);
            }

            var configuration = Marshal.PtrToStructure<ServiceConfiguration>(buffer);
            return (Marshal.PtrToStringUni(configuration.Path) ?? string.Empty, configuration.StartType);
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    [GeneratedRegex("""^\s*(?:"(?<path>[^"]+)"|(?<path>.+?\.exe)(?:\s|$))""", RegexOptions.IgnoreCase)]
    private static partial Regex Program();

    [DllImport("advapi32.dll", EntryPoint = "OpenSCManagerW", SetLastError = true, CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern ServiceHandle OpenSCManager(string? machine, string? database, uint access);

    [DllImport("advapi32.dll", EntryPoint = "OpenServiceW", SetLastError = true, CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern ServiceHandle OpenService(ServiceHandle manager, string service, uint access);

    [DllImport("advapi32.dll", EntryPoint = "EnumServicesStatusW", SetLastError = true, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumServicesStatus(
        ServiceHandle manager, uint type, uint state, IntPtr services, uint size, out uint needed, out uint count, ref uint next);

    [DllImport("advapi32.dll", EntryPoint = "QueryServiceConfigW", SetLastError = true, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryServiceConfig(ServiceHandle service, IntPtr configuration, uint size, out uint needed);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryServiceStatus(ServiceHandle service, out ServiceStatus status);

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

    [StructLayout(LayoutKind.Sequential)]
    private struct ServiceConfiguration
    {
        public uint ServiceType;
        public uint StartType;
        public uint ErrorControl;
        public IntPtr Path;
        public IntPtr LoadOrderGroup;
        public uint TagId;
        public IntPtr Dependencies;
        public IntPtr Account;
        public IntPtr DisplayName;
    }

    private sealed class ServiceHandle() : SafeHandle(IntPtr.Zero, ownsHandle: true)
    {
        public override bool IsInvalid => handle == IntPtr.Zero;

        protected override bool ReleaseHandle() => CloseServiceHandle(handle);
    }
}
