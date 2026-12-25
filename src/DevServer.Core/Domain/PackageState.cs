namespace DevServer.Core.Domain;

/// <summary>
/// Where a Package is in its lifecycle. The set is exactly the one
/// 03-PACKAGE_SYSTEM.md defines — neither extended nor reduced.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="Failed"/> earns its place: docs/history/13-IMPLEMENTATION_PLAN.md §13.5 requires that a
/// failed installation leave the Package visibly failed rather than silently
/// half-installed. A lifecycle without it forces the choice between lying (Ready) and
/// forgetting (Available), and both hide a partial state that Rule 13 requires to be
/// reported.
/// </para>
/// <para>
/// <see cref="Removed"/> is a recorded outcome rather than the absence of a record, so
/// Operation History can answer "what happened to it" after the fact.
/// </para>
/// </remarks>
public enum PackageState
{
    /// <summary>Known and installable, but not installed.</summary>
    Available = 0,

    /// <summary>The artifact is being retrieved.</summary>
    Downloading = 1,

    /// <summary>Placed on disk; not yet usable.</summary>
    Installed = 2,

    /// <summary>Installed, configured and usable.</summary>
    Ready = 3,

    /// <summary>A service this Package exposes is running.</summary>
    Running = 4,

    /// <summary>An update is in progress.</summary>
    Updating = 5,

    /// <summary>A repair is in progress.</summary>
    Repairing = 6,

    /// <summary>An operation failed and left the Package unusable.</summary>
    Failed = 7,

    /// <summary>Removed. Recorded rather than erased.</summary>
    Removed = 8,
}
