using System.Text;

namespace DevServer.Infrastructure.Databases;

/// <summary>
/// One line at the top of a saved database that says how the database itself was made. It is a
/// comment, so the file can still be read by hand, and it goes wherever the file goes.
/// </summary>
internal static class DatabaseFileNote
{
    private const int LongestLine = 1024;

    private static ReadOnlySpan<byte> Mark => "-- devserver: "u8;

    public static byte[] Bytes(string note) => [.. Mark, .. Encoding.UTF8.GetBytes(note.ReplaceLineEndings(" ")), (byte)'\n'];

    /// <summary>How much of the start of a file is the note, or nothing when it has none.</summary>
    public static int LengthIn(ReadOnlySpan<byte> start) =>
        start.StartsWith(Mark) && start[..Math.Min(start.Length, LongestLine)].IndexOf((byte)'\n') is >= 0 and var end ? end + 1 : 0;

    public static string? Read(ReadOnlySpan<byte> start) =>
        LengthIn(start) is > 0 and var length ? Encoding.UTF8.GetString(start[Mark.Length..length]).TrimEnd() : null;
}
