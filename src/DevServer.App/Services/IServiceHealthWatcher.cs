namespace DevServer.App.Services;

/// <summary>
/// Watches every registered service for the two conditions the status icon exists to
/// surface: one running while something it requires is not, and one this session started
/// that has since died on its own.
/// </summary>
/// <remarks>
/// <para>
/// <b>Not a second Service Manager.</b> Every fact this reads — <c>TerminatedUnexpectedly</c>,
/// <c>RequirementNotRunning</c>, <c>IsRegistered</c> — is a member of
/// <see cref="DevServer.Core.Modules.ServiceManager.ServiceReport"/>, the exact shape
/// <c>ServicesViewModel</c> and <c>ServersViewModel</c> already read theirs from
/// (<c>IServiceOperations.StatusAsync</c>). Nothing here re-derives what "impaired" means;
/// it reads the same two booleans those screens already read off the same report.
/// </para>
/// <para>
/// <b>Why this polls when nothing else in the application does.</b> There is no push path
/// anywhere in this solution — no event on <c>IServiceOperations</c>, no
/// <c>DispatcherTimer</c> in the presentation layer — every screen reads on navigation or
/// after a command completes. A tray icon has no navigation to hang a read off, so
/// something has to ask the machine on its own schedule for the icon to be "live" at all.
/// This is that something, and it exists in exactly one place: <see cref="TrayIconService"/>
/// starts and stops the one instance the container holds, and nothing else polls
/// independently.
/// </para>
/// </remarks>
public interface IServiceHealthWatcher : IDisposable
{
    /// <summary>
    /// Raised whenever the answer changes. Not raised on the user-interface thread — see
    /// <see cref="TrayIconService"/> for the marshalling this requires.
    /// </summary>
    event EventHandler<ServiceHealthSnapshot>? HealthChanged;

    /// <summary>
    /// Raised once for each time servers end by themselves, with their names. Not for those that had ended before this
    /// began to look, and not on the user-interface thread.
    /// </summary>
    event EventHandler<IReadOnlyList<string>>? Ended;

    /// <summary>The most recently observed answer.</summary>
    ServiceHealthSnapshot Current { get; }

    /// <summary>Begins polling. Idempotent — a second call does nothing.</summary>
    void Start();
}

/// <summary>What kind of problem a red <see cref="ServiceHealthSnapshot"/> is reporting.</summary>
/// <remarks>
/// Closed rather than a bare bool, because the tray tooltip has to say which of the two it
/// is (`11`: never colour-only) and the two read as different sentences.
/// </remarks>
public enum ServiceHealthProblemKind
{
    /// <summary>Nothing wrong. The only value a healthy snapshot carries.</summary>
    None = 0,

    /// <summary>This session started it and it is no longer running (CR-34 consequence 4).</summary>
    Terminated = 1,

    /// <summary>Running, while a service it requires is not (CR-40 consequence 1).</summary>
    Impaired = 2,
}

/// <summary>One answer to "is anything registered actually wrong right now".</summary>
public sealed record ServiceHealthSnapshot
{
    public required bool IsHealthy { get; init; }

    /// <summary>Which service the problem is about. Null when healthy.</summary>
    public string? ServiceDisplayName { get; init; }

    public ServiceHealthProblemKind Problem { get; init; } = ServiceHealthProblemKind.None;

    /// <summary>
    /// The default and every empty answer. "No problems" is green — including nothing
    /// registered yet, which is the ordinary state of a fresh install.
    /// </summary>
    public static ServiceHealthSnapshot Healthy { get; } = new() { IsHealthy = true };
}
