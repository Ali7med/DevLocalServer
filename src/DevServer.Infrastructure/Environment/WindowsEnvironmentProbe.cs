using System.Text.RegularExpressions;
using DevServer.Core.Abstractions;
using DevServer.Infrastructure.Packages.Steps;
using Microsoft.Extensions.Logging;

// Named for what it does rather than for its folder — see WindowsEnvironmentFacts.cs for
// what an "Environment" namespace breaks in this assembly.
namespace DevServer.Infrastructure.Discovery;

/// <summary>
/// Finds tools already installed on this Windows session, in CR-17's two stages.
/// </summary>
/// <remarks>
/// <para>
/// The realization of <see cref="IEnvironmentProbe"/>. The two stages are two methods
/// because they carry different risk, and the split is what keeps the executing half
/// small: <see cref="LocateAsync"/> only reads, and <see cref="ProbeVersionAsync"/>
/// executes exactly one thing — the candidate locating already found on the user's own
/// machine, with a declared argument, no shell, no window and a timeout.
/// </para>
/// <para>
/// Every source is enumerated even when an earlier one failed. §13.1 rule 4: a failing
/// detector does not abort the run, and the failure is itself reported. An unreadable
/// registry key is a condition of the machine — a policy, a permission, a hive that is
/// not loaded — and treating it as a defect in this application would mean a user whose
/// registry is locked down is told nothing is installed, when what actually happened is
/// that one of three sources could not be consulted.
/// </para>
/// <para>
/// Nothing found is never reported as a version. §13.1 rule 3: a detector that asserts
/// what it cannot support does more damage than one that admits uncertainty, because the
/// user meets the consequence inside their own project rather than here.
/// </para>
/// </remarks>
internal sealed class WindowsEnvironmentProbe : IEnvironmentProbe
{
    /// <summary>The source name a candidate found beneath a standard folder carries.</summary>
    /// <remarks>
    /// These match the three source names of `17` §2 exactly. They are keys that travel
    /// into the report, so they are written once here rather than at each raise site,
    /// where a second spelling would silently create a fourth source in the user's view.
    /// </remarks>
    internal const string WellKnownSource = "wellKnown";

    /// <summary>The source name a candidate found on the user's search path carries.</summary>
    internal const string SearchPathSource = "path";

    /// <summary>The source name a candidate found through the current user's hive carries.</summary>
    internal const string RegistrySource = "registry";

    /// <summary>
    /// How long a declared pattern may run against a tool's output before it is abandoned.
    /// </summary>
    /// <remarks>
    /// A pattern arrives from a declaration and the text it runs against arrives from
    /// another vendor's program, so neither half is under this application's control. A
    /// pattern that backtracks catastrophically over a verbose tool's output would hang the
    /// discovery of every Package behind it, with no process to kill and nothing in the log
    /// — the one failure mode a timeout on the process cannot bound, because the process
    /// has already exited.
    /// </remarks>
    private static readonly TimeSpan PatternTimeout = TimeSpan.FromSeconds(2);

    private readonly IEnvironmentFacts _facts;
    private readonly ILogger<WindowsEnvironmentProbe> _log;

    /// <summary>Creates a probe over the given view of the machine.</summary>
    /// <param name="facts">Reads the folders, search path and current-user hive.</param>
    /// <param name="log">Where a source that could not be consulted is reported.</param>
    public WindowsEnvironmentProbe(IEnvironmentFacts facts, ILogger<WindowsEnvironmentProbe> log)
    {
        _facts = facts;
        _log = log;
    }

    /// <inheritdoc />
    /// <remarks>
    /// Reads only. Nothing on this path starts a process, writes a file or opens anything
    /// for writing, which is what makes it safe to run over three sources for every Package
    /// in the catalog without asking the user first.
    /// </remarks>
    public Task<IReadOnlyList<LocatedCandidate>> LocateAsync(
        DiscoveryPlan plan,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(plan);

        var found = new List<LocatedCandidate>();

        // Keyed on the executable, so a tool that is both under a standard folder and on
        // the user's PATH — the ordinary case for anything installed deliberately — is one
        // installation in the report rather than two. Two entries for one directory would
        // read as two copies to remove.
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        LocateBeneathStandardFolders(plan, found, seen, cancellationToken);
        LocateOnSearchPath(plan, found, seen, cancellationToken);
        LocateThroughCurrentUserRegistry(plan, found, seen, cancellationToken);

        _log.LogInformation("Located {Count} candidate installation(s)", found.Count);

        return Task.FromResult<IReadOnlyList<LocatedCandidate>>(found);
    }

