using System.IO;
using DevServer.Core.Results;

namespace DevServer.Core.Configuration;

/// <summary>
/// Validates Application Configuration before it is applied.
/// </summary>
/// <remarks>
/// <para>
/// 05-CONFIGURATION_SYSTEM.md: the application shall validate configuration before
/// applying changes and shall reject invalid configuration values. This type is where
/// that judgement lives, and it lives in the Core because it is independent of both
/// storage and presentation.
/// </para>
/// <para>
/// Path checks here are pure string inspection — no file system access — so the Core
/// keeps its independence (14-SOLUTION_ARCHITECTURE.md §3.2). Whether the location
/// actually exists and is writable is an Infrastructure concern.
/// </para>
/// </remarks>
public static class ApplicationSettingsValidator
{
    /// <summary>
    /// Returns every problem found. An empty list means the settings may be applied.
    /// </summary>
    public static IReadOnlyList<Problem> Validate(ApplicationSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var problems = new List<Problem>();

        if (settings.SettingsVersion is < 1 or > ApplicationSettings.CurrentSettingsVersion)
        {
            // A file from a newer build is not readable by this one. Reported, never
            // silently overwritten.
            problems.Add(Problem.Warning(
                ProblemCodes.SettingsUnsupportedVersion,
                component: nameof(ApplicationSettings),
                detail: $"SettingsVersion={settings.SettingsVersion}, supported=1..{ApplicationSettings.CurrentSettingsVersion}"));
        }

        if (!Enum.IsDefined(settings.Language))
        {
            problems.Add(Problem.Error(
                ProblemCodes.SettingsInvalidLanguage,
                component: nameof(ApplicationSettings.Language),
                detail: $"Language={(int)settings.Language}"));
        }

        if (!Enum.IsDefined(settings.Theme))
        {
            problems.Add(Problem.Error(
                ProblemCodes.SettingsInvalidTheme,
                component: nameof(ApplicationSettings.Theme),
                detail: $"Theme={(int)settings.Theme}"));
        }

        var location = settings.DownloadLocation;
        if (location is not null)
        {
            var invalid = string.IsNullOrWhiteSpace(location)
                          || location.AsSpan().IndexOfAny(Path.GetInvalidPathChars()) >= 0
                          || !Path.IsPathRooted(location);

            if (invalid)
            {
                problems.Add(Problem.Error(
                    ProblemCodes.SettingsInvalidDownloadLocation,
                    component: nameof(ApplicationSettings.DownloadLocation),
                    detail: "Download location must be an absolute path containing no invalid path characters."));
            }
        }

        return problems;
    }

    /// <summary>True when the settings contain nothing that prevents them being applied.</summary>
    public static bool IsValid(ApplicationSettings settings) =>
        !Validate(settings).Any(p => p.Severity >= ProblemSeverity.Error);
}
