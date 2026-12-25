using System.Buffers.Binary;
using System.Text;
using System.Text.Json;

namespace DevServer.Infrastructure.Databases;

/// <summary>The binary form of a document, as MongoDB sends and stores it: as much of it as commands and their answers use.</summary>
internal static class BsonText
{
    /// <summary>What a server sends at most. Anything larger is no document.</summary>
    public const int Largest = 48 * 1024 * 1024;

    private const int Deepest = 100;

    public static byte[] Write(IEnumerable<KeyValuePair<string, object?>> document)
    {
        using var stream = new MemoryStream();
        stream.Write(stackalloc byte[4]);

        foreach (var (name, value) in document)
        {
            var (kind, content) = Encode(value);
            stream.WriteByte(kind);
            stream.Write(Encoding.UTF8.GetBytes(name));
            stream.WriteByte(0);
            stream.Write(content);
        }

        stream.WriteByte(0);
        var bytes = stream.ToArray();
        BinaryPrimitives.WriteInt32LittleEndian(bytes, bytes.Length);

        return bytes;
    }

    private static (byte Kind, byte[] Content) Encode(object? value)
    {
        switch (value)
        {
            case null:
                return (0x0A, []);
            case bool flag:
                return (0x08, [flag ? (byte)1 : (byte)0]);
            case int number:
                return (0x10, BitConverter.GetBytes(number));
            case long number:
                return (0x12, BitConverter.GetBytes(number));
            case double number:
                return (0x01, BitConverter.GetBytes(number));
            case string text:
                var letters = Encoding.UTF8.GetBytes(text);
                return (0x02, [.. BitConverter.GetBytes(letters.Length + 1), .. letters, 0]);
            case byte[] bytes:
                return (0x05, [.. BitConverter.GetBytes(bytes.Length), 0, .. bytes]);
            case IReadOnlyList<object?> list:
                return (0x04, Write(list.Index().Select(item => KeyValuePair.Create(item.Index.ToString(System.Globalization.CultureInfo.InvariantCulture), item.Item))));
            case IEnumerable<KeyValuePair<string, object?>> inner:
                return (0x03, Write(inner));
            default:
                throw new ArgumentException($"No such value in a document: {value.GetType().Name}");
        }
    }

    /// <summary>A command that is written as JSON. The order of its names is kept: the first is the command.</summary>
    public static List<KeyValuePair<string, object?>> FromJson(string text)
    {
        using var json = JsonDocument.Parse(text);
        return Of(json.RootElement);

        static List<KeyValuePair<string, object?>> Of(JsonElement element) =>
            [.. element.EnumerateObject().Select(entry => KeyValuePair.Create(entry.Name, ValueOf(entry.Value)))];

        static object? ValueOf(JsonElement value) => value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.Number => value.TryGetInt32(out var number) ? number : value.GetDouble(),
            JsonValueKind.Array => value.EnumerateArray().Select(ValueOf).ToList(),
            JsonValueKind.Object => Of(value),
            _ => null,
        };
    }

    /// <exception cref="InvalidDataException">It is damaged.</exception>
    public static Dictionary<string, object?> Read(ReadOnlySpan<byte> bytes)
    {
        try
        {
            var position = 0;
            return ReadDocument(bytes, ref position, 0);
        }
        catch (Exception ex) when (ex is ArgumentOutOfRangeException or IndexOutOfRangeException or ArgumentException)
        {
            throw new InvalidDataException("A document of the server could not be read", ex);
        }
    }

    private static Dictionary<string, object?> ReadDocument(ReadOnlySpan<byte> bytes, ref int position, int depth)
    {
        var end = position + BinaryPrimitives.ReadInt32LittleEndian(bytes[position..]);

        if (depth > Deepest || end <= position + 4 || end > bytes.Length)
        {
            throw new InvalidDataException("A document of the server has no such length");
        }

        position += 4;
        var document = new Dictionary<string, object?>(StringComparer.Ordinal);

        while (bytes[position] is not 0 and var kind)
        {
            position++;
            var name = ReadName(bytes, ref position);
            document[name] = ReadValue(bytes, ref position, kind, depth);
        }

        position = end;
        return document;
    }

    private static string ReadName(ReadOnlySpan<byte> bytes, ref int position)
    {
        var length = bytes[position..].IndexOf((byte)0);
        var name = Encoding.UTF8.GetString(bytes.Slice(position, length));
        position += length + 1;

        return name;
    }

    private static object? ReadValue(ReadOnlySpan<byte> bytes, ref int position, byte kind, int depth)
    {
        switch (kind)
        {
            case 0x01:
                return BitConverter.ToDouble(Take(bytes, ref position, 8));
            case 0x02 or 0x0D or 0x0E:
                var length = BinaryPrimitives.ReadInt32LittleEndian(Take(bytes, ref position, 4));
                return Encoding.UTF8.GetString(Take(bytes, ref position, length)[..^1]);
            case 0x03:
                return ReadDocument(bytes, ref position, depth + 1);
            case 0x04:
                return ReadDocument(bytes, ref position, depth + 1).Values.ToList();
            case 0x05:
                var size = BinaryPrimitives.ReadInt32LittleEndian(Take(bytes, ref position, 4));
                return Take(bytes, ref position, size + 1)[1..].ToArray();
            case 0x07:
                return Convert.ToHexStringLower(Take(bytes, ref position, 12));
            case 0x08:
                return Take(bytes, ref position, 1)[0] != 0;
            case 0x09 or 0x11 or 0x12:
                return BinaryPrimitives.ReadInt64LittleEndian(Take(bytes, ref position, 8));
            case 0x06 or 0x0A or 0x7F or 0xFF:
                return null;
            case 0x0B:
                return $"/{ReadName(bytes, ref position)}/{ReadName(bytes, ref position)}";
            case 0x0F:
                var code = BinaryPrimitives.ReadInt32LittleEndian(bytes[position..]);
                Take(bytes, ref position, code);
                return null;
            case 0x10:
                return BinaryPrimitives.ReadInt32LittleEndian(Take(bytes, ref position, 4));
            case 0x13:
                Take(bytes, ref position, 16);
                return null;
            default:
                throw new InvalidDataException($"A document of the server has a value of an unknown kind: {kind}");
        }
    }

    private static ReadOnlySpan<byte> Take(ReadOnlySpan<byte> bytes, ref int position, int length)
    {
        var taken = bytes.Slice(position, length);
        position += length;

        return taken;
    }
}