    /// <inheritdoc />
    /// <remarks>
    /// <para>
    /// The whole of stage two. It runs one program: the one already located. Everything
    /// that makes that safe is delegated to <see cref="ProcessRunner"/> rather than
    /// rebuilt here — no shell, arguments as a separated list, no window, bounded capture
    /// and a timeout that kills the whole tree. A second process-launching path in this
    /// solution would be a second place for any one of those to be got wrong, and the one
    /// that was wrong would be the one nobody was reading.
    /// </para>
    /// <para>
    /// Every unhappy answer is null and none of them is an exception, because none of them
    /// is a defect: a tool that exits non-zero, hangs, is missing, or prints something the
    /// declared pattern does not recognize has told this application something true about
    /// the machine (§17.2 class 1). The caller turns null into "found, version unknown".
    /// </para>
    /// </remarks>
    public async Task<string?> ProbeVersionAsync(
        LocatedCandidate candidate,
        VersionProbe probe,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        ArgumentNullException.ThrowIfNull(probe);

        if (probe.Timeout <= TimeSpan.Zero)
        {
            // A non-positive bound is no bound (§15.3 rule 4). Running anyway would hand a
            // tool that never exits the rest of the user's session, and discovery is the
            // one operation the user did not ask for and is not watching.
            _log.LogWarning("Version probe for {Root} declares no usable timeout", candidate.Root);
            return null;
        }

        if (!TryResolveProbeExecutable(candidate, probe, out var executable))
        {
            _log.LogWarning(
                "Version probe executable {Executable} does not resolve inside {Root}",
                probe.Executable,
                candidate.Root);

            return null;
        }

        var outcome = await ProcessRunner.RunAsync(
                executable,
                [probe.Argument],
                Path.GetDirectoryName(executable),
                probe.Timeout,
                cancellationToken)
            .ConfigureAwait(false);

        if (outcome.Completion is not ProcessCompletion.Exited)
        {
            _log.LogWarning(
                "Version probe at {Root} ended as {Completion}: {Reason}",
                candidate.Root,
                outcome.Completion,
                outcome.StartFailure ?? "no further detail");

            return null;
        }

        if (outcome.ExitCode != 0)
        {
            // Its output is not read on a non-zero exit. A tool that failed may still have
            // printed a version-looking string — a usage banner naming the version it will
            // not run as — and reporting that as the installed version is precisely the
            // assertion §13.1 rule 3 says is worse than admitting the answer is unknown.
            _log.LogWarning(
                "Version probe at {Root} exited with {ExitCode}",
                candidate.Root,
                outcome.ExitCode);

            return null;
        }

        return Capture(outcome.Output, probe.Pattern, candidate.Root);
    }

