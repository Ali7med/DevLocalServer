using System.Buffers.Binary;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace DevServer.Infrastructure.Discovery;

/// <summary>Which process listens on a port. .NET lists the listeners and not their owners.</summary>
internal static class TcpListenerTable
{
    private const int AddressFamilyV4 = 2;
    private const int AddressFamilyV6 = 23;
    private const int OwnerPidListeners = 3;
    private const uint InsufficientBuffer = 122;

    /// <summary>The kernel's own process. It listens for every program that uses HTTP.sys.</summary>
    private const int SystemProcess = 4;

    /// <summary>The names of the programs listening on a port, each with its process number.</summary>
    public static IReadOnlyList<string> OwnersOf(int port) =>
    [
        .. Read(AddressFamilyV4, rowSize: 24, portOffset: 8, processOffset: 20)
            .Concat(Read(AddressFamilyV6, rowSize: 56, portOffset: 20, processOffset: 52))
            .Where(row => row.Port == port)
            .Select(row => row.Process)
            .Distinct()
            .Select(Describe),
    ];

    private static string Describe(int id)
    {
        if (id == SystemProcess)
        {
            return "Windows (IIS / HTTP.sys)";
        }

        try
        {
            using var process = Process.GetProcessById(id);
            return $"{process.ProcessName} ({id})";
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return id.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
    }

    private static List<(int Port, int Process)> Read(int family, int rowSize, int portOffset, int processOffset)
    {
        var rows = new List<(int, int)>();
        var size = 0;
        var status = GetExtendedTcpTable(IntPtr.Zero, ref size, false, family, OwnerPidListeners, 0);

        // The table can grow between asking for its size and reading it.
        for (var attempt = 0; attempt < 5 && status == InsufficientBuffer; attempt++)
        {
            var buffer = Marshal.AllocHGlobal(size);

            try
            {
                status = GetExtendedTcpTable(buffer, ref size, false, family, OwnerPidListeners, 0);

                if (status != 0)
                {
                    continue;
                }

                var count = Marshal.ReadInt32(buffer);

                for (var index = 0; index < count; index++)
                {
                    var row = buffer + 4 + (index * rowSize);
                    var port = BinaryPrimitives.ReverseEndianness((ushort)Marshal.ReadInt16(row + portOffset));
                    rows.Add((port, Marshal.ReadInt32(row + processOffset)));
                }
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }

        return rows;
    }

    [DllImport("iphlpapi.dll")]
    private static extern uint GetExtendedTcpTable(
        IntPtr table, ref int size, [MarshalAs(UnmanagedType.Bool)] bool sorted, int family, int kind, uint reserved);
}
