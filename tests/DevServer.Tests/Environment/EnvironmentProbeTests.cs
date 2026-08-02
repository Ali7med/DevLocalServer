using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using DevServer.Core.Abstractions;
using DevServer.Infrastructure.Discovery;
using DevServer.Tests.Support;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

// Named for what it does rather than for its folder: a namespace called
// DevServer.Tests.Environment is found before System by every file in this project, and
// Environment.GetFolderPath — which several tests here depend on — would stop compiling.
namespace DevServer.Tests.Discovery;

/// <summary>
/// That CR-17's two stages behave the same on every machine that runs them.
/// </summary>
/// <remarks>
/// <para>
/// Nothing here depends on what is installed on the machine running it. Locating is
/// exercised against a tool this suite creates in a temporary directory and a view of the
/// environment it supplies, because a test that passes only where Git happens to be
/// installed reports the state of the author's laptop rather than the state of the code —
/// and it fails in CI, where it is then deleted rather than fixed (Rule 12).
/// </para>
/// <para>
/// Confirming genuinely has to run a program, so it runs one this suite copied into its
/// own temporary directory. The copied program is a Windows component located through
/// <see cref="System.Environment.GetFolderPath(System.Environment.SpecialFolder)"/> at run
/// time, never a path written into this file, and it is used only for behaviour every
/// executable shares: exiting zero and printing its argument, exiting non-zero, and taking
/// longer than it is given.
/// </para>
/// </remarks>
public sealed class EnvironmentProbeTests
{
    private const string Role = "TestFolder";

    // ---------------------------------------------------------------------------------
    // Stage one — locating.
    // ---------------------------------------------------------------------------------

    [Fact]
    public async Task A_candidate_beneath_a_standard_folder_is_found()
    {
        using var directory = new TemporaryDirectory();

        var executable = Tool(directory, "Programs", "tool", "tool.exe");

        var found = await Locate(
            new DiscoveryPlan { WellKnown = [(Role, "Programs/tool/tool.exe")] },
            new FakeEnvironmentFacts { Folders = { [Role] = directory.Path } });

        var candidate = Assert.Single(found);

        Assert.Equal(executable, candidate.ExecutablePath);
        Assert.Equal(Path.GetDirectoryName(executable), candidate.Root);
        Assert.Equal("wellKnown", candidate.Source);
    }

    [Fact]
    public async Task A_standard_folder_that_holds_nothing_reports_nothing()
    {
        // "Nothing is installed" and "the search failed" are answers the caller must never
        // have merged for it, so the empty case is pinned as deliberately as the found one.
        using var directory = new TemporaryDirectory();

        var found = await Locate(
            new DiscoveryPlan { WellKnown = [(Role, "Programs/tool/tool.exe")] },
            new FakeEnvironmentFacts { Folders = { [Role] = directory.Path } });

        Assert.Empty(found);
    }

    [Fact]
    public async Task A_folder_role_this_platform_does_not_have_finds_nothing_and_throws_nothing()
    {
        using var directory = new TemporaryDirectory();

        Tool(directory, "Programs", "tool", "tool.exe");

        var found = await Locate(
            new DiscoveryPlan { WellKnown = [("NotAFolderRole", "Programs/tool/tool.exe")] },
            new FakeEnvironmentFacts());

        Assert.Empty(found);
    }

    [Fact]
    public async Task An_executable_on_the_search_path_is_found()
    {
        using var directory = new TemporaryDirectory();

        var executable = Tool(directory, "bin", "tool.exe");

        var found = await Locate(
            new DiscoveryPlan { SearchPath = ["tool.exe"] },
            new FakeEnvironmentFacts { SearchPath = [Path.GetDirectoryName(executable)!] });

        var candidate = Assert.Single(found);

        Assert.Equal(executable, candidate.ExecutablePath);
        Assert.Equal("path", candidate.Source);
    }

