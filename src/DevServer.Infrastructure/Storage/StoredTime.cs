using System.Globalization;

namespace DevServer.Infrastructure.Storage;

/// <summary>How a moment is written in the operational store.</summary>
internal static class StoredTime
{
    /// <summary>
    /// ISO-8601, always UTC, always seven fractional digits. The fixed width is what lets the text
    /// sort as the moments do: a format that dropped trailing zeros would put "…:00.1Z" after
    /// "…:00.05Z".
    /// </summary>
    private const string Pattern = "yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'";

    /// <summary>The table of downloads was made with this one, and its rows have to stay readable.</summary>
    private const string DownloadPattern = "O";

    /// <summary>Converts to the stored form: UTC, always.</summary>
    /// <remarks>
    /// The offset is discarded deliberately. Two moments either side of a daylight-saving change must
    /// still order by when they happened, and an offset kept in the text would make the sort depend
    /// on where the machine was.
    /// </remarks>
    public static string Format(DateTimeOffset value) =>
        value.ToUniversalTime().ToString(Pattern, CultureInfo.InvariantCulture);

    /// <exception cref="FormatException">The text was not written by <see cref="Format"/>.</exception>
    public static DateTimeOffset Parse(string value) => DateTimeOffset.ParseExact(
        value, Pattern, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);

    /// <summary>UTC too, with <c>+00:00</c> where the others have <c>Z</c>.</summary>
    public static string FormatDownload(DateTimeOffset value) =>
        value.ToUniversalTime().ToString(DownloadPattern, CultureInfo.InvariantCulture);

    /// <exception cref="FormatException">The text was not written by <see cref="FormatDownload"/>.</exception>
    public static DateTimeOffset ParseDownload(string value) =>
        DateTimeOffset.ParseExact(value, DownloadPattern, CultureInfo.InvariantCulture);
}
