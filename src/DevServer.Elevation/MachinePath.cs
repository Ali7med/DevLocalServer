using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace DevServer.Elevation;

/// <summary>Puts one directory on the machine's search path, or takes it off.</summary>
/// <remarks>
/// Every other entry comes back exactly as it was written. <c>Environment.GetEnvironmentVariable</c> answers with
/// <c>%JAVA_HOME%\bin</c> already replaced by today's folder, and <c>SetEnvironmentVariable</c> stores plain text, in
/// which Windows replaces nothing: together they would freeze such an entry, for every program and every user.
/// Written again here rather than shared with the unelevated side, because this executable references nothing.
/// </remarks>
internal static class MachinePath
{
    private const string Variable = "Path";

    private const string KeyName = @"SYSTEM\CurrentControlSet\Control\Session Manager\Environment";

    /// <remarks>
    /// <b>Front, and this is the one place where front actually means first.</b> Windows resolves the machine block
    /// before the user block, so this is what makes the requested version the one a shell runs, which the user block
    /// could never do (CR-32).
    /// </remarks>
    internal static int Add(string directory) => Change(stored => With(stored, directory));

    /// <remarks>Absent is success. The requested state is the state that holds.</remarks>
    internal static int Remove(string directory) => Change(stored => Without(stored, directory));

    private static int Change(Func<string, string> change)
    {
        using (var key = Registry.LocalMachine.OpenSubKey(KeyName, writable: true))
        {
            if (key is null)
            {
                return Program.NotWritable;
            }

            if (!Rewrite(key, change))
            {
                return Program.Ok;
            }
        }

        // Tells Explorer, so that a terminal opened from now on has the new path. Bounded, and its answer ignored: a
        // window that does not reply must not fail a completed write.
        _ = SendMessageTimeout(HwndBroadcast, WmSettingChange, 0, "Environment", 0, 1000, out _);

        return Program.Ok;
    }

    /// <summary>Whether there was anything to write. The key is given, so that a test can use one of its own.</summary>
    internal static bool Rewrite(RegistryKey key, Func<string, string> change)
    {
        var stored = key.GetValue(Variable, null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string ?? string.Empty;
        var changed = change(stored);

        if (changed == stored)
        {
            return false;
        }

        key.SetValue(Variable, changed, RegistryValueKind.ExpandString);

        return true;
    }

    internal static string With(string stored, string directory) => Join([directory, .. Others(stored, directory)]);

    internal static string Without(string stored, string directory)
    {
        var kept = Others(stored, directory);

        return kept.Length == Entries(stored).Length ? stored : Join(kept);
    }

    private static string[] Others(string stored, string directory) =>
        [.. Entries(stored).Where(entry => !Same(entry, directory))];

    private static string[] Entries(string stored) =>
        stored.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static string Join(IEnumerable<string> entries) => string.Join(Path.PathSeparator, entries);

    /// <summary>Whether two entries name the same directory, however each is written.</summary>
    private static bool Same(string left, string right) =>
        string.Equals(Comparable(left), Comparable(right), StringComparison.OrdinalIgnoreCase);

    private static string Comparable(string entry) =>
        Environment.ExpandEnvironmentVariables(entry).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

    private const nint HwndBroadcast = 0xffff;

    private const uint WmSettingChange = 0x001A;

    [DllImport("user32.dll", EntryPoint = "SendMessageTimeoutW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint SendMessageTimeout(
        nint window, uint message, nint wParam, string lParam, uint flags, uint timeout, out nint result);
}