    [Fact]
    public async Task A_search_path_entry_that_is_a_path_rather_than_a_name_is_refused()
    {
        // The declared entry is a name; a separator would let it reach an arbitrary depth
        // below any directory that happens to be on the user's PATH — a location no source
        // in `17` §2 offers, reached without the declaration ever naming it.
        using var directory = new TemporaryDirectory();

        Tool(directory, "bin", "nested", "tool.exe");

        var found = await Locate(
            new DiscoveryPlan { SearchPath = ["nested/tool.exe"] },
            new FakeEnvironmentFacts { SearchPath = [Path.Combine(directory.Path, "bin")] });

        Assert.Empty(found);
    }

    [Fact]
    public async Task A_candidate_outside_the_searched_root_is_not_reported_as_if_it_were_inside_one()
    {
        // The executable genuinely exists, so nothing here is prevented by the file simply
        // being absent. What is prevented is a declared relative path climbing out of the
        // folder it was measured from and handing stage two something to execute that no
        // declared source ever named (§12.5, C37).
        using var directory = new TemporaryDirectory();

        var outside = Tool(directory, "outside", "tool.exe");
        var searched = Path.Combine(directory.Path, "searched");

        Directory.CreateDirectory(searched);
        Assert.True(File.Exists(outside));

        var found = await Locate(
            new DiscoveryPlan { WellKnown = [(Role, "../outside/tool.exe")] },
            new FakeEnvironmentFacts { Folders = { [Role] = searched } });

        Assert.Empty(found);
    }

    [Fact]
    public async Task A_candidate_recorded_under_the_current_user_is_found_at_the_root_that_was_recorded()
    {
        // The one source whose root is not inferred: the installer wrote the location down,
        // so it is evidence rather than a guess from where the executable happens to sit.
        using var directory = new TemporaryDirectory();

        var recorded = Path.Combine(directory.Path, "Recorded");
        var executable = Tool(directory, "Recorded", "cmd", "tool.exe");

        var found = await Locate(
            new DiscoveryPlan { CurrentUserRegistry = [("Software/Vendor", "InstallPath", "cmd/tool.exe")] },
            new FakeEnvironmentFacts { RegistryValues = { ["Software/Vendor\\InstallPath"] = recorded } });

        var candidate = Assert.Single(found);

        Assert.Equal(executable, candidate.ExecutablePath);
        Assert.Equal(Path.GetFullPath(recorded), candidate.Root);
        Assert.Equal("registry", candidate.Source);
    }

    [Fact]
    public async Task One_installation_reached_by_two_sources_is_reported_once()
    {
        // The ordinary shape for anything installed deliberately. Two entries for one
        // directory would read to the user as two copies to remove.
        using var directory = new TemporaryDirectory();

        var executable = Tool(directory, "bin", "tool.exe");

        var found = await Locate(
            new DiscoveryPlan
            {
                WellKnown = [(Role, "bin/tool.exe")],
                SearchPath = ["tool.exe"],
            },
            new FakeEnvironmentFacts
            {
                Folders = { [Role] = directory.Path },
                SearchPath = [Path.GetDirectoryName(executable)!],
            });

        Assert.Equal("wellKnown", Assert.Single(found).Source);
    }

    [Fact]
    public async Task A_source_that_cannot_be_consulted_does_not_end_the_run_and_is_reported()
    {
        // §13.1 rule 4. A registry the machine will not let this application read is a
        // condition of that machine — a policy, a permission, a hive that is not loaded —
        // and a user whose registry is locked down must not be told that nothing is
        // installed when two of the three sources answered perfectly well.
        using var directory = new TemporaryDirectory();

        var executable = Tool(directory, "bin", "tool.exe");
        var log = new RecordingLogger<WindowsEnvironmentProbe>();

        var probe = new WindowsEnvironmentProbe(
            new FakeEnvironmentFacts
            {
                Folders = { [Role] = directory.Path },
                RegistryThrows = new UnauthorizedAccessException("the hive is not readable"),
            },
            log);

        var found = await probe.LocateAsync(new DiscoveryPlan
        {
            CurrentUserRegistry = [("Software/Vendor", "InstallPath", "tool.exe")],
            WellKnown = [(Role, "bin/tool.exe")],
        });

        Assert.Equal(executable, Assert.Single(found).ExecutablePath);

        // Reported, not swallowed: the contract returns candidates and cannot carry a
        // Problem, so the log is the channel, and a failure that reached neither would be
        // indistinguishable from a source that looked and found nothing.
        Assert.Contains(log.Warnings, entry =>
            entry.Contains("registry", StringComparison.Ordinal) &&
            entry.Contains(nameof(UnauthorizedAccessException), StringComparison.Ordinal));
    }

