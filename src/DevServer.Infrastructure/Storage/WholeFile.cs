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
    private const int Attempts = 20;

    private static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(25);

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

            await TakePlaceAsync(temporary, path).ConfigureAwait(false);

            return true;
        }
        finally
        {
            Discard(temporary);
        }
    }

    /// <summary>
    /// Windows refuses to replace a file somebody has open, and the program that AI tools use reads the same ones, as
    /// does whatever looks for viruses. Each is done with it in a moment.
    /// </summary>
    private static async Task TakePlaceAsync(string temporary, string path)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                File.Move(temporary, path, overwrite: true);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && attempt < Attempts)
            {
                await Task.Delay(Pause).ConfigureAwait(false);
            }
        }
    }

    public static Task WriteAsync(string path, ReadOnlyMemory<byte> content, CancellationToken cancellationToken = default) =>
        WriteAsync(path, async stream =>
        {
            await stream.WriteAsync(content, cancellationToken).ConfigureAwait(false);

            return true;
        });

    private static string TemporaryName(string path) => $"{path}.devserver-{Guid.NewGuid():N}.tmp";

    /// <summary>
    /// Takes away what was left beside a file because DevServer ended while it wrote it. For a file in somebody's
    /// project: it may hold a password, under a name that no list of what to keep out of a repository knows.
    /// </summary>
    public static void TakeAwayLeft(string path)
    {
        try
        {
            // Another program of DevServer may be writing the same file at this moment.
            foreach (var left in new DirectoryInfo(Path.GetDirectoryName(path)!)
                .EnumerateFiles($"{Path.GetFileName(path)}.devserver-*.tmp")
                .Where(file => DateTime.UtcNow - file.LastWriteTimeUtc > TimeSpan.FromMinutes(1)))
            {
                Discard(left.FullName);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // It is tried again with the next write.
        }
    }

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
