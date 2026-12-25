using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace DevServer.Core.Capabilities;

/// <summary>
/// Finds, in what a server wrote while it started, the one line that says why it did not.
/// </summary>
/// <remarks>
/// <para>
/// That is seldom the very last line. After the reason a server writes that it is aborting, that shutting down is
/// complete, or how to ask for help; and the host that runs it puts sentences of its own around all of it. So the
/// first complaint is taken: what goes wrong afterwards goes wrong because of it.
/// </para>
/// <para>
/// No server is named here. The words are the ones all of them use, and a line is only shortened by what is about
/// writing it down: the time, the thread, the level, and the folder a file is in.
/// </para>
/// <para>
/// A server that does not know a setting repeats it, and that can be a password the user mistyped the name of. This
/// line is shown, written to the log and told to AI tools, so what has such a name keeps the name only.
/// </para>
/// </remarks>
public static partial class LastWords
{
    /// <summary>What fits beside a button.</summary>
    public const int MostLetters = 240;

    /// <summary>What the server said itself, as a person can read it, or null when it said nothing that helps.</summary>
    /// <param name="lines">Everything that was written, by the server and by its host, oldest first.</param>
    public static string? Of(IReadOnlyList<string> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);

        var own = lines.Where(line => !Host().IsMatch(line)).ToArray();

