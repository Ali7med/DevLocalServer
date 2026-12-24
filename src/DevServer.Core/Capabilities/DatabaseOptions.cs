using System.Text.RegularExpressions;
using DevServer.Core.Abstractions;

namespace DevServer.Core.Capabilities;

/// <summary>
/// What a database itself was made with, such as its character set and sort order. The tables carry
/// theirs into a backup; the database's own is lost unless it is kept beside them.
/// </summary>
/// <remarks>The declaration of the server gives the names, and nothing here knows what one means.</remarks>
public static partial class DatabaseOptions
{
    /// <summary>
    /// Whether a value can go into a statement. It may have been read back from a file that anyone
    /// could have changed, so nothing that could end the text around it is let through.
    /// </summary>
    public static bool IsUsable(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return Value().IsMatch(value);
    }

    /// <summary>Reads <c>name=value</c>, each on a line or after a semicolon. What cannot be used is left out.</summary>
    public static IReadOnlyDictionary<string, string> Read(string? text)
    {
        var options = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var entry in (text ?? string.Empty).Split(['\n', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (entry.IndexOf('=') is > 0 and var end && Name().IsMatch(entry[..end]) && IsUsable(entry[(end + 1)..]))
            {
                options[entry[..end]] = entry[(end + 1)..];
            }
        }

        return options;
    }

    /// <summary>One line that <see cref="Read"/> understands, or null when there is nothing to say.</summary>
    public static string? Write(IReadOnlyDictionary<string, string> options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return options.Count == 0 ? null : string.Join("; ", options.Select(option => $"{option.Key}={option.Value}"));
    }

    /// <summary>The names of the options an argument asks for.</summary>
    public static IEnumerable<string> NamesIn(string argument) => Placeholder().Matches(argument)
        .Where(match => match.Value != DeclaredDatabaseServer.DatabasePlaceholder)
        .Select(match => match.Groups[1].Value);

    /// <summary>The argument with every option in it, or null when it asks for one that is not known.</summary>
    public static string? Fill(string argument, IReadOnlyDictionary<string, string> options)
    {
        ArgumentNullException.ThrowIfNull(argument);
        ArgumentNullException.ThrowIfNull(options);

        var isWhole = true;
        var filled = Placeholder().Replace(argument, match =>
        {
            if (match.Value == DeclaredDatabaseServer.DatabasePlaceholder)
            {
                return match.Value;
            }

            if (options.TryGetValue(match.Groups[1].Value, out var value) && IsUsable(value))
            {
                return value;
            }

            isWhole = false;
            return string.Empty;
        });

        return isWhole ? filled : null;
    }

    [GeneratedRegex("^[a-z]{1,32}$")]
    private static partial Regex Name();

    /// <summary>Names such as <c>utf8mb4_unicode_ci</c>, <c>en-US-u-co-phonebk</c> and <c>Chinese (Simplified)_China.936</c>.</summary>
    [GeneratedRegex(@"\A[A-Za-z0-9][A-Za-z0-9_\-.@=,()&+ ]{0,127}\z")]
    private static partial Regex Value();

    [GeneratedRegex(@"\{([a-z]+)\}")]
    private static partial Regex Placeholder();
}
