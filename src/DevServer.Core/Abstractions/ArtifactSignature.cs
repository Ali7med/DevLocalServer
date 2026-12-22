namespace DevServer.Core.Abstractions;

/// <summary>A vendor's own signature over an artifact, and the key it must verify against.</summary>
/// <remarks>
/// For a vendor that signs its files and publishes no usable digest (CR-31). All three parts
/// come from shipped content and none from beside the download: a key fetched from the same
/// place as the file it vouches for vouches for nothing (`14` §12.6, C45).
/// </remarks>
public sealed record ArtifactSignature
{
    /// <summary>The detached OpenPGP signature, base64.</summary>
    public required string Value { get; init; }

    /// <summary>The vendor's public key, ASCII armoured.</summary>
    public required string PublicKey { get; init; }

    /// <summary>The fingerprint the key must have, hexadecimal.</summary>
    public required string Fingerprint { get; init; }
}
