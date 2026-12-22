using System.Text;
using DevServer.Core.Abstractions;
using DevServer.Infrastructure.Repository;
using Xunit;

namespace DevServer.Tests.Repository;

/// <summary>
/// Verifies the signature check against a signature GnuPG made, not one this code made.
/// </summary>
public sealed class OpenPgpSignatureTests
{
    /// <summary>What was signed. The key is a throwaway and vouches for nothing.</summary>
    internal static byte[] Signed { get; } = Encoding.UTF8.GetBytes("the vendor's archive");

    internal static ArtifactSignature Signature { get; } = new()
    {
        Fingerprint = "07EE80B064ACEC5D93BB99EF63417A7EFE5A487F",
        PublicKey = """
            -----BEGIN PGP PUBLIC KEY BLOCK-----

            mQENBGsq13YBCACvTMZba0CACslGibsoPHh8Thtg5a+JuZ/fJy9eTdpnRxeY0zvO
            j1stTp3+18EwMQpkCqwz5TIaS8fRBmOV9ZP75gquPu4IhLwmB0BPva9o646xZqF+
            P+7UqEd1GJjSCYK4+f57oHGS+SxnUmG54FvZVFu0ACayw9ufxYqbj7n+IzT2gVIK
            wflIHfZh9MdL/pXlrHqWzf3EkUvIwSpEr3asmjAo8+udbgkou7JYjwY5CoLuomFD
            KOIX1V2jCZ0CR/vqWbefXCv4/IX2TXZrsSznNk3FX3DS/Qn8l6LUihdtLDGArZNS
            8u8nLWE9GeBCyTmupg5lxa2QUZn/wsvfe7LrABEBAAG0IURldlNlcnZlciB0ZXN0
            IGtleSAobm90IGEgdmVuZG9yKYkBTgQTAQoAOBYhBAfugLBkrOxdk7uZ72NBen7+
            Wkh/BQJrKtd2AhsDBQsJCAcCBhUKCQgLAgQWAgMBAh4BAheAAAoJEGNBen7+Wkh/
            RLoH/Rv6oVdOKrWTsADypMvwyptUxDF18oH8TmsbqcE2oRgVDQikACfKcb55qf4d
            v6KPdwqaKt/w6c4zaLyqSbAmIgBF58SijCJUMPWDCtGamPfD62Ze5NwKLCXOAJNw
            WGQyT63h4db3fZlLUPOUE3yTDQ7VgBlt5BT1XgTTfY/GchzJ8ceP/P6uGzm5yvu0
            hfeGy26IDPTgBwa4fxGKjyyUdiGoMgmCiKwL1ITbxecMHRaB8Skp5v2LCRcDkgs4
            xNIqnKB15p2NSg0FsKHdpEVg0LjtcUaHzWZTWPxTKlwgxQ0hnlUy9czMSZvNROMY
            lxY5SssLi1yo8UfjljtibhmgQ70=
            =D7nO
            -----END PGP PUBLIC KEY BLOCK-----
            """,
        Value = """
            -----BEGIN PGP SIGNATURE-----

            iQEzBAABCAAdFiEEB+6AsGSs7F2Tu5nvY0F6fv5aSH8FAmsq13YACgkQY0F6fv5a
            SH90Wwf/YCrHbNoVU2V2lKhu3h6/rtWo9KiPoxeMgkIvVuHHZoFe4kYXQvtXI8Mj
            DaRK4ut6BYkHwaUz+OlROIyBlagkZrDg4fELcm0ZPAYdldOJPNE4nCdVKWH0Jy1B
            MgxdDm8IuZeE+Poo6Ia8ps2yZPI/93qlQq2itIy14fJuEdDkivOLKjhfv/hCYTG6
            z7oL9+pY9HhRIsB7uxmWdAx7VMcMV36cDZ7BSI6INH0YZCKRl4K2Xw3MoknCcVD7
            X+BtsmevHxxsaEmnkZZ/oDvSarQySEBx8K7Z1YJkR1aW4GrydRrs4cYDFKQ3f8zK
            khzbnrwhgUYUDGFQW6OTpoDTZkgBXw==
            =9TGu
            -----END PGP SIGNATURE-----
            """,
    };

    [Fact]
    public async Task A_file_its_vendor_signed_is_accepted() =>
        Assert.True(await Verify(Signed, Signature));

    [Fact]
    public async Task A_file_changed_by_one_byte_is_refused()
    {
        byte[] changed = [.. Signed];
        changed[^1] ^= 1;

        Assert.False(await Verify(changed, Signature));
    }

    [Fact]
    public async Task A_key_that_is_not_the_pinned_one_is_refused() =>
        await Assert.ThrowsAsync<InvalidDataException>(() => Verify(
            Signed, Signature with { Fingerprint = "BCA43417C3B485DD128EC6D4B7B3B788A8D3785C" }));

    [Theory]
    [InlineData("")]
    [InlineData("not base64 at all!")]
    [InlineData("iQEzBAABCAAd")]
    public async Task A_signature_that_cannot_be_read_is_refused(string value) =>
        await Assert.ThrowsAsync<InvalidDataException>(() => Verify(Signed, Signature with { Value = value }));

    private static async Task<bool> Verify(byte[] content, ArtifactSignature signature)
    {
        using var stream = new MemoryStream(content);
        return await OpenPgpSignature.VerifyAsync(stream, signature, CancellationToken.None);
    }
}
