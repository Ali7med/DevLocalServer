using System.Buffers.Binary;

namespace DevServer.Infrastructure.Databases;

/// <summary>The start of a file that <c>mongodump --archive</c> made, which says what is in it.</summary>
internal static class MongoArchive
{
    private const uint Mark = 0x8199E26D;
    private const uint End = 0xFFFFFFFF;

    private static readonly string[] Own = ["admin", "config", "local"];

    public static bool Begins(ReadOnlySpan<byte> start) => start.Length >= 4 && BinaryPrimitives.ReadUInt32LittleEndian(start) == Mark;

    /// <summary>The databases in it that are not the server's own. The mark has been read already.</summary>
    /// <exception cref="InvalidDataException">It is damaged.</exception>
    public static async Task<IReadOnlyList<string>> DatabasesInAsync(Stream file, CancellationToken cancellationToken)
    {
        var databases = new List<string>();
        var isFirst = true;

        // One document about the file, and then one about each collection.
        for (var length = new byte[4]; ; isFirst = false)
        {
            await file.ReadExactlyAsync(length, cancellationToken).ConfigureAwait(false);
            var size = BinaryPrimitives.ReadUInt32LittleEndian(length);

            if (size == End)
            {
                return databases;
            }

            if (size is < 5 or > BsonText.Largest)
            {
                throw new InvalidDataException("The archive is damaged");
            }

            var document = new byte[size];
            length.CopyTo(document, 0);
            await file.ReadExactlyAsync(document.AsMemory(4), cancellationToken).ConfigureAwait(false);

            if (!isFirst && BsonText.Read(document).GetValueOrDefault("db") is string { Length: > 0 } name && !Own.Contains(name) && !databases.Contains(name))
            {
                databases.Add(name);
            }
        }
    }
}