        // That it was ready is no reason why it is not there.
        return Complaint(own) ?? (own.Select(Clean).LastOrDefault(IsUseful) is { } last && !Content().IsMatch(last) ? Shorten(last) : OfHost(lines));
    }

    /// <summary>The same for one sentence that is no line of a log, such as what Windows said.</summary>
    public static string? OfSentence(string? text) => text is null ? null
        : NotBegun().Match(text) is { Success: true } begun ? Shorten(begun.Groups["why"].Value)
        : Clean(text) is { Length: > 0 } cleaned ? Shorten(cleaned)
        : null;

    /// <summary>The lines that complain, as they were written.</summary>
    public static IEnumerable<string> Complaints(IReadOnlyList<string> lines) => lines.Where(line => !Host().IsMatch(line) && IsComplaint(line));

    /// <summary>The first line that complains, or null when none does.</summary>
    public static string? Complaint(IReadOnlyList<string> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);

        for (var index = 0; index < lines.Count; index++)
        {
            if (!IsComplaint(lines[index]) || Clean(lines[index]) is not { } text || !IsUseful(text))
            {
                continue;
            }

            // "Syntax error on line 5 of httpd.conf:", and what is wrong there comes next.
            return text.EndsWith(':') && index + 1 < lines.Count && Clean(lines[index + 1]) is { Length: > 0 } more
                ? Shorten($"{text} {more}")
                : Shorten(text);
        }

        return null;
    }

    /// <summary>When the host began, which is when this attempt did: its log is begun anew every time.</summary>
    public static DateTimeOffset? Began(IReadOnlyList<string> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);

        return lines.Select(line => Host().Match(line)).FirstOrDefault(match => match.Success) is { } first &&
            DateTimeOffset.TryParse(first.Groups["time"].Value, CultureInfo.InvariantCulture, DateTimeStyles.None, out var time)
            ? time
            : null;
    }

    /// <summary>Of a log that is only ever added to, the lines written since then. Those without a time belong to the one before.</summary>
    public static IReadOnlyList<string> Since(IReadOnlyList<string> lines, DateTimeOffset began)
    {
        ArgumentNullException.ThrowIfNull(lines);

        // Some write whole seconds.
        var from = began.AddSeconds(-1);
        var isNew = false;
        var found = new List<string>();

        foreach (var line in lines)
        {
            isNew = TimeOf(line) is { } time ? time >= from : isNew;

            if (isNew)
            {
                found.Add(line);
            }
        }

        return found;
    }

    /// <summary>What the host says when the program could not even be begun. Null when it only repeats the program.</summary>
    private static string? OfHost(IReadOnlyList<string> lines) => lines
        .Select(line => NotBegun().Match(line))
        .Where(match => match.Success)
        .Select(match => Shorten(match.Groups["why"].Value))
        .FirstOrDefault();

    private static bool IsComplaint(string line) =>
        Parse(line) is { } entry
            ? entry.Level is "E" or "F" || entry.Level.StartsWith("ERR", StringComparison.OrdinalIgnoreCase) || entry.Level.StartsWith("FATAL", StringComparison.OrdinalIgnoreCase)
            : Severe().IsMatch(line) || (Complaining().IsMatch(line) && !Harmless().IsMatch(line));

    private static bool IsUseful(string? text) => text is { Length: > 0 } && text.Contains(' ') && !Advice().IsMatch(text);

    private static string? Clean(string line)
    {
        var text = Parse(line) is { } entry ? entry.Text : line;

        if (Stamp().Match(text) is { Success: true } stamp)
        {
            text = text[stamp.Length..];

            // Between the time and the sentence: the thread, the level, the part of the program.
            while (Frame().Match(text) is { Success: true, Length: > 0 } frame)
            {
                text = text[frame.Length..];
            }
        }

        text = Itself().Replace(text, string.Empty);
        text = Folder().Replace(text, "${file}");
        text = Invisible().Replace(text, string.Empty);
        text = Secret().Replace(text, "${name}***");
        text = Login().Replace(text, "://***@");

        return Spaces().Replace(text, " ").Trim();
    }

    private static string Shorten(string text) => text.Length <= MostLetters ? text : text[..MostLetters].TrimEnd() + "…";

    private static DateTimeOffset? TimeOf(string line)
    {
        var text = Parse(line) is { Time: { } written } ? written : Stamp().Match(line).Value;

        return text.Trim(' ', '[', ']') is { Length: > 0 } stamp && (
            DateTimeOffset.TryParse(stamp, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var time) ||
            DateTimeOffset.TryParseExact(
                stamp, ["ddd MMM d HH:mm:ss.FFFFFF yyyy", "ddd MMM dd HH:mm:ss.FFFFFF yyyy", "dd-MMM-yyyy HH:mm:ss"],
                CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out time))
            ? time
            : null;
    }

    /// <summary>One line of a log that is written as JSON.</summary>
    private static (string Level, string Text, string? Time)? Parse(string line)
    {
        if (!line.StartsWith('{'))
        {
            return null;
        }

        try
        {
            using var read = JsonDocument.Parse(line);
            var entry = read.RootElement;
            var fields = Child(entry, "fields") ?? entry;
            var text = Text(fields, "msg") ?? Text(fields, "message");

            if (text is null)
            {
                return null;
            }

            // What went wrong is beside the sentence that says that something did.
            var reason = Text(fields, "error") ?? (Child(entry, "attr") is { } more ? Text(more, "error") ?? Text(more, "reason") : null);

            return (
                Text(entry, "s") ?? Text(entry, "level") ?? Text(entry, "severity") ?? string.Empty,
                reason is null ? text : $"{text}: {reason}",
                Text(entry, "timestamp") ?? Text(entry, "time") ?? (Child(entry, "t") is { } t ? Text(t, "$date") : null));
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static JsonElement? Child(JsonElement entry, string name) =>
        entry.ValueKind == JsonValueKind.Object && entry.TryGetProperty(name, out var child) && child.ValueKind == JsonValueKind.Object ? child : null;

    private static string? Text(JsonElement entry, string name) =>
        entry.ValueKind == JsonValueKind.Object && entry.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    [GeneratedRegex(@"^(?<time>\d{4}-\d\d-\d\d \d\d:\d\d:\d\d\.\d{3} [+-]\d\d:\d\d) \[(?:Trace|Debug|Information|Warning|Error|Critical)\] ")]
    private static partial Regex Host();

    [GeneratedRegex(@"with working directory '[^']*'\. (?<why>.+)$")]
    private static partial Regex NotBegun();

    [GeneratedRegex(
        @"\b(?:errors?|fatal|emerg|panic|critical|failed|failure|cannot|can't|could not|couldn't|unable|invalid|unknown|unrecogni[sz]ed|denied|refused|not found|missing|syntax)\b",
        RegexOptions.IgnoreCase)]
    private static partial Regex Complaining();

    /// <summary>It says so itself, whatever else is in the line.</summary>
    [GeneratedRegex(@"(?i:[\[:](?:error|fatal|emerg|alert|crit|critical)\])|\b(?:ERROR|FATAL|PANIC):")]
    private static partial Regex Severe();

    [GeneratedRegex(@"\[(?:warning|warn|note|notice|info|system|debug)\]|:(?:warn|notice|info)\]|\b(?:WARN|WARNING|INFO|NOTE|DEBUG|NOTICE|Warning|Notice|Deprecated):?(?=\s)", RegexOptions.IgnoreCase)]
    private static partial Regex Harmless();

    /// <summary>What a server says when nothing is wrong, or when it was told to stop.</summary>
    [GeneratedRegex(@"\b(?:ready|started|listening|accepting|success(?:ful(?:ly)?)?|shut(?:ting)? ?down|shutdown|bye|stopped|exiting)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Content();

    [GeneratedRegex(@"--help\b|for more information|^usage:|can be found in", RegexOptions.IgnoreCase)]
    private static partial Regex Advice();

    [GeneratedRegex(
        @"^\s*\[?(?:\d{4}[-/]\d\d[-/]\d\d[T ]+\d{1,2}:\d\d:\d\d(?:[.,]\d+)?(?: ?(?:Z|[+-]\d\d(?::?\d\d)?|UTC|GMT|[A-Z]{1,3}T)\b)?|\w{3} \w{3} +\d{1,2} \d\d:\d\d:\d\d(?:\.\d+)? \d{4}|\d\d-\w{3}-\d{4} \d\d:\d\d:\d\d(?: [\w/]+)?)\]?\s*")]
    private static partial Regex Stamp();

    [GeneratedRegex(@"^\s*(?:\[[^\]]{1,60}\]|\d+(?:#\d+)?:?(?=\s))\s*")]
    private static partial Regex Frame();

    /// <summary>The path of the program that speaks, at the beginning of what it says.</summary>
    [GeneratedRegex(@"^\s*[A-Za-z]:[\\/][^:*?""<>|]*\.exe:\s*", RegexOptions.IgnoreCase)]
    private static partial Regex Itself();

    /// <summary>A file with its whole path. Its name says enough, and the folder is the longest part of the line.</summary>
    /// <remarks>
    /// A folder can have spaces in its name, so what comes after a file could be taken for more of one: "in C:\a\b.ini or
    /// C:/c". A name with an ending and a space after it is where the path is over.
    /// </remarks>
    [GeneratedRegex(@"\b[A-Za-z]:[\\/](?:(?![^\\/:*?""<>|\r\n']*\.\w{1,8}[\s,;)])[^\\/:*?""<>|\r\n']+[\\/])+(?<file>[^\\/:*?""<>|\s']+)")]
    private static partial Regex Folder();

    /// <summary>A setting whose name says that its value is nobody else's business, however the name was mistyped.</summary>
    /// <remarks>
    /// Up to the quote that ends the sentence, because a password can have spaces and quotes in it. That none was used,
    /// or which token was not expected, is no secret and is the reason.
    /// </remarks>
    [GeneratedRegex(
        @"(?<!unexpected )(?<name>[\w.-]*(?:pas(?:s(?!ive|ed\b|ing|es\b|enger)|(?!s|t))|pwd|secret|token|credential|(?:api|access|private|master|auth|encryption)[_-]?key)[\w-]*" +
        @"(?:[""']?\s*(?:=>|[:=])\s*|(?<=--[\w-]*|requirepass|masterauth)\s+))(?!(?:YES|NO|null|true|false|none)\b)" +
        @"(?:.+(?=['""][.\s]*$)|""[^""]*""?|[^\s""',;)\]}]+)",
        RegexOptions.IgnoreCase)]
    private static partial Regex Secret();

    [GeneratedRegex(@"://[^/\s""'@]+@")]
    private static partial Regex Login();

    [GeneratedRegex(@"\x1B\[[0-9;?]*[A-Za-z]|[\p{Cc}\p{Cf}-[\t]]")]
    private static partial Regex Invisible();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}
