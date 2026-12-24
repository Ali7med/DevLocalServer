using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace DevServer.Infrastructure.Projects;

/// <summary>How much the Recycle Bin of a folder's drive takes.</summary>
/// <remarks>
/// Windows says beforehand that it will use the bin "if possible", and says so for a folder that is far too
/// large as well. That one it then deletes for good. So the limit the user set in Windows is read here.
/// </remarks>
internal static class RecycleBinRoom
{
    private const long Megabyte = 1024 * 1024;

    private const string Bins = @"Software\Microsoft\Windows\CurrentVersion\Explorer\BitBucket\Volume\";
    private const string Policies = @"Software\Microsoft\Windows\CurrentVersion\Policies\Explorer";

    /// <summary>The longest path that everything in Windows can read.</summary>
    private const int LongestPath = 259;

    /// <summary>What Windows is set to. Null is not set.</summary>
    /// <param name="Megabytes">The most the bin of this drive may hold.</param>
    /// <param name="DeletesAtOnce">The bin of this drive is turned off.</param>
    /// <param name="Percent">The most it may hold of any drive, set by who manages the computer.</param>
    /// <param name="IsForbidden">Who manages the computer turned the bin off.</param>
    internal sealed record Settings(int? Megabytes = null, bool DeletesAtOnce = false, int? Percent = null, bool IsForbidden = false);

    /// <summary>In bytes, and 0 where there is no Recycle Bin, as on a network drive.</summary>
    public static long Of(string folder) => Of(folder, Read);

    internal static long Of(string folder, Func<string, Settings> read)
    {
        var (root, volume) = (new char[LongestPath + 1], new char[64]);

        // A network drive has no name of its own here, and neither has a folder that stands in for a drive.
        if (folder.StartsWith(@"\\", StringComparison.Ordinal) ||
            !GetVolumePathNameW(folder, root, root.Length) ||
            !GetVolumeNameForVolumeMountPointW(TextOf(root), volume, volume.Length) ||
            !GetDiskFreeSpaceExW(TextOf(root), out _, out var size, out _))
        {
            return 0;
        }

        // \\?\Volume{...}\ is known to the settings as {...}.
        var name = TextOf(volume);

        return Room(size, read(name[name.IndexOf('{')..(name.IndexOf('}') + 1)]));
    }

    /// <summary>What a bin takes at most, on a drive of this size.</summary>
    internal static long Room(long drive, Settings settings) =>
        settings.IsForbidden || settings.DeletesAtOnce ? 0
        : settings.Percent is { } percent ? drive / 100 * Math.Clamp(percent, 0, 100)
        : settings.Megabytes is { } megabytes ? (uint)megabytes * Megabyte

        // Windows itself starts with a little more than this.
        : drive / 20;

    /// <summary>
    /// Whether a bin with this much room can take the folder. One with a path that is too long for it is
    /// deleted for good as well.
    /// </summary>
    public static bool Takes(string folder, long room)
    {
        var directory = new DirectoryInfo(folder);

        // Of a link only the link goes.
        if (room <= 0 || directory.LinkTarget is not null)
        {
            return room > 0;
        }

        foreach (var entry in directory.EnumerateFileSystemInfos("*", new EnumerationOptions
        {
            RecurseSubdirectories = true,
            AttributesToSkip = FileAttributes.ReparsePoint,
        }))
        {
            room -= entry is FileInfo file ? file.Length : 0;

            if (room < 0 || entry.FullName.Length > LongestPath)
            {
                return false;
            }
        }

        return true;
    }

    private static Settings Read(string volume)
    {
        using var bin = Registry.CurrentUser.OpenSubKey(Bins + volume);
        using var policies = Registry.CurrentUser.OpenSubKey(Policies);

        return new Settings(
            bin?.GetValue("MaxCapacity") as int?,
            bin?.GetValue("NukeOnDelete") is int and not 0,
            policies?.GetValue("RecycleBinSize") as int?,
            policies?.GetValue("NoRecycleFiles") is int and not 0);
    }

    private static string TextOf(char[] text) => new(text, 0, Array.IndexOf(text, '\0'));

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetVolumePathNameW(string path, [Out] char[] root, int length);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetVolumeNameForVolumeMountPointW(string root, [Out] char[] volume, int length);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetDiskFreeSpaceExW(string root, out long available, out long size, out long free);
}
