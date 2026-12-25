using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace DevServer.Infrastructure.Projects;

/// <summary>Where a path really leads, after every link in it.</summary>
internal static class RealPath
{
    private const uint ShareEverything = 7;
    private const uint OpenExisting = 3;

    /// <summary>Without it Windows opens no folder.</summary>
    private const uint BackupSemantics = 0x02000000;

    /// <summary>Whether a file or folder is there and is really inside a folder, which may be reached by a link itself.</summary>
    public static bool IsInside(string folder, string path) =>
        Of(folder) is { } root && Of(path) is { } real &&
        real.StartsWith(Path.TrimEndingDirectorySeparator(root) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    /// <returns>Null when there is nothing, or nothing that may be opened.</returns>
    private static string? Of(string path)
    {
        // Only asked where it is, so that a file another program holds is no exception.
        using var handle = CreateFile(path, 0, ShareEverything, 0, OpenExisting, BackupSemantics, 0);

        if (handle.IsInvalid)
        {
            return null;
        }

        var text = new char[512];
        var length = GetFinalPathNameByHandle(handle, text, (uint)text.Length, 0);

        if (length > text.Length)
        {
            text = new char[length];
            length = GetFinalPathNameByHandle(handle, text, (uint)text.Length, 0);
        }

        return length == 0 || length > text.Length ? null : new string(text, 0, (int)length);
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern SafeFileHandle CreateFile(
        string name, uint access, uint share, nint security, uint disposition, uint flags, nint template);

    [DllImport("kernel32.dll", EntryPoint = "GetFinalPathNameByHandleW", CharSet = CharSet.Unicode, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint GetFinalPathNameByHandle(SafeFileHandle file, [Out] char[] path, uint length, uint flags);
}
