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
    /// ASCII could arrive as another one. Windows leaves out a dot and a space at the end of a folder's name, so the
    /// backups of such a one would be among those of another.
    /// </summary>
    public static bool IsUsable(string name) =>
        name.Length > 0 && name[0] != '-' && name[^1] is not ('.' or ' ') &&
        name.All(character => char.IsAsciiLetterOrDigit(character) || character is '_' or '-' or '$' or '.' or ' ');

    /// <summary>The shortest limit of the supported servers.</summary>
    public const int Longest = 63;

    /// <summary>What Windows keeps for itself. A backup is in a folder with the database's name.</summary>
    private static readonly string[] Reserved =
        ["con", "prn", "aux", "nul", .. Enumerable.Range(1, 9).SelectMany(number => new[] { $"com{number}", $"lpt{number}" })];

    /// <summary>
    /// Whether the user can call a new database this. Narrower than <see cref="IsUsable"/>, which is about those that are
    /// there: a name with a space or a dot makes trouble in the settings of a project and in the folder of its backups.
    /// </summary>
    public static bool IsNew(string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        return name.Length is > 0 and <= Longest && char.IsAsciiLetterOrDigit(name[0]) &&
            name.All(character => char.IsAsciiLetterOrDigit(character) || character is '_' or '-') &&
            !Reserved.Contains(name, StringComparer.OrdinalIgnoreCase);
    }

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
