using System.Text.RegularExpressions;

namespace DevServer.App.Presentation;

/// <summary>Tells which lines of a log are the stack trace of the entry before them.</summary>
internal static partial class LogTraceText
{
    /// <param name="line">The line to look at.</param>
    /// <param name="inTrace">Whether the line before it is part of one.</param>
    public static bool IsPart(string line, bool inTrace) =>
        Trace().IsMatch(line) || (inTrace && (string.IsNullOrWhiteSpace(line) || char.IsWhiteSpace(line[0]) || Rest().IsMatch(line)));

    // Laravel, PHP and Xdebug, and what JavaScript, .NET and Java write.
    [GeneratedRegex(@"^\[stacktrace\]|^#\d+ |^Stack trace:|\bPHP (?:Stack trace:|  *\d+\. )|^\s+at \S", RegexOptions.CultureInvariant)]
    private static partial Regex Trace();

    // How Laravel closes an entry, and the exception that led to this one.
    [GeneratedRegex(@"^""\}|^\[previous exception\]", RegexOptions.CultureInvariant)]
    private static partial Regex Rest();
}
