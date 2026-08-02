namespace DevServer.Packages.Declarations;

/// <summary>
/// How an already-installed copy of this tool is found, per CR-17.
/// </summary>
/// <remarks>
/// Two stages with different risk, kept apart deliberately. <b>Locating</b> is
/// read-only and executes nothing. <b>Confirming</b> executes exactly one thing — the
/// candidate the user already installed — and only after it has been located through
/// one of the declared sources.
/// </remarks>
public sealed record DiscoveryDeclaration
{
    /// <summary>A standard folder plus a relative path beneath it.</summary>
    public IReadOnlyList<WellKnownLocation> WellKnown { get; init; } = [];

    /// <summary>Executable names to look for on the user's search path.</summary>
    public IReadOnlyList<string> SearchPath { get; init; } = [];

    /// <summary>
    /// Locations recorded by an installer under the current user.
    /// </summary>
    /// <remarks>
    /// The machine-wide hive is deliberately not a source. CR-13 confines this
    /// application to the user's own scope, and a machine-wide registration describes an
    /// installation it must not assume it may manage.
    /// </remarks>
    public IReadOnlyList<CurrentUserRegistryLocation> Registry { get; init; } = [];

    /// <summary>How the version of a located candidate is confirmed.</summary>
    public VersionProbeDeclaration? VersionProbe { get; init; }
}

/// <summary>A standard folder and a path beneath it.</summary>
public sealed record WellKnownLocation
{
    /// <summary>The platform folder, named by role rather than by path.</summary>
    public required string Folder { get; init; }

    public required string Relative { get; init; }
}

/// <summary>A value under the current user's hive that records an install location.</summary>
public sealed record CurrentUserRegistryLocation
{
    public required string Key { get; init; }

    public required string Value { get; init; }

    /// <summary>The executable, relative to the location the value holds.</summary>
    public required string Relative { get; init; }
}

/// <summary>
/// How to ask a located executable what version it is.
/// </summary>
/// <remarks>
/// Bounded and captured: no shell, no window, separated arguments, and a timeout. A
/// candidate that is located but cannot be confirmed is reported as found with an
/// unknown version — never guessed (14-SOLUTION_ARCHITECTURE.md §13.1 rule 3).
/// </remarks>
public sealed record VersionProbeDeclaration
{
    /// <summary>Relative to the located root.</summary>
    public required string Executable { get; init; }

    public required string Argument { get; init; }

    /// <summary>A regular expression with one capturing group: the version.</summary>
    public required string Pattern { get; init; }

    public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(10);
}
