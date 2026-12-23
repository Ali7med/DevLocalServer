using Microsoft.Win32;

// The one namespace in this assembly that does not follow its folder, and it must not be
// "brought into line". A namespace named DevServer.Infrastructure.Environment is found
// before System by every file under DevServer.Infrastructure, so Environment.NewLine and
// Environment.GetFolderPath stop compiling in Paths, in Storage, and in every file written
// after this one — a build break in code nobody touched, from a folder nobody read.
namespace DevServer.Infrastructure.Discovery;

/// <summary>
/// The three read-only facts CR-17's locating stage asks the operating system for.
/// </summary>
/// <remarks>
/// <para>
/// Kept apart from <see cref="WindowsEnvironmentProbe"/> because the probe's rules —
/// containment, de-duplication, one failing source never costing the other two — are the
/// part worth verifying, and none of them can be verified against the machine running
/// the tests. What a standard folder resolves to, what sits on the user's <c>PATH</c>
/// and what an installer recorded under the current user are all properties of that
/// machine. A probe that read them directly could only be exercised where the tools it
/// looks for happen to be installed, which is a suite that passes on the author's
/// machine and is deleted the first week it runs anywhere else (Rule 12).
/// </para>
/// <para>
/// Nothing in this contract decides anything. Every rule lives in the probe, so this
/// seam cannot become the place where the real machine and a test quietly disagree about
/// what discovery does.
/// </para>
/// </remarks>
internal interface IEnvironmentFacts
{
    /// <summary>
    /// Resolves a platform folder named by role, or null when the role is not one this
    /// platform names.
    /// </summary>
    /// <param name="role">A folder role as a declaration writes it, such as <c>LocalApplicationData</c>.</param>
    /// <returns>The absolute folder path, or null when the role is unknown.</returns>
    string? FolderPath(string role);

    /// <summary>
    /// The directories on the user's search path, in the order the system consults them.
    /// </summary>
    /// <returns>Zero or more directory paths, exactly as the environment states them.</returns>
    IReadOnlyList<string> SearchPathDirectories();

    /// <summary>
    /// Where a program of this name usually is when the search path of this process does not say so (CR-86).
    /// </summary>
    /// <param name="executable">The name of its file, such as <c>node.exe</c>.</param>
    IReadOnlyList<string> UsualDirectories(string executable);

    /// <summary>
    /// Reads a string value beneath <c>HKEY_CURRENT_USER</c>.
    /// </summary>
    /// <remarks>
    /// There is deliberately no machine-hive counterpart on this contract, and its absence
    /// is the enforcement rather than a comment about it. CR-13 confines this application
    /// to the user's own scope, so a machine-wide registration describes an installation
    /// it must not assume it may manage; a probe with no way to ask for one cannot come to
    /// depend on one by a later edit that looked harmless.
    /// </remarks>
    /// <param name="key">A key path beneath the current user's hive.</param>
    /// <param name="value">The value name to read.</param>
    /// <returns>The value's text, or null when the key or value is absent.</returns>
    string? CurrentUserRegistryValue(string key, string value);
}

/// <summary>
/// Answers <see cref="IEnvironmentFacts"/> from the running Windows session.
/// </summary>
/// <remarks>
/// <para>
/// Deliberately thin, and deliberately not defensive: a read that the machine refuses
/// throws here and is turned into a reported condition one level up, in the probe. That
/// is where §13.1 rule 4 applies — a failing source must not end the run, and the failure
/// must still be reported — and putting the same handling in both places would give two
/// answers to "did the registry source find nothing, or could it not look", which are the
/// two answers a caller must never have merged for it.
/// </para>
/// <para>
/// No absolute path appears in this file. Every location comes from
/// <see cref="System.Environment.GetFolderPath(System.Environment.SpecialFolder)"/> or
/// from the environment, because a path written here would be right on the machine it was
/// written on and wrong on a machine with a redirected profile or a non-standard system
/// drive.
/// </para>
/// </remarks>
internal sealed class WindowsEnvironmentFacts : IEnvironmentFacts
{
    /// <inheritdoc />
    /// <remarks>
    /// <para>
    /// The role is matched case-sensitively and never mapped to the nearest neighbour, for
    /// the reason <c>DeclarationTypeInvalid</c> gives: a near miss is a correction the
    /// declaration's author should make, and guessing at it would search a folder nobody
    /// declared.
    /// </para>
    /// <para>
    /// <c>DoNotVerify</c> because a role that resolves to a directory the user has never
    /// created is still the right place to look; the existence question is answered once,
    /// by the probe, against the executable itself. Without it the folder comes back as an
    /// empty string and the source reads as "not declared" rather than as "nothing there".
    /// </para>
    /// </remarks>
    public string? FolderPath(string role) =>
        System.Enum.TryParse<System.Environment.SpecialFolder>(role, ignoreCase: false, out var folder) &&
        System.Enum.IsDefined(folder)
            ? System.Environment.GetFolderPath(folder, System.Environment.SpecialFolderOption.DoNotVerify)
            : null;

