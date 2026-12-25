using System.Text.RegularExpressions;

namespace DevServer.Infrastructure.Projects;

/// <summary>
/// Reads and changes <c>define('NAME', true);</c> in a settings file that is a program.
/// </summary>
/// <remarks>
/// Such a file may do anything, and a mistake in it takes the whole site down. So only what is certain is changed: a
/// line that stands for itself, outside of every comment and condition. Everything else is refused.
/// </remarks>
internal static partial class DefinedSwitches
{
    private const RegexOptions Options = RegexOptions.Multiline | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    /// <summary>Whether the file turns it on. A file name or anything worked out counts as on.</summary>
    public static bool IsOn(string text, string name)
    {
        var code = WithoutComments(text, keepStrings: true);
        var defined = Regex.Match(
            code, $@"\bdefine\s*\(\s*(['""]){Regex.Escape(name)}\1\s*,(?>\s*)(?<value>(?:(?>[^\S\r\n]*)[^;\s])*?)\s*(?:,\s*(?:true|false)\s*)?\)\s*;", Options);

        return defined.Success && !Off().IsMatch(defined.Groups["value"].Value);
    }

    /// <returns>The new text, the same one when all of it is so already, or null when it is better done by hand.</returns>
    public static string? Switch(string text, IReadOnlyList<string> on, IReadOnlyList<string> off)
    {
        // Conditions without braces, and texts that look like code. Neither can be told from code that always runs.
        if (HardToTell().IsMatch(WithoutComments(text, keepStrings: false)))
        {
            return on.All(name => IsOn(text, name)) ? text : null;
        }

        var wasOff = on.Count > 0 && !IsOn(text, on[0]);

        foreach (var name in on)
        {
            if (IsOn(text, name))
            {
                continue;
            }

            if (Set(text, name, "true") is not { } changed)
            {
                return null;
            }

            text = changed;
        }

        foreach (var name in wasOff ? off : [])
        {
            if (!Mentions(text, name) && Insert(text, name, "false") is { } changed)
            {
                text = changed;
            }
        }

        // Read again, because only the result counts.
        return on.All(name => IsOn(text, name)) ? text : null;
    }

    private static string? Set(string text, string name, string value)
    {
        if (!Mentions(text, name))
        {
            return Insert(text, name, value);
        }

        var code = WithoutComments(text, keepStrings: true);
        var lines = Regex.Matches(
            code, $@"^[ \t]*define\s*\(\s*(['""]){Regex.Escape(name)}\1\s*,\s*(?<value>true|false|null|\d+|'[^'\\\r\n]*'|""[^""\\$\r\n]*"")\s*\)\s*;", Options);

        if (lines.Count != 1 || Regex.Count(code, $@"\b{Regex.Escape(name)}\b", Options) != 1 || !StandsAlone(text, lines[0].Index))
        {
            return null;
        }

        var old = lines[0].Groups["value"];

        return string.Concat(text.AsSpan(0, old.Index), value, text.AsSpan(old.Index + old.Length));
    }

    private static bool Mentions(string text, string name) =>
        Regex.IsMatch(WithoutComments(text, keepStrings: true), $@"\b{Regex.Escape(name)}\b", Options);

    /// <summary>Before the last file it brings in, which is what reads these.</summary>
    private static string? Insert(string text, string name, string value)
    {
        var last = Brings().Matches(WithoutComments(text, keepStrings: true)).LastOrDefault();

        if (last is null || !StandsAlone(text, last.Index))
        {
            return null;
        }

        var line = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";

        return text.Insert(last.Index, $"define( '{name}', {value} );{line}");
    }

    /// <summary>
    /// Whether what begins there always runs: in no braces, and after something that is finished. After <c>if (…)</c>
    /// without braces it is the one thing the condition is about.
    /// </summary>
    private static bool StandsAlone(string text, int index)
    {
        var code = WithoutComments(text, keepStrings: false).AsSpan(0, index);
        var before = code.TrimEnd();

        return code.Count('{') == code.Count('}') &&
            (before.Length == 0 || before[^1] is ';' or '}' || before.EndsWith("<?php", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The same text and as long, with blanks in place of what is no code.</summary>
    private static string WithoutComments(string text, bool keepStrings)
    {
        var code = text.ToCharArray();
        var index = 0;

        while (index < code.Length)
        {
            var end = text[index] switch
            {
                '\'' or '"' => EndOfString(text, index),
                '#' when index + 1 < text.Length && text[index + 1] != '[' => EndOfLine(text, index),
                '/' when index + 1 < text.Length && text[index + 1] == '/' => EndOfLine(text, index),
                '/' when index + 1 < text.Length && text[index + 1] == '*' =>
                    text.IndexOf("*/", index + 2, StringComparison.Ordinal) is >= 0 and var close ? close + 2 : text.Length,
                _ => index,
            };

            if (end == index)
            {
                index++;
                continue;
            }

            if (!keepStrings || text[index] is not ('\'' or '"'))
            {
                for (var blank = index; blank < end; blank++)
                {
                    code[blank] = code[blank] is '\r' or '\n' ? code[blank] : ' ';
                }
            }

            index = end;
        }

        return new string(code);
    }

    private static int EndOfString(string text, int start)
    {
        for (var index = start + 1; index < text.Length; index++)
        {
            if (text[index] == '\\')
            {
                index++;
            }
            else if (text[index] == text[start])
            {
                return index + 1;
            }
        }

        return text.Length;
    }

    private static int EndOfLine(string text, int start) =>
        text.IndexOfAny(['\r', '\n'], start) is >= 0 and var end ? end : text.Length;

    [GeneratedRegex(@"^(?:false|null|0|''|""""|'0'|""0"")$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Off();

    [GeneratedRegex(@"\b(?:endif|endforeach|endfor|endwhile|endswitch)\b|<<<|\?>\s*\S", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex HardToTell();

    [GeneratedRegex(@"^[ \t]*require(?:_once)?\b", RegexOptions.Multiline | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Brings();
}
