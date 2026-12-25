using System;
using System.Runtime.InteropServices;

namespace DevServer.ServiceHost;

/// <summary>
/// A Windows Job Object that takes its child down when the job's handle closes.
/// </summary>
/// <remarks>
/// <para>
/// <b>CR-37, and it answers a failure the stop relay cannot.</b> <see cref="ConsoleSignal"/>
/// handles a service that is <em>stopped</em>: the host is asked, relays the request to its
/// child and waits. It does nothing for a host that is <em>killed</em> — Task Manager, a
/// crash, an administrator ending the process — because a killed process runs no more code,
/// including the code that would end its child. The child then survives, orphaned, still
/// holding its port, and the next start of the service fails to bind for a reason nothing on
/// screen connects to the process that is actually holding it.
/// </para>
/// <para>
/// A Job Object with <c>JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE</c> makes that orphan impossible
/// rather than merely reportable. The kernel closes every handle a process holds when the
/// process dies, however it dies — so if the only handle to this job is held by the host, the
/// host's death closes the job, and closing a job with this limit terminates every process
/// assigned to it. The child goes down with the host it was launched under, and the port is
/// released, without a line of the host's own code having to run.
/// </para>
/// <para>
/// <b>The handle is held for the host's whole life, deliberately.</b> Closing it is what
/// triggers the kill, so it must not be closed while the child should still be running — not
/// by <see cref="IDisposable"/> at the wrong moment, and not by the garbage collector because
/// nothing kept a reference. The supervisor holds one as a field for exactly as long as it
/// holds the child, and closes it only as the host shuts down, by which point the stop relay
/// has already ended the child. A close after the child has already exited is harmless: there
/// is nothing left in the job to terminate.
/// </para>
/// <para>
/// <b>Assign the child the instant it starts, before it spawns anything.</b> Assignment is by
/// handle and covers the process and — because <c>JOB_OBJECT_LIMIT_SILENT_BREAKAWAY</c> is not
/// set — every process it goes on to create. A window between start and assignment is a window
/// in which the child could fork a worker that the job would never own, so the supervisor
/// assigns before it does anything else with the child. <c>php-cgi</c> spawning a pool of
/// workers is the exact case this protects.
/// </para>
/// <para>
/// <b>P/Invoke rather than a package</b>, the same trade <see cref="ConsoleSignal"/> makes:
/// three kernel32 entry points declared here and nowhere else, in an image whose whole value
/// is having almost no dependency surface.
/// </para>
/// </remarks>
internal sealed partial class JobObject : IDisposable
{
    /// <summary>
    /// <c>JobObjectExtendedLimitInformation</c>, the information class
    /// <see cref="SetInformationJobObject"/> is told the limit block belongs to.
    /// </summary>
    private const int JobObjectExtendedLimitInformation = 9;

    /// <summary>
    /// <c>JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE</c>: terminate everything in the job when the
    /// last handle to it closes. The whole reason this type exists.
    /// </summary>
    private const uint LimitKillOnJobClose = 0x00002000;

    /// <summary><c>JobObjectBasicProcessIdList</c>, from winnt.h.</summary>
    private const int JobObjectBasicProcessIdList = 3;

    /// <summary><c>ERROR_MORE_DATA</c>: the list is longer than the room for it.</summary>
    private const int ErrorMoreData = 234;

    private IntPtr _handle;

    private JobObject(IntPtr handle) => _handle = handle;

