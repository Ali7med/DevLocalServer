using System.Text;

namespace DevServer.Core.Capabilities;

/// <summary>Which database names this application makes, and which it can work with.</summary>
public static class DatabaseName
{
    /// <summary>The shortest limit of the supported servers, less room for a number.</summary>
    private const int MaximumLength = 56;

    /// <summary>
    /// Whether a name can be passed to a server's programs. They receive it inside a statement and
    /// in the computer's own character set, so a quote could end the statement and a letter outside
    /// ASCII could arrive as another one.
    /// </summary>
    public static bool IsUsable(string name) =>
        name.Length > 0 && name[0] != '-' &&
        name.All(character => char.IsAsciiLetterOrDigit(character) || character is '_' or '-' or '$' or '.' or ' ');

    /// <summary>A name made from any text, or <paramref name="fallback"/> when none of it can be used.</summary>
    public static string From(string text, string fallback = "project")
    {
        ArgumentNullException.ThrowIfNull(text);

        var name = new StringBuilder();

        foreach (var character in text)
        {
            if (char.IsAsciiLetterOrDigit(character))
            {
                name.Append(char.ToLowerInvariant(character));
            }
            else if (name.Length > 0 && name[^1] != '_')
            {
                name.Append('_');
            }

            if (name.Length == MaximumLength)
            {
                break;
            }
        }

        var trimmed = name.ToString().Trim('_');

        // A statement could read a name of digits alone as a number.
        return trimmed.Length == 0 ? fallback
            : char.IsAsciiDigit(trimmed[0]) ? $"db_{trimmed}"
            : trimmed;
    }
}
