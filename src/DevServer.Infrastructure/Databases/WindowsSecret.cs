using System.Runtime.InteropServices;

namespace DevServer.Infrastructure.Databases;

/// <summary>Lets Windows lock a text to the signed-in user (DPAPI).</summary>
internal static class WindowsSecret
{
    /// <summary>Never asks anything.</summary>
    private const int NoWindow = 1;

    public static byte[] Protect(byte[] plain) => Convert(plain, protect: true);

    public static byte[] Unprotect(byte[] locked) => Convert(locked, protect: false);

    private static byte[] Convert(byte[] given, bool protect)
    {
        var memory = Marshal.AllocHGlobal(Math.Max(1, given.Length));
        var result = default(Blob);

        try
        {
            Marshal.Copy(given, 0, memory, given.Length);
            var from = new Blob { Length = given.Length, Data = memory };

            if (!(protect
                ? CryptProtectData(ref from, null, 0, 0, 0, NoWindow, ref result)
                : CryptUnprotectData(ref from, 0, 0, 0, 0, NoWindow, ref result)))
            {
                throw new ExternalException("Windows refused it", Marshal.GetLastPInvokeError());
            }

            var bytes = new byte[result.Length];
            Marshal.Copy(result.Data, bytes, 0, bytes.Length);

            return bytes;
        }
        finally
        {
            Marshal.FreeHGlobal(memory);

            if (result.Data != 0)
            {
                Marshal.FreeHGlobal(result.Data);
            }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Blob
    {
        public int Length;
        public nint Data;
    }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptProtectData(
        ref Blob from, string? description, nint entropy, nint reserved, nint prompt, int flags, ref Blob to);

    [DllImport("crypt32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptUnprotectData(
        ref Blob from, nint description, nint entropy, nint reserved, nint prompt, int flags, ref Blob to);
}
