using DevServer.Core.Configuration;
using DevServer.Core.Results;

namespace DevServer.Core.Abstractions;

/// <summary>
/// Loads, validates, exposes and persists Application Configuration.
/// </summary>
/// <remarks>
/// 05-CONFIGURATION_SYSTEM.md requires the application to load configuration when
/// required, validate it before applying changes, persist it between sessions, and
/// reject invalid values. All four are expressed here.
/// </remarks>
public interface IApplicationSettingsService
{
    /// <summary>
    /// The settings currently in effect. Always valid: an invalid file is never applied.
    /// </summary>
    ApplicationSettings Current { get; }

    /// <summary>
    /// Raised after <see cref="Current"/> changes, so consumers react instead of polling.
    /// </summary>
    event EventHandler<ApplicationSettings>? Changed;

    /// <summary>
    /// Loads settings from storage. Called once during startup.
    /// </summary>
    /// <remarks>
    /// Never throws for a missing, unreadable or invalid file: startup must not fail
    /// because of a settings file (14-SOLUTION_ARCHITECTURE.md §14.2, stage 5). Such a
    /// file is preserved for diagnosis, defaults are applied, and the condition is
    /// returned as a problem alongside a usable value.
    /// </remarks>
    Task<OperationResult<ApplicationSettings>> LoadAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Validates a proposed change and, if it is acceptable, applies and persists it.
    /// </summary>
    /// <remarks>
    /// Invalid settings are rejected whole and <see cref="Current"/> is left untouched —
    /// a half-applied configuration set is exactly the partial state Rule 13 exists to
    /// prevent.
    /// </remarks>
    Task<OperationResult> UpdateAsync(
        Func<ApplicationSettings, ApplicationSettings> change,
        CancellationToken cancellationToken = default);
}
