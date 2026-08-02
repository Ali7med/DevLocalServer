namespace DevServer.Core.Abstractions;

/// <summary>
/// Inspects the machine for an already-installed tool.
/// </summary>
/// <remarks>
/// <para>
/// CR-17's two stages are two methods here, and they are separate because they carry
/// different risk. <see cref="LocateAsync"/> only reads. <see cref="ProbeVersionAsync"/>
/// executes something — exactly one thing, the candidate the user already installed.
/// </para>
/// <para>
/// The plan arrives already resolved from the declaration, so this contract never sees
/// a declaration and the Core never learns what one looks like (Rule 3).
/// </para>
/// </remarks>
public interface IEnvironmentProbe
{
    /// <summary>
    /// Finds candidate installations. Reads only; runs nothing.
    /// </summary>
    Task<IReadOnlyList<LocatedCandidate>> LocateAsync(
        DiscoveryPlan plan,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Asks a located executable what version it is.
    /// </summary>
    /// <remarks>
    /// Returns null when the answer cannot be established. The caller reports "found,
    /// version unknown" rather than guessing — a detector that asserts what it cannot
    /// support does more damage than one that admits uncertainty (§13.1 rule 3).
    /// </remarks>
    Task<string?> ProbeVersionAsync(
        LocatedCandidate candidate,
        VersionProbe probe,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Where to look, resolved from a declaration into terms the Core understands.
/// </summary>
public sealed record DiscoveryPlan
{
    /// <summary>A platform folder role plus a path beneath it.</summary>
    public IReadOnlyList<(string Folder, string Relative)> WellKnown { get; init; } = [];

    /// <summary>Executable names to match on the user's search path.</summary>
    public IReadOnlyList<string> SearchPath { get; init; } = [];

    /// <summary>
    /// Current-user registry locations. The machine-wide hive is absent by design
    /// (CR-13): a machine-wide registration describes an installation this application
    /// must not assume it may manage.
    /// </summary>
    public IReadOnlyList<(string Key, string Value, string Relative)> CurrentUserRegistry { get; init; } = [];
}

/// <summary>Something that looks like an installation.</summary>
public sealed record LocatedCandidate
{
    /// <summary>The executable found, as an absolute path.</summary>
    public required string ExecutablePath { get; init; }

    /// <summary>The installation root the executable sits under.</summary>
    public required string Root { get; init; }

    /// <summary>Which source found it, for the report.</summary>
    public required string Source { get; init; }
}

/// <summary>How to ask a candidate its version.</summary>
public sealed record VersionProbe
{
    /// <summary>Relative to the located root.</summary>
    public required string Executable { get; init; }

    public required string Argument { get; init; }

    /// <summary>A regular expression with one capturing group.</summary>
    public required string Pattern { get; init; }

    public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(10);
}
