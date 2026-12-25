using System.ComponentModel;
using System.Runtime.InteropServices;

namespace DevServer.EndToEnd.Windowed;

/// <summary>
/// A desktop of Windows that nobody looks at. A window on it takes the keyboard from nobody and covers nothing, it finds
/// no taskbar to put an icon beside, and its menus and questions can be opened as they are.
/// </summary>
internal static class OwnDesktop
{
    private const uint AllRights = 0x10000000;

    /// <summary>For the calling thread, which must not have a window yet. Windows removes it with the program.</summary>
    public static void Enter()
    {
        var desktop = CreateDesktopW($"DevServer end to end {Environment.ProcessId}", null, IntPtr.Zero, 0, AllRights, IntPtr.Zero);

        if (desktop == IntPtr.Zero)
        {
            throw new Win32Exception();
        }

        // .NET has already prepared the thread for windows, which made a hidden one, and a thread with a window stays
        // where that is.
        CoUninitialize();
        var hasMoved = SetThreadDesktop(desktop);
        var why = Marshal.GetLastPInvokeError();
        Marshal.ThrowExceptionForHR(CoInitializeEx(IntPtr.Zero, 2));

        if (!hasMoved)
        {
            throw new Win32Exception(why);
        }
    }

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateDesktopW(string name, string? device, IntPtr mode, uint flags, uint rights, IntPtr security);

    [DllImport("ole32.dll")]
    private static extern void CoUninitialize();

    [DllImport("ole32.dll")]
    private static extern int CoInitializeEx(IntPtr reserved, uint kind);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetThreadDesktop(IntPtr desktop);
}
