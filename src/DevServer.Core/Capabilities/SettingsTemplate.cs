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

    /// <summary>Whether a value leads to this port on this computer.</summary>
    /// <param name="usual">The port that is meant when the value names none.</param>
    public static bool LeadsTo(string template, string value, int port, int? usual) =>
        Match(template, value) is { Success: true } match &&
        (match.Groups[Port] is { Success: true } said ? said.Value == Text(port) : usual == port);

    /// <summary>The port on this computer a value names, or null when it names none or another computer.</summary>
    public static int? PortHere(string template, string value) =>
        Match(template, value).Groups[Port] is { Success: true } said && int.TryParse(said.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var port)
            ? port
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

    /// <summary>
    /// The names of this computer, and no other: a server elsewhere is not one of this application's. What ends with
    /// <c>.localhost</c> is this computer everywhere, and DevServer puts names such as <c>shop.test</c> there.
    /// </summary>
    private const string Here = @"(?i:127(?:\.[0-9]{1,3}){3}|(?:[a-z0-9-]+\.)*localhost\.?|[a-z0-9-]+\.test|::1|\[::1\]|host\.docker\.internal)";

    /// <summary>Whether this is a name of this computer.</summary>
    public static bool IsHere(string host) => Regex.IsMatch(host, $@"\A{Here}\z");

    private static string Literal(string text) =>
        Regex.Escape(text).Replace(Regex.Escape("127.0.0.1"), Here, StringComparison.Ordinal);

    [GeneratedRegex(@":?\{(\w+)\}")]
    private static partial Regex Placeholder();
}
