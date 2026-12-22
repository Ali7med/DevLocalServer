using System.IO;
using System.Runtime.InteropServices;
using DevServer.Core.Abstractions;
using DevServer.Core.Results;
using Microsoft.Win32;

// Discovery rather than Environment, matching WindowsEnvironmentProbe beside it: a
// namespace named Environment shadows System.Environment for every file in the assembly,
// which is exactly the type this class is built on.
namespace DevServer.Infrastructure.Discovery;

/// <summary>
/// Reads and writes the user's <c>PATH</c> through the user environment block.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="EnvironmentVariableTarget.User"/> writes under <c>HKEY_CURRENT_USER</c>,
/// which is the hive CR-13's boundary permits. Nothing here touches the machine block, and
/// a standard user needs no privilege for any of it.
/// </para>
/// <para>
/// Reads the stored value rather than <c>Environment.GetEnvironmentVariable</c> without a
/// target: the process's own <c>PATH</c> is the machine and user blocks already combined
/// and expanded, so writing that back would copy every machine entry into the user's own
/// block permanently.
/// </para>
/// </remarks>
public sealed class UserPathRegistry : IUserPathRegistry
{
    private const string Variable = "PATH";

    private readonly string _keyName;

    public UserPathRegistry()
        : this("Environment")
    {
    }

    /// <summary>For a test, which must never write the search path of whoever runs it.</summary>
    internal UserPathRegistry(string keyName) => _keyName = keyName;

    /// <inheritdoc />
    public bool Contains(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);

        return Entries().Any(entry => SamePath(entry, directory));
    }

    /// <inheritdoc />
    public OperationResult Register(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);

        try
        {
            var entries = Entries();

            // Every existing spelling of this directory is dropped before the new one goes
            // on, rather than only skipping when one matches. A path that accumulated
            // "C:\x" and "C:\x\" would otherwise keep both, and the one that resolves would
            // depend on which was written first.
            var kept = entries.Where(entry => !SamePath(entry, directory));

            Write([directory, .. kept]);

            return OperationResult.Success();
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return OperationResult.Failure(Problem.Error(
                ProblemCodes.UserPathNotWritable,
                component: directory,
                detail: ex.Message));
        }
    }

    /// <inheritdoc />
    public OperationResult Remove(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);

        try
        {
            var entries = Entries();
            var kept = entries.Where(entry => !SamePath(entry, directory)).ToArray();

            // Nothing to do is success. The requested state already holds, and reporting a
            // failure would make a repeated removal look like a defect.
            if (kept.Length != entries.Length)
            {
                Write(kept);
            }

            return OperationResult.Success();
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return OperationResult.Failure(Problem.Error(
                ProblemCodes.UserPathNotWritable,
                component: directory,
                detail: ex.Message));
        }
    }

    /// <inheritdoc />
    public ShadowedCommand? Shadowing(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);

        if (!Directory.Exists(directory))
        {
            return null;
        }

        // What a shell could actually run from here. Windows resolves these three and
        // nothing else, so a directory of libraries and one .phar shadows nobody and is
        // shadowed by nobody.
        var commands = Directory
            .EnumerateFiles(directory)
            .Select(Path.GetFileName)
            .Where(name => name is not null && Runnable(name))
            .ToArray();

        if (commands.Length == 0)
        {
            return null;
        }

        // The effective order, machine block first — which is the whole point. Reproduced
        // here rather than read from the process's own PATH because that one is a snapshot
        // taken at launch, and the question is about what a shell started now would find.
        foreach (var (candidate, machineWide) in SearchOrder())
        {
            if (SamePath(candidate, directory))
            {
                // Reached our own entry without a match: nothing earlier answers, so nothing
                // shadows it.
                return null;
            }

            foreach (var command in commands)
            {
                if (Exists(candidate, command!))
                {
                    return new ShadowedCommand(command!, candidate, machineWide);
                }
            }
        }

        return null;
    }

    private static bool Runnable(string name) =>
        name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
        name.EndsWith(".bat", StringComparison.OrdinalIgnoreCase) ||
        name.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase);

    private static bool Exists(string directory, string command)
    {
        try
        {
            return File.Exists(Path.Combine(directory, command));
        }
        catch (ArgumentException)
        {
            // A malformed entry on someone's PATH is their problem and not a reason to fail
            // a question about a different directory.
            return false;
        }
    }

    /// <summary>Every search-path entry in the order Windows resolves them.</summary>
    /// <remarks>
    /// Machine block, then user block. That order is the finding CR-32 records: an entry
    /// this application writes is in the second block and can never outrank the first.
    /// </remarks>
    private IEnumerable<(string Directory, bool MachineWide)> SearchOrder()
    {
        foreach (var entry in Split(
            System.Environment.GetEnvironmentVariable(Variable, EnvironmentVariableTarget.Machine)))
        {
            yield return (entry, true);
        }

        foreach (var entry in Entries())
        {
            yield return (System.Environment.ExpandEnvironmentVariables(entry), false);
        }
    }

    private static string[] Split(string? path) =>
        (path ?? string.Empty)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>The user's entries exactly as stored, with variables left as they are written.</summary>
    /// <remarks>
    /// Read raw because they are written back. Windows itself stores
    /// <c>%USERPROFILE%\AppData\Local\Microsoft\WindowsApps</c> here, and the framework's own
    /// accessor returns it expanded: saving that would replace every variable in the user's
    /// path with today's value of it, in entries this application was never asked to touch.
    /// </remarks>
    private string[] Entries()
    {
        using var key = Registry.CurrentUser.OpenSubKey(_keyName);

        return Split(key?.GetValue(Variable, null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string);
    }

    private void Write(IEnumerable<string> entries)
    {
        using (var key = Registry.CurrentUser.CreateSubKey(_keyName))
        {
            // The kind Windows itself uses for a path. Stored as plain text, an entry holding a
            // variable would stop resolving.
            key.SetValue(Variable, string.Join(Path.PathSeparator, entries), RegistryValueKind.ExpandString);
        }

        // Tells Explorer, so that a terminal opened from now on has the new path. Bounded, and
        // its answer ignored: a window that does not reply must not fail a completed write.
        _ = SendMessageTimeout(HwndBroadcast, WmSettingChange, 0, "Environment", 0, 1000, out _);
    }

    private const nint HwndBroadcast = 0xffff;

    private const uint WmSettingChange = 0x001A;

    [DllImport("user32.dll", EntryPoint = "SendMessageTimeoutW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint SendMessageTimeout(
        nint window, uint message, nint wParam, string lParam, uint flags, uint timeout, out nint result);

    /// <summary>Whether two entries name the same directory.</summary>
    /// <remarks>
    /// Trailing separators removed and compared case-insensitively, because Windows paths
    /// are both. Comparing the raw text would let one directory appear on the path several
    /// times under spellings the operating system considers identical.
    /// </remarks>
    private static bool SamePath(string left, string right) =>
        string.Equals(
            Comparable(left),
            Comparable(right),
            StringComparison.OrdinalIgnoreCase);

    private static string Comparable(string entry) =>
        System.Environment.ExpandEnvironmentVariables(entry)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
}