    /// <inheritdoc />
    /// <remarks>
    /// Quotes are stripped because Windows permits a quoted <c>PATH</c> entry and carries
    /// the quotes through verbatim. Left in place they become part of the directory name,
    /// the resolved candidate never exists, and a tool that is genuinely on the user's path
    /// is reported as absent — a discovery failure with nothing to see in the log but a
    /// path that looks correct.
    /// </remarks>
    public IReadOnlyList<string> SearchPathDirectories()
    {
        var declared = System.Environment.GetEnvironmentVariable("PATH");

        if (string.IsNullOrEmpty(declared))
        {
            return [];
        }

        return Split(declared);
    }

    private static string[] Split(string? declared) =>
        (declared ?? string.Empty)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(entry => entry.Trim('"'))
            .Where(entry => entry.Length > 0)
            .ToArray();

    /// <inheritdoc />
    public IReadOnlyList<string> UsualDirectories(string executable)
    {
        var name = Path.GetFileNameWithoutExtension(executable);
        var programs = FolderPath("ProgramFiles")!;
        var programsX86 = FolderPath("ProgramFilesX86")!;
        var local = FolderPath("LocalApplicationData")!;
        var user = FolderPath("UserProfile")!;

        return
        [
            // As they are now. This process has them as they were when it started, so what was installed
            // since is missing from its own.
            .. Split(System.Environment.GetEnvironmentVariable("PATH", System.EnvironmentVariableTarget.User)),
            .. Split(System.Environment.GetEnvironmentVariable("PATH", System.EnvironmentVariableTarget.Machine)),

            // Of WinGet, Scoop and Chocolatey.
            Path.Combine(local, "Microsoft", "WinGet", "Links"),
            Path.Combine(programs, "WinGet", "Links"),
            Path.Combine(user, "scoop", "shims"),
            Path.Combine(FolderPath("CommonApplicationData")!, "chocolatey", "bin"),

            .. new[] { programs, programsX86, Path.Combine(local, "Programs"), user }
                .Where(root => root.Length > 0)
                .SelectMany(root => new[] { Path.Combine(root, name), Path.Combine(root, name, "bin") }),

            // Wherever it was put: one that runs says where it is.
            .. RunningFrom(name),
        ];
    }

    private static List<string> RunningFrom(string name)
    {
        var found = new List<string>();

        foreach (var process in System.Diagnostics.Process.GetProcessesByName(name))
        {
            using (process)
            {
                try
                {
                    if (Path.GetDirectoryName(process.MainModule?.FileName) is { Length: > 0 } directory)
                    {
                        found.Add(directory);
                    }
                }
                catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
                {
                    // Somebody else's, or over already.
                }
            }
        }

        return found;
    }

    /// <inheritdoc />
    /// <remarks>
    /// <see cref="Registry.CurrentUser"/> is the only base key this application opens, and
    /// this is the only place it is opened. Separators are normalized because a declaration
    /// writes paths with forward slashes throughout (`17` §4) and the registry accepts only
    /// backslashes — an unnormalized key is simply never found, which reads as "this tool
    /// is not installed" on every machine where it is.
    /// </remarks>
    public string? CurrentUserRegistryValue(string key, string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);

        using var opened = Registry.CurrentUser.OpenSubKey(key.Replace('/', '\\'), writable: false);

        return opened?.GetValue(value) as string;
    }
}
