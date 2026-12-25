using System.Text.RegularExpressions;

namespace DevServer.App.Presentation;

/// <summary>How serious one line of a log is.</summary>
public enum LogLineLevel
{
    Normal = 0,
    Warning = 1,
    Error = 2,
}

/// <summary>
/// Tells how serious a line is from the words the common programs put in it (CR-63).
/// </summary>
/// <remarks>
/// A reading aid and nothing more: a line no rule knows is shown as it is, and never left out of
/// the whole log.
/// </remarks>
internal static partial class LogLevelText
{
    /// <summary>The level of each line. A line that only continues an entry has the level of the entry.</summary>
    /// <param name="lines">The lines, in order.</param>
    /// <param name="before">The level of the line before them.</param>
    public static IReadOnlyList<LogLineLevel> Of(IReadOnlyList<string> lines, LogLineLevel before = LogLineLevel.Normal)
    {
        var levels = new LogLineLevel[lines.Count];
        var current = before;

        for (var index = 0; index < lines.Count; index++)
        {
            var line = lines[index];

            if (!Continues(line))
            {
                current = Of(line);
            }

            levels[index] = current;
        }

        return levels;
    }

    private static LogLineLevel Of(string line)
    {
        // A request: the answer says how it went, and nothing in the address may.
        if (Request().Match(line) is { Success: true } request)
        {
            return request.Groups[1].Value[0] switch
            {
                '5' => LogLineLevel.Error,
                '4' => LogLineLevel.Warning,
                _ => LogLineLevel.Normal,
            };
        }

        return Error().IsMatch(line) ? LogLineLevel.Error
            : Warning().IsMatch(line) ? LogLineLevel.Warning
            : LogLineLevel.Normal;
    }

    private static bool Continues(string line) =>
        line.Length == 0 || char.IsWhiteSpace(line[0]) || line[0] == '#' || Detail().IsMatch(line);

    // PHP's stack trace, as PHP, Xdebug and Laravel write it, and what PostgreSQL adds about the error it has just reported.
    [GeneratedRegex(@"^Stack trace:|^\[(?:stacktrace|previous exception)\]|^""\}|\bPHP (?:Stack trace:|  *\d+\. )|\] (?:DETAIL|HINT|STATEMENT|CONTEXT|QUERY|LOCATION):", RegexOptions.CultureInvariant)]
    private static partial Regex Detail();

    [GeneratedRegex("""^\S+ \S+ .*?\[[^\]]+\] "[^"]*" (\d{3}) """, RegexOptions.CultureInvariant)]
    private static partial Regex Request();

    // [error] nginx, [core:error] Apache, [ERROR] MySQL and MariaDB, [Error] and [Critical] the
    // service host, [ERR] and [FTL] this application, ERROR: PostgreSQL, "PHP Fatal error:" PHP,
    // local.CRITICAL: Laravel, whose local.ERROR: is known by its end.
    [GeneratedRegex(
        @"\.(?:CRITICAL|ALERT|EMERGENCY): |\bWordPress database error |\[(?:\w+:)?(?:error|critical|crit|alert|emerg|err|ftl)\]|\b(?:ERROR|FATAL|PANIC):|\bPHP (?:Fatal|Parse|Recoverable fatal|Core|Compile) error:|level=(?:error|fatal)\b",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex Error();

    [GeneratedRegex(
        @"\[(?:\w+:)?(?:warning|warn|wrn)\]|\bWARNING:|\bPHP (?:Core |Compile )?(?:Warning|Deprecated|Notice):|level=warn",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex Warning();
}
