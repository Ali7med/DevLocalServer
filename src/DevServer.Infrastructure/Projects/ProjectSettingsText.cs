using System.Text;
using System.Text.RegularExpressions;
using DevServer.Core.Abstractions;

namespace DevServer.Infrastructure.Projects;

/// <summary>Changes values inside a Project's settings file and nothing else in it.</summary>
internal static class ProjectSettingsText
{
    public static string Write(string text, ProjectSettingsFormat format, IReadOnlyDictionary<string, string> values)
    {
        var line = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";

        foreach (var (name, value) in values)
        {
            text = format == ProjectSettingsFormat.Env
                ? WriteEnv(text, name, value, line)
                : WriteDefine(text, name, value, line);
        }

        return text;
    }

    /// <summary>The line that is there, one that is commented out, or a new one at the end.</summary>
    private static string WriteEnv(string text, string name, string value, string line)
    {
        var entry = $"{name}={Quoted(value)}";
        var there = Regex.Match(text, $@"^[ \t]*{Regex.Escape(name)}[ \t]*=[^\r\n]*", RegexOptions.Multiline);

        if (!there.Success)
        {
            there = Regex.Match(text, $@"^[ \t]*#[ \t]*{Regex.Escape(name)}[ \t]*=[^\r\n]*", RegexOptions.Multiline);
        }

        return there.Success
            ? string.Concat(text.AsSpan(0, there.Index), entry, text.AsSpan(there.Index + there.Length))
            : $"{text}{(text.Length == 0 || text.EndsWith('\n') ? string.Empty : line)}{entry}{line}";
    }

    /// <summary>Plain where it can be. A space or a sign needs quotes, and a dollar would name a variable.</summary>
    private static string Quoted(string value)
    {
        if (value.All(character => char.IsAsciiLetterOrDigit(character) || character is '.' or ':' or '/' or '-' or '_' or '@'))
        {
            return value;
        }

        var quoted = new StringBuilder("\"");

        foreach (var character in value.Where(character => !char.IsControl(character)))
        {
            quoted.Append(character is '"' or '\\' or '$' ? $"\\{character}" : character);
        }

        return quoted.Append('"').ToString();
    }

    /// <summary>What the text says for these names. A comment and a name it does not have say nothing.</summary>
    public static IReadOnlyDictionary<string, string> Read(string text, ProjectSettingsFormat format, IReadOnlyList<string> names)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var name in names)
        {
            var found = format == ProjectSettingsFormat.Env
                ? Regex.Match(text, $@"^[ \t]*{Regex.Escape(name)}[ \t]*=(?<value>[^\r\n]*)", RegexOptions.Multiline)
                : DefineOf(text, name);

            if (found.Success)
            {
                values[name] = Unquoted(found.Groups["value"].Value.Trim(' ', '\t'));
            }
        }

        return values;
    }

    private static string Unquoted(string value) =>
        value.Length > 1 && value[0] is '"' or '\'' && value.EndsWith(value[0])
            ? Regex.Replace(value[1..^1], @"\\(.)", "$1")
            : value;

    private static Match DefineOf(string text, string name) => Regex.Match(
        text,
        $@"^[ \t]*define\(\s*(['""]){Regex.Escape(name)}\1\s*,(?>\s*)(?<value>'(?:[^'\\]|\\.)*'|""(?:[^""\\]|\\.)*""|[^)\s](?:[^)\r\n]*[^)\s])?|)\s*\)\s*;",
        RegexOptions.Multiline);

    private static string WriteDefine(string text, string name, string value, string line)
    {
        var escaped = value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("'", "\\'", StringComparison.Ordinal);
        var there = DefineOf(text, name);

        if (there.Success)
        {
            var old = there.Groups["value"];

            return $"{text[..old.Index]}'{escaped}'{text[(old.Index + old.Length)..]}";
        }

        // Before the last thing such a file does, which is to start what reads these.
        var entry = $"define( '{name}', '{escaped}' );{line}";
        var start = Regex.Match(text, @"^[ \t]*require_once\b", RegexOptions.Multiline);

        if (start.Success)
        {
            return text.Insert(start.Index, entry);
        }

        // Behind the mark that ends the code it would be a text that every page begins with.
        var code = text.TrimEnd();

        return code.EndsWith("?>", StringComparison.Ordinal) ? $"{code[..^2].TrimEnd()}{line}{entry}?>{line}" : $"{code}{line}{entry}";
    }
}
