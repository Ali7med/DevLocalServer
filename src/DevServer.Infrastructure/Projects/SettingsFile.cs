using System.IO;
using System.Text;
using DevServer.Infrastructure.Storage;

namespace DevServer.Infrastructure.Projects;

/// <summary>Reads and writes the settings file of a Project, whose files may come from anybody.</summary>
internal static class SettingsFile
{
    /// <summary>The longest of a real project is a few hundred lines. All of it is searched each time it is looked at.</summary>
    internal const int MostBytes = 1024 * 1024;

    private static readonly UTF8Encoding Strict = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>One letter for each byte, and never another letter for one that it does not have.</summary>
    private static readonly Encoding EveryByte = Encoding.GetEncoding(
        Encoding.Latin1.CodePage, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);

    /// <param name="Encoding">What it is written in, so that everything in it that is not changed stays as it is.</param>
    internal sealed record Content(string Text, Encoding Encoding);

    /// <exception cref="IOException">It is not there, too long, or a link that leads out of the Project.</exception>
    public static Content Read(string folder, string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

        // Reading a file of the user's from elsewhere into the project would hand it to whoever gets the project.
        if (!RealPath.IsInside(folder, path))
        {
            throw new IOException($"{Path.GetFileName(path)} is a link to a place outside the project.");
        }

        if (stream.Length > MostBytes)
        {
            throw new IOException($"{Path.GetFileName(path)} is too long for a settings file.");
        }

        var bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);

        // Notepad and an old PowerShell write these, and no project reads them. As UTF-8 it does.
        if (bytes is [0xFF, 0xFE, ..] or [0xFE, 0xFF, ..] or [0xEF, 0xBB, 0xBF, ..])
        {
            using var reader = new StreamReader(new MemoryStream(bytes), Strict, detectEncodingFromByteOrderMarks: true);

            return new Content(reader.ReadToEnd(), Strict);
        }

        try
        {
            return new Content(Strict.GetString(bytes), Strict);
        }
        catch (DecoderFallbackException)
        {
            // A comment in the letters of an older Windows. Read as UTF-8 it would come back as question marks.
            return new Content(EveryByte.GetString(bytes), EveryByte);
        }
    }

    /// <exception cref="IOException">It could not be written, or is a link that leads out of the Project.</exception>
    /// <exception cref="EncoderFallbackException">What is new in it has letters that the file cannot hold.</exception>
    public static async Task WriteAsync(string folder, string path, Content content)
    {
        // Of one that is not there yet it is its folder that may be such a link.
        var parent = Path.GetDirectoryName(path)!;

        if (File.Exists(path) ? !RealPath.IsInside(folder, path)
            : !string.Equals(parent, Path.TrimEndingDirectorySeparator(folder), StringComparison.OrdinalIgnoreCase) && !RealPath.IsInside(folder, parent))
        {
            throw new IOException($"{Path.GetFileName(path)} is a link to a place outside the project.");
        }

        // The file a link inside the project leads to, or the link would be replaced by a copy.
        if (File.Exists(path) && File.ResolveLinkTarget(path, returnFinalTarget: true) is { } real)
        {
            path = real.FullName;
        }

        await WholeFile.WriteAsync(path, content.Encoding.GetBytes(content.Text)).ConfigureAwait(false);
    }
}