    /// <summary>
    /// Looks beneath each declared standard folder for the declared relative executable.
    /// </summary>
    /// <param name="plan">The resolved plan.</param>
    /// <param name="found">Collects what was located.</param>
    /// <param name="seen">Executables already reported.</param>
    /// <param name="cancellationToken">Stops the scan when the caller cancels.</param>
    private void LocateBeneathStandardFolders(
        DiscoveryPlan plan,
        List<LocatedCandidate> found,
        HashSet<string> seen,
        CancellationToken cancellationToken)
    {
        foreach (var (role, relative) in plan.WellKnown)
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                var folder = _facts.FolderPath(role);

                if (string.IsNullOrEmpty(folder))
                {
                    _log.LogWarning("Discovery names folder role {Role}, which this platform does not have", role);
                    continue;
                }

                // Containment, not composition. The relative path arrives from a declaration
                // and `Path.Combine` discards its first argument when the second is rooted,
                // so a declared "..\\..\\Windows\\System32\\cmd.exe" would otherwise turn a
                // read-only scan of the user's own folder into a candidate this application
                // is willing to execute in stage two (§12.5, C37).
                if (!PathContainment.TryResolveWithin(folder, relative, out var executable))
                {
                    _log.LogWarning("Discovery path {Relative} resolves outside folder role {Role}", relative, role);
                    continue;
                }

                if (File.Exists(executable))
                {
                    Record(found, seen, executable, RootOf(executable), WellKnownSource);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Report(ex, WellKnownSource);
            }
        }
    }

    /// <summary>
    /// Looks for each declared executable name in each directory on the user's search path.
    /// </summary>
    /// <param name="plan">The resolved plan.</param>
    /// <param name="found">Collects what was located.</param>
    /// <param name="seen">Executables already reported.</param>
    /// <param name="cancellationToken">Stops the scan when the caller cancels.</param>
    private void LocateOnSearchPath(
        DiscoveryPlan plan,
        List<LocatedCandidate> found,
        HashSet<string> seen,
        CancellationToken cancellationToken)
    {
        if (plan.SearchPath.Count == 0)
        {
            return;
        }

        IReadOnlyList<string> directories;

        try
        {
            directories = _facts.SearchPathDirectories();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Report(ex, SearchPathSource);
            return;
        }

        foreach (var name in plan.SearchPath)
        {
            cancellationToken.ThrowIfCancellationRequested();

            // A search-path entry is a name, never a path. Admitting a separator would let
            // a declaration reach an arbitrary depth below any directory that happens to be
            // on the user's PATH, which is a location the declaration did not name and
            // §2 of `17` does not offer as a source.
            if (name.AsSpan().IndexOfAny('\\', '/') >= 0 || Path.IsPathRooted(name))
            {
                _log.LogWarning("Search-path entry {Name} is a path rather than an executable name", name);
                continue;
            }

            foreach (var directory in directories.Concat(Usual(name)))
            {
                cancellationToken.ThrowIfCancellationRequested();

                try
                {
                    if (PathContainment.TryResolveWithin(directory, name, out var executable) &&
                        File.Exists(executable))
                    {
                        Record(found, seen, executable, RootOf(executable), SearchPathSource);
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // One unusable PATH entry — a stale drive, a share that no longer
                    // answers — must not cost the user the rest of their search path. A
                    // developer's PATH accumulates these, and the ones that fail are never
                    // the ones the tool is actually in.
                    Report(ex, SearchPathSource);
                }
            }
        }
    }

    /// <summary>After the search path, so that the copy a terminal would run is the one that is named.</summary>
    private IReadOnlyList<string> Usual(string name)
    {
        try
        {
            return _facts.UsualDirectories(name);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Report(ex, SearchPathSource);
            return [];
        }
    }

    /// <summary>
    /// Reads each declared current-user value and looks for the executable beneath it.
    /// </summary>
    /// <remarks>
    /// The recorded value is a real installation root — the location the tool's own
    /// installer wrote down — which is why this is the one source whose root is not
    /// inferred from where the executable sits.
    /// </remarks>
    /// <param name="plan">The resolved plan.</param>
    /// <param name="found">Collects what was located.</param>
    /// <param name="seen">Executables already reported.</param>
    /// <param name="cancellationToken">Stops the scan when the caller cancels.</param>
    private void LocateThroughCurrentUserRegistry(
        DiscoveryPlan plan,
        List<LocatedCandidate> found,
        HashSet<string> seen,
        CancellationToken cancellationToken)
    {
        foreach (var (key, value, relative) in plan.CurrentUserRegistry)
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                var recorded = _facts.CurrentUserRegistryValue(key, value);

                if (string.IsNullOrWhiteSpace(recorded))
                {
                    continue;
                }

                if (!PathContainment.TryResolveWithin(recorded, relative, out var executable))
                {
                    _log.LogWarning("Registry-recorded path {Relative} resolves outside {Key}", relative, key);
                    continue;
                }

                if (File.Exists(executable))
                {
                    Record(found, seen, executable, Path.GetFullPath(recorded), RegistrySource);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Report(ex, RegistrySource);
            }
        }
    }

    /// <summary>
    /// Adds a candidate unless its executable has already been reported.
    /// </summary>
    /// <param name="found">Collects what was located.</param>
    /// <param name="seen">Executables already reported.</param>
    /// <param name="executable">The absolute executable path.</param>
    /// <param name="root">The installation root it sits under.</param>
    /// <param name="source">Which source found it.</param>
    private static void Record(
        List<LocatedCandidate> found,
        HashSet<string> seen,
        string executable,
        string root,
        string source)
    {
        if (!seen.Add(executable))
        {
            return;
        }

        found.Add(new LocatedCandidate
        {
            ExecutablePath = executable,
            Root = root,
            Source = source,
        });
    }

    /// <summary>Reports a source that could not be consulted, without ending the run.</summary>
    /// <remarks>
    /// A warning rather than an error, and scoped to the one source. §13.1 rule 4 requires
    /// the failure to be visible; grading it higher would make a locked-down registry read
    /// as a broken application at a moment when two other sources answered perfectly well.
    /// </remarks>
    /// <param name="ex">What the machine refused.</param>
    /// <param name="source">The source that could not be consulted.</param>
    private void Report(Exception ex, string source) =>
        _log.LogWarning(ex, "Discovery source {Source} could not be consulted", source);

    /// <summary>The installation root an executable found by scanning sits under.</summary>
    /// <remarks>
    /// The directory holding it. Nothing located by scanning carries a recorded root, so
    /// this is the only root there is evidence for — and inventing a deeper one by trimming
    /// segments the declaration did not name would put a root in the report that no source
    /// ever stated.
    /// </remarks>
    /// <param name="executable">An absolute executable path.</param>
    /// <returns>The directory containing it, or the path itself when it has no parent.</returns>
    private static string RootOf(string executable) =>
        Path.GetDirectoryName(executable) is { Length: > 0 } directory ? directory : executable;

    /// <summary>
    /// Decides which executable stage two actually runs.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A declaration measures <c>versionProbe.executable</c> from the root it knows the
    /// tool by — <c>bin/mariadbd.exe</c>, <c>cmd/git.exe</c> — while a <c>wellKnown</c> or
    /// <c>path</c> source names the executable in full, so locating it yields the directory
    /// that holds it and not the root the declaration had in mind. Resolving the declared
    /// path against that directory looks for <c>...\bin\bin\mariadbd.exe</c>, finds
    /// nothing, and every tool that keeps its executable in a subdirectory reports "version
    /// unknown" on every machine — a failure that reads as the user's environment being
    /// wrong when the two halves simply measured from different places.
    /// </para>
    /// <para>
    /// So the executable already located stands in, and only when it is the same program
    /// file by name. A declared path naming some <em>other</em> program is never quietly
    /// replaced by whatever happens to be there: that would let a probe declared for one
    /// tool report the version of a different one, which is worse than reporting nothing.
    /// </para>
    /// <para>
    /// Both candidates are containment-checked against the root. Stage two executes what
    /// this method returns, so it is the last place that can refuse a path that left the
    /// installation locating actually found.
    /// </para>
    /// </remarks>
    /// <param name="candidate">What locating found.</param>
    /// <param name="probe">The declared probe.</param>
    /// <param name="executable">The absolute executable to run; empty when there is none.</param>
    /// <returns>True when there is something safe to run.</returns>
    private static bool TryResolveProbeExecutable(
        LocatedCandidate candidate,
        VersionProbe probe,
        out string executable)
    {
        executable = string.Empty;

        try
        {
            if (PathContainment.TryResolveWithin(candidate.Root, probe.Executable, out var declared) &&
                File.Exists(declared))
            {
                executable = declared;
                return true;
            }

            if (!string.Equals(
                    Path.GetFileName(probe.Executable),
                    Path.GetFileName(candidate.ExecutablePath),
                    StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            var located = Path.GetFullPath(candidate.ExecutablePath);

            if (!PathContainment.IsWithin(located, PathContainment.Terminate(candidate.Root)) ||
                !File.Exists(located))
            {
                return false;
            }

            executable = located;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                      or ArgumentException or NotSupportedException
                                      or PathTooLongException)
        {
            // An unusable path is an answer, not a defect: the names being resolved came
            // from a declaration and from the machine, and neither is this application's
            // to guarantee (§17.2 class 1).
            return false;
        }
    }

    /// <summary>
    /// Reads the version out of what the tool printed, or admits it could not.
    /// </summary>
    /// <remarks>
    /// The first capturing group and nothing else. Falling back to the whole match would
    /// report <c>git version 2.47.1</c> as a version string, which then fails to compare
    /// against every version the catalog holds — an unusable answer that looks like a
    /// successful detection, where null looks like exactly what it is.
    /// </remarks>
    /// <param name="output">Everything the tool wrote.</param>
    /// <param name="pattern">The declared expression, with one capturing group.</param>
    /// <param name="root">The candidate's root, for the log.</param>
    /// <returns>The captured version, or null.</returns>
    private string? Capture(string output, string pattern, string root)
    {
        try
        {
            var match = Regex.Match(output, pattern, RegexOptions.CultureInvariant, PatternTimeout);

            if (!match.Success || match.Groups.Count < 2)
            {
                _log.LogWarning("Version probe output at {Root} did not match the declared pattern", root);
                return null;
            }

            var captured = match.Groups[1].Value.Trim();

            return captured.Length > 0 ? captured : null;
        }
        catch (Exception ex) when (ex is ArgumentException or RegexMatchTimeoutException)
        {
            // An expression the engine will not compile, or one that ran too long against
            // this tool's output. Both are the declaration's problem and neither is worth a
            // guess in its place.
            _log.LogWarning(ex, "Declared version pattern could not be applied at {Root}", root);
            return null;
        }
    }
}
