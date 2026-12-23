using DevServer.Core.Domain;
using DevServer.Core.Results;

namespace DevServer.Core.Abstractions;

/// <summary>
/// Versions a Package's own provider has published since this application was built.
/// </summary>
/// <remarks>
/// <para>
/// CR-54. The declarations shipped with the application name the versions that existed on the
/// day it was built. Without this, every security release of every tool waited for a release
/// of this application.
/// </para>
/// <para>
/// <b>Added to the shipped versions, never in place of them.</b> A version the application
/// shipped keeps the address and the digest it was shipped with, whatever a provider's page
/// says today.
/// </para>
/// </remarks>
public interface IProviderReleases
{
    /// <summary>When the providers were last asked, or null when they never were.</summary>
    DateTimeOffset? LastChecked { get; }

    /// <summary>Brings back what the last check found. Reads this machine only.</summary>
    Task LoadAsync(CancellationToken cancellationToken = default);

    /// <summary>Asks every provider. A check already running is joined rather than repeated.</summary>
    Task<ProviderCheck> CheckAsync(CancellationToken cancellationToken = default);

    /// <summary>What a provider published to verify one of its files, or null when it is not one found here.</summary>
    ProviderIntegrity? Integrity(string reference);
}

/// <summary>What one check came to.</summary>
public sealed record ProviderCheck
{
    /// <summary>The versions that were not known before.</summary>
    public IReadOnlyList<ProviderRelease> Added { get; init; } = [];

    /// <summary>The names of the Packages whose provider could not be read this time.</summary>
    public IReadOnlyList<string> Unread { get; init; } = [];
}

/// <summary>One version read from its provider, with what the provider published to verify it.</summary>
public sealed record ProviderRelease
{
    public required PackageId PackageId { get; init; }

    public required string Version { get; init; }

    public required string Source { get; init; }

    public IReadOnlyList<string> Alternatives { get; init; } = [];

    /// <summary>The SHA-256 the provider published, or null when it signs its files instead.</summary>
    public string? Hash { get; init; }

    /// <summary>The provider's detached signature, or null when it publishes a digest.</summary>
    public string? Signature { get; init; }

    /// <summary>The name this version is verified under, in the form the shipped index uses.</summary>
    /// <summary>Further archives it is made of, each with its own digest (CR-80).</summary>
    public IReadOnlyList<ProviderPart> Parts { get; init; } = [];

    public string Reference => $"{PackageId.Value}/{Version}";

    /// <summary>What a part is called in the integrity index.</summary>
    public string ReferenceOf(ProviderPart part)
    {
        ArgumentNullException.ThrowIfNull(part);

        return $"{Reference}/{part.Name}";
    }
}

/// <summary>How to verify a file its provider published.</summary>
/// <param name="Hash">The SHA-256, or null when only the signature is published.</param>
/// <param name="Signature">The detached signature, or null.</param>
/// <param name="Key">The file name of the public key shipped with this application.</param>
/// <param name="Fingerprint">The fingerprint that key must have.</param>
public sealed record ProviderPart(string Name, string Source, string Hash);

public sealed record ProviderIntegrity(string? Hash, string? Signature, string? Key, string? Fingerprint);

/// <summary>Reads a small text document from a provider, over HTTPS only.</summary>
public interface IProviderDocumentSource
{
    Task<OperationResult<string>> ReadAsync(string location, CancellationToken cancellationToken = default);
}

/// <summary>Keeps what the last check found between runs of the application.</summary>
public interface IProviderReleaseStore
{
    Task<StoredReleases> ReadAsync(CancellationToken cancellationToken = default);

    Task WriteAsync(StoredReleases releases, CancellationToken cancellationToken = default);
}

/// <summary>What is kept.</summary>
public sealed record StoredReleases(DateTimeOffset? CheckedAt, IReadOnlyList<ProviderRelease> Releases)
{
    public static StoredReleases None { get; } = new(null, []);
}
