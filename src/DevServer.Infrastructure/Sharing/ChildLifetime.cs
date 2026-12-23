using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace DevServer.Infrastructure.Sharing;

/// <summary>
/// Ties a program to this one: Windows ends it when the last handle to the job closes, which happens
/// however this application ends.
/// </summary>
internal sealed class ChildLifetime : IDisposable
{
    private const int ExtendedLimitInformation = 9;
    private const uint KillOnJobClose = 0x2000;

    private IntPtr _job;

    /// <summary>Starts the program. It is ended at once when Windows refuses to tie it to this one.</summary>
    /// <exception cref="Win32Exception">It could not be started, or not be tied.</exception>
    public static ChildLifetime Start(Process process)
    {
        var lifetime = new ChildLifetime { _job = CreateJobObjectW(IntPtr.Zero, null) };
        var limits = new Limits { Flags = KillOnJobClose };

        if (lifetime._job == IntPtr.Zero ||
            !SetInformationJobObject(lifetime._job, ExtendedLimitInformation, ref limits, Marshal.SizeOf<Limits>()))
        {
            var error = new Win32Exception();
            lifetime.Dispose();
            throw error;
        }

        process.Start();

        if (!AssignProcessToJobObject(lifetime._job, process.Handle))
        {
            var error = new Win32Exception();
            process.Kill(entireProcessTree: true);
            lifetime.Dispose();
            throw error;
        }

        return lifetime;
    }

    public void Dispose()
    {
        if (_job != IntPtr.Zero)
        {
            _ = CloseHandle(_job);
            _job = IntPtr.Zero;
        }
    }

    /// <summary>JOBOBJECT_EXTENDED_LIMIT_INFORMATION on 64-bit Windows, of which one field is used.</summary>
    [StructLayout(LayoutKind.Explicit, Size = 144)]
    private struct Limits
    {
        [FieldOffset(16)]
        public uint Flags;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateJobObjectW(IntPtr attributes, string? name);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetInformationJobObject(IntPtr job, int kind, ref Limits information, int length);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr handle);
}
