using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace DevServer.EndToEnd;

/// <summary>
/// A Windows job holding this process and everything it starts, directly or not. It answers
/// "what did this run leave behind" without guessing from names, and Windows ends whatever is
/// in it if this process is killed.
/// </summary>
internal sealed class ProcessGroup
{
    private const int BasicProcessIdList = 3;
    private const int ExtendedLimitInformation = 9;
    private const uint KillOnJobClose = 0x2000;
    private const int MaximumListed = 256;

    // Never closed: closing it would end this process too.
    private readonly IntPtr _job;

    private ProcessGroup(IntPtr job) => _job = job;

    /// <summary>Puts this process in a new job. Everything started from now on is in it.</summary>
    public static ProcessGroup Enter()
    {
        var job = CreateJobObjectW(IntPtr.Zero, null);
        var limits = new ExtendedLimits { Basic = { LimitFlags = KillOnJobClose } };

        if (job == IntPtr.Zero ||
            !SetInformationJobObject(job, ExtendedLimitInformation, ref limits, Marshal.SizeOf<ExtendedLimits>()) ||
            !AssignProcessToJobObject(job, GetCurrentProcess()))
        {
            throw new Win32Exception();
        }

        return new ProcessGroup(job);
    }

    /// <summary>Waits for every process this run started to end, and returns those that did not.</summary>
    public async Task<IReadOnlyList<int>> RemainingAsync(TimeSpan patience)
    {
        var waited = Stopwatch.StartNew();
        var remaining = Others();

        while (remaining.Count > 0 && waited.Elapsed < patience)
        {
            await Task.Delay(100);
            remaining = Others();
        }

        return remaining;
    }

    /// <summary>Ends the given processes if they are still in this run's job.</summary>
    public void Kill(IReadOnlyList<int> processes)
    {
        foreach (var id in processes.Intersect(Others()))
        {
            try
            {
                using var process = Process.GetProcessById(id);
                process.Kill();
                process.WaitForExit(5000);
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Win32Exception)
            {
                // Already gone, or going.
            }
        }
    }

    public static string Describe(IReadOnlyList<int> processes) => string.Join(", ", processes.Select(id =>
    {
        try
        {
            using var process = Process.GetProcessById(id);
            return $"{process.ProcessName} ({id})";
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return id.ToString();
        }
    }));

    private List<int> Others()
    {
        // Two 32-bit counts, then one pointer-sized id per process.
        var size = 8 + (MaximumListed * IntPtr.Size);
        var buffer = Marshal.AllocHGlobal(size);

        try
        {
            if (!QueryInformationJobObject(_job, BasicProcessIdList, buffer, size, IntPtr.Zero))
            {
                throw new Win32Exception();
            }

            return
            [
                .. Enumerable.Range(0, Marshal.ReadInt32(buffer, 4))
                    .Select(index => (int)Marshal.ReadIntPtr(buffer, 8 + (index * IntPtr.Size)))
                    .Where(id => id != Environment.ProcessId),
            ];
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BasicLimits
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
    private struct ExtendedLimits
    {
        public BasicLimits Basic;
        public ulong ReadOperationCount;
        public ulong WriteOperationCount;
        public ulong OtherOperationCount;
        public ulong ReadTransferCount;
        public ulong WriteTransferCount;
        public ulong OtherTransferCount;
        public UIntPtr ProcessMemoryLimit;
        public UIntPtr JobMemoryLimit;
        public UIntPtr PeakProcessMemoryUsed;
        public UIntPtr PeakJobMemoryUsed;
    }

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateJobObjectW(IntPtr security, string? name);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetInformationJobObject(IntPtr job, int kind, ref ExtendedLimits value, int size);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryInformationJobObject(IntPtr job, int kind, IntPtr value, int size, IntPtr written);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();
}
