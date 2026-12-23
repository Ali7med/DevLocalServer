using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace DevServer.Core.Capabilities;

/// <summary>
/// Reads a settings value back by the text it was written from. Some kinds of Project keep the
/// server, the port and the database in one address (CR-80), so the name is only a part of it.
/// </summary>
public static partial class SettingsTemplate
{
    private const string Port = "port";
    private const string Database = "database";

    /// <summary>The database a value names, or null when the value is not of this shape.</summary>
    public static string? DatabaseIn(string template, string value) =>
        Match(template, value).Groups[Database] is { Success: true, Length: > 0 } found ? found.Value : null;

    /// <summary>The value with another port, or null when it does not name <paramref name="from"/>.</summary>
    public static string? WithPort(string template, string value, int from, int to) =>
        Match(template, value).Groups[Port] is { Success: true } found && found.Value == Text(from)
            ? $"{value[..found.Index]}{Text(to)}{value[(found.Index + found.Length)..]}"
            : null;

    private static string Text(int port) => port.ToString(CultureInfo.InvariantCulture);

    private static Match Match(string template, string value)
    {
        // The whole value, whatever it is: some kinds write a path where others write a name.
        if (template == $"{{{Database}}}")
        {
            return Regex.Match(value, $"^(?<{Database}>.*)$", RegexOptions.Singleline);
        }

        var isAddress = template.Contains("://", StringComparison.Ordinal);
        var pattern = new StringBuilder("^");
        var end = 0;

        foreach (Match part in Placeholder().Matches(template))
        {
            pattern.Append(Literal(template[end..part.Index]));
            end = part.Index + part.Length;

            pattern.Append(part.Groups[1].Value switch
            {
                Port => part.Value[0] == ':' ? $@"(?::(?<{Port}>\d+))?" : $@"(?<{Port}>\d+)",
                Database => $@"(?<{Database}>[^/?#]*)",

                // Together with a password, which is the user's own.
                _ => "[^/@]*",
            });
        }

        pattern.Append(Literal(template[end..])).Append(isAddress && !template.Contains('?', StringComparison.Ordinal) ? @"(?:\?.*)?$" : "$");

        return Regex.Match(value, pattern.ToString());
    }

    // Both names of this computer, and no other: a server elsewhere is not one of this application's.
    private static string Literal(string text) =>
        Regex.Escape(text).Replace(Regex.Escape("127.0.0.1"), @"(?:127\.0\.0\.1|localhost)", StringComparison.Ordinal);

    [GeneratedRegex(@":?\{(\w+)\}")]
    private static partial Regex Placeholder();
}