    // ---------------------------------------------------------------------------------
    // The machine hive.
    // ---------------------------------------------------------------------------------

    [Fact]
    public void The_plan_this_probe_accepts_cannot_name_the_machine_hive()
    {
        // The first of the two things that keep HKEY_LOCAL_MACHINE out: there is no way to
        // ask for it. CR-13 confines this application to the user's own scope, and a
        // machine-wide registration describes an installation it must not assume it may
        // manage — so the plan carries a current-user list and no counterpart.
        var registryProperties = typeof(DiscoveryPlan)
            .GetProperties()
            .Select(property => property.Name)
            .Where(name => name.Contains("Registry", StringComparison.Ordinal))
            .ToArray();

        Assert.Equal(["CurrentUserRegistry"], registryProperties);

        Assert.DoesNotContain(
            typeof(DiscoveryPlan).GetProperties(),
            property => property.Name.Contains("Machine", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void The_machine_hive_is_never_read()
    {
        // The second, and the one that holds against a later edit: every member of
        // Microsoft.Win32 that the whole Infrastructure assembly references, read out of its
        // metadata. A reflection check over the seam would only prove the shape of the
        // contract; this proves what the compiled code actually reaches for, so opening a
        // machine key anywhere in this assembly fails here rather than shipping.
        var referenced = RegistryMembersReferencedByInfrastructure();

        // The base key is reached at all — otherwise a probe that had quietly stopped
        // reading the registry would pass this test by referencing nothing.
        Assert.Contains("Registry.CurrentUser", referenced);

        foreach (var beyondTheUser in new[]
                 {
                     "Registry.LocalMachine",
                     "Registry.ClassesRoot",
                     "Registry.Users",
                     "Registry.CurrentConfig",
                     "Registry.PerformanceData",
                     "RegistryKey.OpenBaseKey",
                     "RegistryKey.OpenRemoteBaseKey",
                 })
        {
            Assert.DoesNotContain(beyondTheUser, referenced);
        }
    }

    // ---------------------------------------------------------------------------------
    // Stage two — confirming.
    // ---------------------------------------------------------------------------------

    [Fact]
    public async Task A_version_probe_whose_pattern_matches_returns_the_captured_version()
    {
        using var directory = new TemporaryDirectory();

        var executable = CopyRunnableTool(directory, "attrib.exe");
        var marker = Path.Combine(directory.Path, "tool-9.8.7.marker");

        await File.WriteAllTextAsync(marker, string.Empty);

        var version = await Probe(
            Candidate(executable, directory.Path),
            new VersionProbe
            {
                Executable = "bin/tool.exe",
                Argument = marker,
                Pattern = @"tool-(\d+\.\d+\.\d+)",
            });

        Assert.Equal("9.8.7", version);
    }

    [Fact]
    public async Task A_version_probe_whose_pattern_does_not_match_returns_null_rather_than_a_guess()
    {
        // §13.1 rule 3. Anything else here — the whole match, the first number in the
        // output, the version the catalog was hoping for — is an assertion this application
        // cannot support, and the user would meet it as a defect inside their own project.
        using var directory = new TemporaryDirectory();

        var executable = CopyRunnableTool(directory, "attrib.exe");
        var marker = Path.Combine(directory.Path, "tool-9.8.7.marker");

        await File.WriteAllTextAsync(marker, string.Empty);

        var version = await Probe(
            Candidate(executable, directory.Path),
            new VersionProbe
            {
                Executable = "bin/tool.exe",
                Argument = marker,
                Pattern = @"nothing-this-tool-prints-(\d+)",
            });

        Assert.Null(version);
    }

    [Fact]
    public async Task An_executable_named_from_a_root_deeper_than_the_one_located_still_answers()
    {
        // A declaration measures versionProbe.executable from the root it knows the tool by
        // ("bin/mariadbd.exe"), while a wellKnown or path source names the executable in
        // full and yields the directory holding it. Resolved naively that looks for
        // ...\bin\bin\tool.exe and finds nothing, so every tool that keeps its executable in
        // a subdirectory would report "version unknown" on every machine.
        using var directory = new TemporaryDirectory();

        var executable = CopyRunnableTool(directory, "attrib.exe");
        var marker = Path.Combine(directory.Path, "tool-4.5.6.marker");

        await File.WriteAllTextAsync(marker, string.Empty);

        var version = await Probe(
            Candidate(executable, Path.GetDirectoryName(executable)!),
            new VersionProbe
            {
                Executable = "bin/tool.exe",
                Argument = marker,
                Pattern = @"tool-(\d+\.\d+\.\d+)",
            });

        Assert.Equal("4.5.6", version);
    }

    [Fact]
    public async Task A_probe_that_names_a_missing_executable_is_reported_not_thrown()
    {
        using var directory = new TemporaryDirectory();

        var executable = CopyRunnableTool(directory, "attrib.exe");
        var log = new RecordingLogger<WindowsEnvironmentProbe>();

        var version = await Probe(
            Candidate(executable, directory.Path),
            new VersionProbe
            {
                Executable = "bin/absent.exe",
                Argument = "-",
                Pattern = @"tool-(\d+)",
            },
            log);

        Assert.Null(version);
        Assert.NotEmpty(log.Warnings);
    }

    [Fact]
    public async Task A_probe_that_exits_non_zero_is_reported_not_thrown()
    {
        // Its output is deliberately not read. A tool that failed may still have printed a
        // version-looking string in a usage banner, and reporting that as the installed
        // version is the assertion §13.1 rule 3 calls worse than admitting uncertainty.
        using var directory = new TemporaryDirectory();

        var executable = CopyRunnableTool(directory, "ping.exe");
        var log = new RecordingLogger<WindowsEnvironmentProbe>();

        var version = await Probe(
            Candidate(executable, directory.Path),
            new VersionProbe
            {
                Executable = "bin/tool.exe",
                Argument = "-not-an-option",
                Pattern = @"(\d+\.\d+\.\d+)",
            },
            log);

        Assert.Null(version);
        Assert.NotEmpty(log.Warnings);
    }

    [Fact]
    public async Task A_probe_that_exceeds_its_timeout_is_reported_not_thrown()
    {
        using var directory = new TemporaryDirectory();

        var executable = CopyRunnableTool(directory, "ping.exe");
        var log = new RecordingLogger<WindowsEnvironmentProbe>();

        var version = await Probe(
            Candidate(executable, directory.Path),
            new VersionProbe
            {
                Executable = "bin/tool.exe",
                Argument = "127.0.0.1",
                Pattern = @"(\d+\.\d+\.\d+)",
                Timeout = TimeSpan.FromMilliseconds(250),
            },
            log);

        Assert.Null(version);
        Assert.NotEmpty(log.Warnings);
    }

    [Fact]
    public async Task A_probe_declared_with_no_usable_bound_runs_nothing()
    {
        // §15.3 rule 4: a non-positive bound is no bound. Running anyway would hand a tool
        // that never exits the rest of a session the user did not ask to spend on discovery.
        using var directory = new TemporaryDirectory();

        var executable = CopyRunnableTool(directory, "ping.exe");

        var version = await Probe(
            Candidate(executable, directory.Path),
            new VersionProbe
            {
                Executable = "bin/tool.exe",
                Argument = "127.0.0.1",
                Pattern = @"(\d+\.\d+\.\d+)",
                Timeout = TimeSpan.Zero,
            });

        Assert.Null(version);
    }

    [Fact]
    public async Task A_candidate_that_cannot_be_confirmed_is_still_a_candidate()
    {
        // The other half of "found, version unknown": locating already answered, and a
        // confirmation that fails must not retract it. The caller composes the two, and it
        // can only do so if the first one still stands.
        using var directory = new TemporaryDirectory();

        var executable = CopyRunnableTool(directory, "attrib.exe");
        var facts = new FakeEnvironmentFacts { Folders = { [Role] = directory.Path } };
        var probe = new WindowsEnvironmentProbe(facts, NullLogger<WindowsEnvironmentProbe>.Instance);

        var found = await probe.LocateAsync(new DiscoveryPlan { WellKnown = [(Role, "bin/tool.exe")] });
        var candidate = Assert.Single(found);

        Assert.Equal(executable, candidate.ExecutablePath);

        var version = await probe.ProbeVersionAsync(
            candidate,
            new VersionProbe { Executable = "bin/absent.exe", Argument = "-", Pattern = "(.+)" });

        Assert.Null(version);
    }

    // ---------------------------------------------------------------------------------
    // Fixtures.
    // ---------------------------------------------------------------------------------

    /// <summary>Runs stage one over a supplied view of the machine.</summary>
    /// <param name="plan">Where to look.</param>
    /// <param name="facts">The machine, as this test states it.</param>
    /// <returns>What was located.</returns>
    private static Task<IReadOnlyList<LocatedCandidate>> Locate(DiscoveryPlan plan, IEnvironmentFacts facts) =>
        new WindowsEnvironmentProbe(facts, NullLogger<WindowsEnvironmentProbe>.Instance).LocateAsync(plan);

    /// <summary>Runs stage two against one candidate.</summary>
    /// <param name="candidate">What locating found.</param>
    /// <param name="declared">The declared probe.</param>
    /// <param name="log">Where a refusal is reported.</param>
    /// <returns>The confirmed version, or null.</returns>
    private static Task<string?> Probe(
        LocatedCandidate candidate,
        VersionProbe declared,
        ILogger<WindowsEnvironmentProbe>? log = null) =>
        new WindowsEnvironmentProbe(
                new FakeEnvironmentFacts(),
                log ?? NullLogger<WindowsEnvironmentProbe>.Instance)
            .ProbeVersionAsync(candidate, declared);

    /// <summary>A candidate as locating would have reported it.</summary>
    /// <param name="executable">The absolute executable path.</param>
    /// <param name="root">The root it sits under.</param>
    /// <returns>The candidate.</returns>
    private static LocatedCandidate Candidate(string executable, string root) => new()
    {
        ExecutablePath = executable,
        Root = root,
        Source = "wellKnown",
    };

    /// <summary>Creates an empty file that stands in for an installed executable.</summary>
    /// <remarks>
    /// Empty because stage one only ever reads: what makes something a candidate is that it
    /// is where a declared source said it would be, not what is inside it.
    /// </remarks>
    /// <param name="directory">The temporary directory to build inside.</param>
    /// <param name="segments">The path beneath it, one element per segment.</param>
    /// <returns>The absolute path of the file created.</returns>
    private static string Tool(TemporaryDirectory directory, params string[] segments)
    {
        var full = Path.GetFullPath(Path.Combine([directory.Path, .. segments]));

        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, string.Empty);

        return full;
    }

    /// <summary>
    /// Places a program that really runs at <c>bin/tool.exe</c> inside the temporary root.
    /// </summary>
    /// <remarks>
    /// A copy of a Windows component, found through the system folder at run time rather
    /// than written down, because no path belonging to one machine may appear in a source
    /// file. It stands in for an installed tool only in the ways every executable is alike
    /// — printing its argument, exiting, taking time — so nothing here depends on the
    /// component itself beyond its being present on Windows.
    /// </remarks>
    /// <param name="directory">The temporary directory to build inside.</param>
    /// <param name="component">The component to copy.</param>
    /// <returns>The absolute path of the copy.</returns>
    private static string CopyRunnableTool(TemporaryDirectory directory, string component)
    {
        var source = Path.Combine(
            System.Environment.GetFolderPath(System.Environment.SpecialFolder.System),
            component);

        Assert.True(File.Exists(source), $"{component} is expected on every Windows installation");

        var target = Path.GetFullPath(Path.Combine(directory.Path, "bin", "tool.exe"));

        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.Copy(source, target);

        return target;
    }

    /// <summary>
    /// Every <c>Microsoft.Win32</c> member the Infrastructure assembly references, as
    /// <c>Type.Member</c>.
    /// </summary>
    /// <remarks>
    /// Read out of the assembly's own metadata rather than by reflecting over members,
    /// because a base key is opened inside a method body: it appears in no signature, so a
    /// member-level check reports the type as clean while it reads whatever it likes. The
    /// same reasoning as <c>TypeReferenceScanner</c>, one level finer — the question here is
    /// not which types are touched but which members.
    /// </remarks>
    /// <returns>The distinct member references.</returns>
    private static IReadOnlySet<string> RegistryMembersReferencedByInfrastructure()
    {
        var located = typeof(WindowsEnvironmentProbe).Assembly.Location;

        Assert.False(string.IsNullOrEmpty(located), "the assembly under test must be on disk to be read");

        using var stream = File.OpenRead(located);
        using var portable = new PEReader(stream);

        var metadata = portable.GetMetadataReader();
        var referenced = new HashSet<string>(StringComparer.Ordinal);

        foreach (var handle in metadata.MemberReferences)
        {
            var member = metadata.GetMemberReference(handle);

            if (member.Parent.Kind is not HandleKind.TypeReference)
            {
                continue;
            }

            var parent = metadata.GetTypeReference((TypeReferenceHandle)member.Parent);

            if (!string.Equals(metadata.GetString(parent.Namespace), "Microsoft.Win32", StringComparison.Ordinal))
            {
                continue;
            }

            referenced.Add($"{metadata.GetString(parent.Name)}.{metadata.GetString(member.Name)}");
        }

        return referenced;
    }

    /// <summary>A machine this suite states rather than discovers.</summary>
    /// <remarks>
    /// The seam that makes locating answerable the same way everywhere. Without it these
    /// tests would assert on the folders, search path and hive of whatever machine happened
    /// to run them.
    /// </remarks>
    private sealed class FakeEnvironmentFacts : IEnvironmentFacts
    {
        /// <summary>Folder roles this stated machine has.</summary>
        public Dictionary<string, string> Folders { get; } = new(StringComparer.Ordinal);

        /// <summary>Directories on this stated machine's search path.</summary>
        public IReadOnlyList<string> SearchPath { get; init; } = [];

        /// <summary>Recorded values, keyed as <c>key\value</c>.</summary>
        public Dictionary<string, string> RegistryValues { get; } = new(StringComparer.Ordinal);

        /// <summary>When set, the hive refuses to be read — the §13.1 rule 4 case.</summary>
        public Exception? RegistryThrows { get; init; }

        /// <inheritdoc />
        public string? FolderPath(string role) => Folders.GetValueOrDefault(role);

        /// <inheritdoc />
        public IReadOnlyList<string> SearchPathDirectories() => SearchPath;

        /// <inheritdoc />
        public string? CurrentUserRegistryValue(string key, string value) =>
            RegistryThrows is not null
                ? throw RegistryThrows
                : RegistryValues.GetValueOrDefault($"{key}\\{value}");
    }

    /// <summary>Keeps what was reported, so a test can assert it was.</summary>
    /// <remarks>
    /// <see cref="IEnvironmentProbe"/> returns candidates and a version; it has no channel
    /// for a <c>Problem</c>, so the log is where a source that could not be consulted is
    /// reported. Asserting only that the run continued would pass just as well for a probe
    /// that swallowed the failure in silence, which is the outcome §13.1 rule 4 forbids.
    /// </remarks>
    /// <typeparam name="T">The category the logger belongs to.</typeparam>
    private sealed class RecordingLogger<T> : ILogger<T>
    {
        /// <summary>Everything reported at warning or above, with its exception type.</summary>
        public List<string> Warnings { get; } = [];

        /// <inheritdoc />
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        /// <inheritdoc />
        public bool IsEnabled(LogLevel logLevel) => true;

        /// <inheritdoc />
        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            ArgumentNullException.ThrowIfNull(formatter);

            if (logLevel >= LogLevel.Warning)
            {
                Warnings.Add($"{formatter(state, exception)} {exception?.GetType().Name}");
            }
        }
    }
}
