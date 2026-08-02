using DevServer.Core.Abstractions;
using DevServer.Core.Domain;

namespace DevServer.Tests.Support;

/// <summary>
/// The CR-39 runtime-address projection, held in memory.
/// </summary>
/// <remarks>
/// Offers nothing by default — the answer for every Package that has no installed dependency
/// declaring a service, which is most of them. A test that is about the offer sets
/// <see cref="Offer"/>; one that is not gets an empty map and a field that falls back to
/// whatever the declaration itself suggested.
/// </remarks>
internal sealed class FakeDeclaredRuntimeAddressSource : IDeclaredRuntimeAddressSource
{
    /// <summary>What to offer, keyed by placeholder, for any Package asked about.</summary>
    public IReadOnlyDictionary<string, string> Offer { get; set; } =
        new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>The installed set the screen last handed this projection.</summary>
    /// <remarks>
    /// Recorded so a test can assert the screen passes what is installed rather than an empty
    /// set — the difference between offering a present dependency's address and offering
    /// nothing at all.
    /// </remarks>
    public IReadOnlyCollection<PackageId>? LastInstalled { get; private set; }

    public IReadOnlyDictionary<string, string> Offered(PackageId packageId, IReadOnlyCollection<PackageId> installed)
    {
        LastInstalled = installed;

        return Offer;
    }
}