    /// <summary>
    /// Creates a job that will kill its members when this object is disposed or the process
    /// dies, or <see langword="null"/> when the platform would not create or configure one.
    /// </summary>
    /// <remarks>
    /// Null rather than throwing, so the caller degrades the way it does when a console cannot
    /// be attached: a warning that a killed host will orphan its child, not a failed service
    /// start. The protection is defence against an abnormal host death, and losing it is worse
    /// than a start that never happened only if the start never happening is the alternative —
    /// which it is not.
    /// </remarks>
    internal static JobObject? TryCreate()
    {
        var handle = CreateJobObjectW(IntPtr.Zero, null);

        if (handle == IntPtr.Zero)
        {
            return null;
        }

        // Only the kill-on-close bit. Every other limit a job can carry — memory, CPU, process
        // count — is a policy this image has no business setting on somebody else's tool, and
        // CR-34's one-shape rule says it must not; the point here is solely that the child does
        // not outlive the host.
        var information = new ExtendedLimitInformation
        {
            BasicLimitInformation = new BasicLimitInformation { LimitFlags = LimitKillOnJobClose },
        };

        var size = Marshal.SizeOf<ExtendedLimitInformation>();
        var buffer = Marshal.AllocHGlobal(size);

        try
        {
            Marshal.StructureToPtr(information, buffer, fDeleteOld: false);

            if (!SetInformationJobObject(handle, JobObjectExtendedLimitInformation, buffer, (uint)size))
            {
                _ = CloseHandle(handle);
                return null;
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }

        return new JobObject(handle);
    }

    /// <summary>Assigns one process to the job. Call before the process spawns children.</summary>
    /// <param name="processHandle">The child's process handle.</param>
    /// <returns>
    /// <see langword="true"/> when the child is in the job and will die with the host.
    /// <see langword="false"/> means it was not assigned and the caller says so rather than
    /// leaving the reader to believe a protection that is not there.
    /// </returns>
    internal bool TryAssign(IntPtr processHandle)
    {
        if (_handle == IntPtr.Zero || processHandle == IntPtr.Zero)
        {
            return false;
        }

        return AssignProcessToJobObject(_handle, processHandle);
    }

    /// <summary>
    /// Closes the job handle.
    /// </summary>
    /// <remarks>
    /// This is the trigger, not merely cleanup: closing the last handle to a
    /// kill-on-close job terminates whatever is still in it. Called as the host shuts down,
    /// after the stop relay has already ended the child, so on the ordinary path there is
    /// nothing left to terminate. On the abnormal path — the host killed outright — this never
    /// runs and the kernel closes the handle for us, which is precisely the case the job is
    /// here for.
    /// </remarks>
    public void Dispose()
    {
        if (_handle != IntPtr.Zero)
        {
            _ = CloseHandle(_handle);
            _handle = IntPtr.Zero;
        }
    }

    /// <summary>The ids of the processes that are in the job now. Empty when Windows does not say.</summary>
    internal unsafe int[] ProcessIds()
    {
        // Two numbers, and then one id for each process. One tool does not start this many; if it
        // did, the call fails and still gives the first of them.
        const int most = 512;
        var length = (2 * sizeof(uint)) + (most * sizeof(UIntPtr));
        var buffer = stackalloc byte[length];

        new Span<byte>(buffer, length).Clear();

        if (_handle == IntPtr.Zero ||
            (!QueryInformationJobObject(_handle, JobObjectBasicProcessIdList, (IntPtr)buffer, (uint)length, IntPtr.Zero) &&
             Marshal.GetLastPInvokeError() != ErrorMoreData))
        {
            return [];
        }

        var ids = new int[Math.Min(most, ((uint*)buffer)[1])];
        var listed = (UIntPtr*)(buffer + (2 * sizeof(uint)));

        for (var index = 0; index < ids.Length; index++)
        {
            ids[index] = (int)listed[index];
        }

        return ids;
    }

    /// <summary>Whether this very process is in the job. An id alone may be another program's by now.</summary>
    internal bool Contains(IntPtr processHandle) =>
        _handle != IntPtr.Zero && IsProcessInJob(processHandle, _handle, out var isIn) && isIn;

    [StructLayout(LayoutKind.Sequential)]
    private struct BasicLimitInformation
    {
        public long PerProcessUserTimeLimit;
        public long PerJobUserTimeLimit;
        public uint LimitFlags;
        public UIntPtr MinimumWorkingSetSize;
        public UIntPtr MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public UIntPtr Affinity;
        public uint PriorityClass;
        public uint SchedulingClass;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IoCounters
    {
        public ulong ReadOperationCount;
        public ulong WriteOperationCount;
        public ulong OtherOperationCount;
        public ulong ReadTransferCount;
        public ulong WriteTransferCount;
        public ulong OtherTransferCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ExtendedLimitInformation
    {
        public BasicLimitInformation BasicLimitInformation;
        public IoCounters IoInfo;
        public UIntPtr ProcessMemoryLimit;
        public UIntPtr JobMemoryLimit;
        public UIntPtr PeakProcessMemoryUsed;
        public UIntPtr PeakJobMemoryUsed;
    }

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial IntPtr CreateJobObjectW(IntPtr securityAttributes, string? name);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetInformationJobObject(
        IntPtr job,
        int informationClass,
        IntPtr information,
        uint informationLength);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool QueryInformationJobObject(
        IntPtr job,
        int informationClass,
        IntPtr information,
        uint informationLength,
        IntPtr returnLength);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsProcessInJob(IntPtr process, IntPtr job, [MarshalAs(UnmanagedType.Bool)] out bool result);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AssignProcessToJobObject(IntPtr job, IntPtr process);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(IntPtr handle);
}
