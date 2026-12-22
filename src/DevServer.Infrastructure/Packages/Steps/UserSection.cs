using System.IO;
using System.Text;

namespace DevServer.Infrastructure.Packages.Steps;

/// <summary>
/// The part of a rendered configuration file that belongs to the user.
/// </summary>
/// <remarks>
/// A shipped template may end with a line containing <see cref="Marker"/>. Whatever follows that
/// line in the file on disk is carried into the next rendering byte for byte, so a repair can
/// rewrite the settings DevServer owns without touching the user's. Bytes and not text, because
/// the user's editor chose the encoding and re-encoding could change a path they typed.
/// </remarks>
internal static class UserSection
{
    /// <summary>What a template writes, inside a comment of its own language, to end its part.</summary>
    internal const string Marker = "DevServer keeps everything below this line";

    private static readonly byte[] MarkerBytes = Encoding.ASCII.GetBytes(Marker);

    /// <summary>Whether a rendered template offers the user a section.</summary>
    internal static bool IsOffered(string rendered) => rendered.Contains(Marker, StringComparison.Ordinal);

    /// <summary>The rendered text up to and including the marker's own line.</summary>
    internal static string WithoutSection(string rendered)
    {
        var line = rendered.IndexOf('\n', rendered.IndexOf(Marker, StringComparison.Ordinal));

        return line < 0 ? rendered + "\n" : rendered[..(line + 1)];
    }

    /// <summary>What the user wrote in an existing file, or null when it has no marker.</summary>
    internal static byte[]? Read(string path)
    {
        var file = File.ReadAllBytes(path);
        var marker = file.AsSpan().IndexOf(MarkerBytes);

        if (marker < 0)
        {
            return null;
        }

        var line = file.AsSpan(marker).IndexOf((byte)'\n');

        return line < 0 ? [] : file[(marker + line + 1)..];
    }
}
