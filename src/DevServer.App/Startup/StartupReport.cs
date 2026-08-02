using DevServer.Core.Results;

namespace DevServer.App.Startup;

/// <summary>
/// What happened while the application started.
/// </summary>
/// <remarks>
/// <para>
/// 14-SOLUTION_ARCHITECTURE.md §14.3 rule 4: a degraded startup stage must never degrade
/// silently — the condition has to be visible to the user, not only present in the log.
/// This is the record the shell reads to satisfy that.
/// </para>
/// <para>
/// Populated once, during startup, and read afterwards.
/// </para>
/// </remarks>
public sealed class StartupReport
{
    private readonly List<Problem> _notices = [];

    /// <summary>Conditions reported by startup stages that continued in a degraded state.</summary>
    public IReadOnlyList<Problem> Notices => _notices;

    /// <summary>True when logging was successfully configured.</summary>
    public bool LoggingReady { get; internal set; }

    /// <summary>True when Application Configuration was loaded from a valid file.</summary>
    public bool ConfigurationReady { get; internal set; }

    /// <summary>True when the operational store opened and reached its current schema.</summary>
    public bool StorageReady { get; internal set; }

    /// <summary>The schema version the operational store is at.</summary>
    public int StorageSchemaVersion { get; internal set; }

    internal void Add(IEnumerable<Problem> problems) => _notices.AddRange(problems);
}
