using System.IO;

namespace DevServer.Infrastructure.Storage;

/// <summary>Writes a file that is there whole or not at all, also after the power was cut.</summary>
/// <remarks>
/// <para>
/// Written beside its place and then moved into it, because the move is the only step a reader can see. The bytes are
/// on the disk before that: Windows may otherwise keep the new name and lose what was written under it, which leaves
/// a file that is empty or full of zeros.
/// </para>
/// <para>
/// The temporary name is used once. DevServer and the program that AI tools use can write the same file at the same time.
/// </para>
/// </remarks>
internal static class WholeFile
{
    /// <summary>Writes with <paramref name="write"/>, which answers whether what it wrote may take the place.</summary>
    /// <returns>That answer. Whatever goes wrong with the file is thrown, and leaves the old one as it was.</returns>
    public static async Task<bool> WriteAsync(string path, Func<Stream, Task<bool>> write)
    {
        var temporary = TemporaryName(path);

        try
        {
            await using (var stream = new FileStream(
                temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, bufferSize: 4096, useAsync: true))
            {
                if (!await write(stream).ConfigureAwait(false))
                {
                    return false;
                }

                // FlushAsync only hands them to Windows.
                stream.Flush(flushToDisk: true);
            }

            File.Move(temporary, path, overwrite: true);

            return true;
        }
        finally
        {
            Discard(temporary);
        }
    }

    public static Task WriteAsync(string path, ReadOnlyMemory<byte> content, CancellationToken cancellationToken = default) =>
        WriteAsync(path, async stream =>
        {
            await stream.WriteAsync(content, cancellationToken).ConfigureAwait(false);

            return true;
        });

    private static string TemporaryName(string path) => $"{path}.devserver-{Guid.NewGuid():N}.tmp";

    /// <summary>Best effort. After the move there is nothing left under this name.</summary>
    private static void Discard(string temporary)
    {
        try
        {
            File.Delete(temporary);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // What was wrong with the write is what the caller has to hear about.
        }
    }
}
