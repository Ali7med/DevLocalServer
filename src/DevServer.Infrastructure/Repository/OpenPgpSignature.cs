using System.Buffers.Binary;
using System.IO;
using System.Security.Cryptography;
using DevServer.Core.Abstractions;

namespace DevServer.Infrastructure.Repository;

/// <summary>
/// Checks a detached OpenPGP signature against one pinned key (CR-31).
/// </summary>
/// <remarks>
/// Deliberately the smallest subset a vendor needs (RFC 4880): a version 4 signature over a
/// binary document, RSA with SHA-256, by the primary key. Anything else is refused, never
/// interpreted. There is no web of trust and no expiry check: the key is the one whose
/// fingerprint the shipped index names, and the artifact is pinned by digest beside it.
/// </remarks>
internal static class OpenPgpSignature
{
    private const int SignatureTag = 2;
    private const int PublicKeyTag = 6;
    private const byte Version4 = 4;
    private const byte BinaryDocument = 0;
    private const byte Rsa = 1;
    private const byte Sha256 = 8;

    /// <summary>Whether <paramref name="content"/> carries the signature the index records.</summary>
    /// <exception cref="InvalidDataException">The key or the signature is not one this supports.</exception>
    public static async Task<bool> VerifyAsync(
        Stream content,
        ArtifactSignature signature,
        CancellationToken cancellationToken)
    {
        using var rsa = ReadKey(signature.PublicKey, signature.Fingerprint);

        var packet = ReadPacket(Decode(signature.Value), SignatureTag);

        if (packet.Length < 6 || packet[0] != Version4 || packet[1] != BinaryDocument ||
            packet[2] != Rsa || packet[3] != Sha256)
        {
            throw new InvalidDataException("The signature is not a version 4 RSA/SHA-256 signature over a file.");
        }

        var hashedLength = 6 + BinaryPrimitives.ReadUInt16BigEndian(packet.AsSpan(4));
        var unhashedLength = BinaryPrimitives.ReadUInt16BigEndian(Slice(packet, hashedLength, 2));

        // Past the unhashed area and the two bytes of digest kept there as a quick check.
        var offset = hashedLength + 2 + unhashedLength + 2;
        var value = ReadInteger(packet, ref offset);
        var modulusLength = rsa.KeySize / 8;

        if (value.Length > modulusLength)
        {
            return false;
        }

        // An OpenPGP integer drops its leading zeros; RSA wants the full width back.
        var padded = new byte[modulusLength];
        value.CopyTo(padded, modulusLength - value.Length);

        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[81920];
        int read;

        while ((read = await content.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
        {
            hash.AppendData(buffer, 0, read);
        }

        var trailer = new byte[6];
        trailer[0] = Version4;
        trailer[1] = 0xFF;
        BinaryPrimitives.WriteUInt32BigEndian(trailer.AsSpan(2), (uint)hashedLength);

        hash.AppendData(packet, 0, hashedLength);
        hash.AppendData(trailer);

        return rsa.VerifyHash(
            hash.GetHashAndReset(), padded, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
    }

    private static RSA ReadKey(string armored, string fingerprint)
    {
        var body = ReadPacket(Decode(armored), PublicKeyTag);

        if (body.Length < 6 || body[0] != Version4 || body[5] != Rsa)
        {
            throw new InvalidDataException("The key is not a version 4 RSA key.");
        }

        var framed = new byte[body.Length + 3];
        framed[0] = 0x99;
        BinaryPrimitives.WriteUInt16BigEndian(framed.AsSpan(1), checked((ushort)body.Length));
        body.CopyTo(framed, 3);

        // SHA-1 because that is what a version 4 fingerprint is defined as. It only has to
        // match a value this application ships beside the key.
        var actual = Convert.ToHexString(SHA1.HashData(framed));

        if (!string.Equals(actual, fingerprint, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException($"The key is {actual}, not {fingerprint}.");
        }

        var offset = 6;

        return RSA.Create(new RSAParameters
        {
            Modulus = ReadInteger(body, ref offset),
            Exponent = ReadInteger(body, ref offset),
        });
    }

    /// <summary>The first packet of a message, which must be the kind asked for.</summary>
    private static byte[] ReadPacket(byte[] data, int expectedTag)
    {
        var header = Slice(data, 0, 2);
        int tag;
        int start;
        int length;

        if ((header[0] & 0xC0) == 0xC0)
        {
            tag = header[0] & 0x3F;
            (start, length) = header[1] switch
            {
                < 192 => (2, header[1]),
                < 224 => (3, ((header[1] - 192) << 8) + Slice(data, 2, 1)[0] + 192),
                255 => (6, checked((int)BinaryPrimitives.ReadUInt32BigEndian(Slice(data, 2, 4)))),
                _ => throw new InvalidDataException("Partial packet lengths are not supported."),
            };
        }
        else if ((header[0] & 0x80) != 0)
        {
            tag = (header[0] >> 2) & 0x0F;
            (start, length) = (header[0] & 0x03) switch
            {
                0 => (2, header[1]),
                1 => (3, BinaryPrimitives.ReadUInt16BigEndian(Slice(data, 1, 2))),
                2 => (5, checked((int)BinaryPrimitives.ReadUInt32BigEndian(Slice(data, 1, 4)))),
                _ => throw new InvalidDataException("Indeterminate packet lengths are not supported."),
            };
        }
        else
        {
            throw new InvalidDataException("This is not an OpenPGP packet.");
        }

        return tag == expectedTag
            ? Slice(data, start, length).ToArray()
            : throw new InvalidDataException($"Expected packet {expectedTag}, found {tag}.");
    }

    private static byte[] ReadInteger(byte[] data, ref int offset)
    {
        var length = (BinaryPrimitives.ReadUInt16BigEndian(Slice(data, offset, 2)) + 7) / 8;
        var value = Slice(data, offset + 2, length).ToArray();

        offset += 2 + length;
        return value;
    }

    private static ReadOnlySpan<byte> Slice(byte[] data, int start, int length) =>
        start >= 0 && length >= 0 && length <= data.Length - start
            ? data.AsSpan(start, length)
            : throw new InvalidDataException("The packet ends before its declared length.");

    /// <summary>Takes ASCII armour off: headers, a blank line, base64, then a checksum line.</summary>
    private static byte[] Decode(string armored)
    {
        var lines = armored.ReplaceLineEndings("\n").Split('\n', StringSplitOptions.TrimEntries);
        var blank = Array.IndexOf(lines, string.Empty);
        var body = lines.Skip(blank + 1).TakeWhile(line => line.Length > 0 && line[0] is not ('=' or '-'));

        try
        {
            return Convert.FromBase64String(string.Concat(body));
        }
        catch (FormatException ex)
        {
            throw new InvalidDataException("The armoured text is not valid base64.", ex);
        }
    }
}
