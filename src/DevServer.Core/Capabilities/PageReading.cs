using System.Net;
using System.Text.RegularExpressions;
using DevServer.Core.Abstractions;

namespace DevServer.Core.Capabilities;

/// <summary>What an answer and the logs say about a page that failed. Only reads.</summary>
internal sealed partial class PageReading
{
    /// <summary>Longer than this and it is no sentence any more.</summary>
    private const int MostLetters = 300;

    private readonly PageProblems _problems;
    private readonly PageAnswer _answer;
    private readonly string _location;
    private readonly IReadOnlyList<(string Log, string Text)> _written;
    private readonly IReadOnlyList<string> _page;

    /// <param name="location">The Project's folder.</param>
    /// <param name="others">Folders and names of the other Projects: they share the servers and their logs.</param>
    /// <param name="own">The names under which this one is asked for.</param>
    public PageReading(PageProblems problems, PageAnswer answer, IReadOnlyList<PageLog> logs, string location, IReadOnlyList<string> own, IReadOnlyList<string> others)
    {
        _problems = problems;
        _answer = answer;
        _location = Path.TrimEndingDirectorySeparator(location);
        _written =
        [
            .. logs.SelectMany(log => log.Lines.Select(line => (log.Path, Text: Plain(line))))
                .Where(line => !others.Any(other => Names(line.Text, other)) || own.Append(_location).Any(name => Names(line.Text, name))),
        ];
        _page = [.. TextOf(answer.Body).Split('\n').Select(line => Plain(line.Trim())).Where(line => line.Length > 0)];

        IsFailure = Status is 0 or >= 500 || problems.Failures.Any(failure => Match(failure, answer.Body) is not null);
    }

    /// <summary>0 when nobody answered.</summary>
    public int Status => _answer.Status ?? 0;

    /// <summary>Whether something certainly went wrong.</summary>
    public bool IsFailure { get; }

    /// <summary>Whether everything a reason asks of the answer and the logs is so.</summary>
    /// <param name="inPage">Whether to look into the page instead of the logs.</param>
    /// <param name="name">What it is about, where one of them says so.</param>
    /// <param name="at">The line that said it.</param>
    public bool Fits(PageCause cause, bool inPage, out string? name, out int? at)
    {
        (name, at) = (null, null);

        if ((cause.Status.Count == 0 ? !IsFailure || Status == 0 : !cause.Status.Contains(Status)) ||
            (cause.LeadsTo is { } leads && (_answer.RedirectsTo is not { } to || Match(leads, to) is null)) ||
            (cause.Page is { } page && Match(page, _answer.Body) is null) ||
            (cause.Ends && _answer.EndedAt is null))
        {
            return false;
        }

        if (cause.Says.Count == 0)
        {
            return !inPage;
        }

        for (var index = inPage ? _written.Count : 0; index < (inPage ? _written.Count + _page.Count : _written.Count); index++)
        {
            foreach (var mark in cause.Says)
            {
                if (Match(mark.Text, LineAt(index)) is { } said)
                {
                    name = mark.Name ?? (said.Groups["name"] is { Success: true, Value: { Length: > 0 } value } ? Short(value) : null);
                    at = index;
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>What went wrong in the words of the log or the page, and the line of it. Null when neither says.</summary>
    public (string? Message, int? At) Message()
    {
        // The log first: a page may show something about it, or an article about somebody else's.
        foreach (var (from, count) in new[] { (0, _written.Count), (_written.Count, _page.Count) })
        {
            foreach (var pattern in _problems.Messages)
            {
                for (var index = from + count - 1; index >= from; index--)
                {
                    if (Match(pattern, LineAt(index)) is { } found && found.Groups["message"].Value.Trim() is { Length: > 0 } message)
                    {
                        return (Short(message), index);
                    }
                }
            }
        }

        return (null, null);
    }

    /// <summary>The Project's own file and line behind what is said at a line, or null when it names none.</summary>
    public (string File, int Line)? PlaceOf(int? at)
    {
        if (_answer.EndedAt is { } ended && Own(ended.File) is { } shown)
        {
            return (shown, ended.Line);
        }

        if (at is not { } start)
        {
            return null;
        }

        var end = start < _written.Count ? _written.Count : _written.Count + _page.Count;

        for (var index = start; index < end; index++)
        {
            // Another log is about something else, and so is the next message.
            if (index > start && ((index < _written.Count && _written[index].Log != _written[start].Log) ||
                _problems.Messages.Any(message => Match(message, LineAt(index)) is not null)))
            {
                break;
            }

            foreach (var pattern in _problems.Places)
            {
                if (Match(pattern, LineAt(index)) is { } found && Own(found.Groups["file"].Value) is { } file &&
                    int.TryParse(found.Groups["line"].Value, out var line) &&
                    (index == start || !_problems.Entrances.Contains(file, StringComparer.OrdinalIgnoreCase)))
                {
                    return (file, line);
                }
            }
        }

        return null;
    }

    /// <summary>The log a line is from, or null for one of the page.</summary>
    public string? LogOf(int? at) => at is { } index && index < _written.Count ? _written[index].Log : _written.Count > 0 ? _written[^1].Log : null;

    private string LineAt(int index) => index < _written.Count ? _written[index].Text : _page[index - _written.Count];

    /// <summary>A file of the Project's own code, relative to its folder. Null for any other.</summary>
    private string? Own(string file)
    {
        var folder = _location.Replace('/', '\\') + "\\";
        var plain = Plain(file).Replace('/', '\\');

        if (!plain.StartsWith(folder, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var name = plain[folder.Length..].Replace('\\', '/');

        return _problems.Libraries.Any(library => name.StartsWith(library, StringComparison.OrdinalIgnoreCase)) ? null : name;
    }

    /// <summary>Some logs double each backslash of a path.</summary>
    private static string Plain(string line) => line.Replace(@"\\", @"\", StringComparison.Ordinal);

    /// <summary>Whether a line names a folder or a host, and not one whose name only begins or ends like it.</summary>
    private static bool Names(string line, string name)
    {
        (line, name) = (line.Replace('/', '\\'), name.Replace('/', '\\'));

        for (var at = line.IndexOf(name, StringComparison.OrdinalIgnoreCase); at >= 0; at = line.IndexOf(name, at + 1, StringComparison.OrdinalIgnoreCase))
        {
            if ((at == 0 || !IsPart(line[at - 1])) && (at + name.Length == line.Length || !IsPart(line[at + name.Length])))
            {
                return true;
            }
        }

        return false;

        static bool IsPart(char letter) => char.IsLetterOrDigit(letter) || letter is '-' or '_' or '.';
    }

    private static string Short(string text) => text.Length <= MostLetters ? text : $"{text[..MostLetters].TrimEnd()}…";

    private static string TextOf(string page)
    {
        try
        {
            return WebUtility.HtmlDecode(Tags().Replace(Unseen().Replace(page, " "), string.Empty));
        }
        catch (RegexMatchTimeoutException)
        {
            return string.Empty;
        }
    }

    /// <summary>What is searched may be made to keep the search busy, and then nothing is found in it.</summary>
    private static Match? Match(Regex pattern, string text)
    {
        try
        {
            return pattern.Match(text) is { Success: true } match ? match : null;
        }
        catch (RegexMatchTimeoutException)
        {
            return null;
        }
    }

    [GeneratedRegex(@"<(script|style)\b.*?</\1\s*>", RegexOptions.IgnoreCase | RegexOptions.Singleline, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Unseen();

    [GeneratedRegex("<[^>]*>", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Tags();
}
