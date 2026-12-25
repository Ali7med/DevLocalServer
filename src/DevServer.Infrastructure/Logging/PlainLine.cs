using System.Text.RegularExpressions;

namespace DevServer.Infrastructure.Logging;

/// <summary>A line another program wrote, as the text it is.</summary>
/// <remarks>
/// It may hold what a visitor of the site typed, or what somebody put into a project on purpose. A terminal's commands
/// show as signs, and marks that turn the direction of writing around make a line read as something it does not say.
/// </remarks>
internal static partial class PlainLine
{
    /// <summary>A whole answer in one line would keep the page drawing for a minute, and nobody reads it.</summary>
    internal const int MostLetters = 8_000;

    public static string Of(string line)
    {
        var isLong = line.Length > MostLetters;
        var plain = Marks().Replace(Commands().Replace(isLong ? line[..MostLetters] : line, string.Empty), string.Empty);

        return isLong ? $"{plain}…" : plain;
    }

    // Colours and the like, what sets a window's title or makes a link, and the two-letter ones.
    [GeneratedRegex(@"\x1B(?:\[[0-?]*[ -/]*[@-~]|\][^\x07\x1B]*(?:\x07|\x1B\\)?|[@-Z\\^_])")]
    private static partial Regex Commands();

    // Every other control sign but the tab, and the marks and embeddings that change the direction.
    [GeneratedRegex(@"[\x00-\x08\x0A-\x1F\x7F-\x9F\u061C\u200E\u200F\u202A-\u202E\u2066-\u2069]")]
    private static partial Regex Marks();
}
