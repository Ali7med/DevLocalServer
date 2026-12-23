using DevServer.Core.Domain;

namespace DevServer.Core.Abstractions;

/// <summary>Where the programs a Package hands work to can be reached (CR-59).</summary>
public interface IRuntimeAddresses
{
    /// <summary>Every installed one the Package's declaration accepts, newest first.</summary>
    Task<IReadOnlyList<RuntimeAddress>> ForAsync(PackageId package, CancellationToken cancellationToken = default);
}

/// <summary>One installed version and where it answers.</summary>
/// <param name="Name">Its name and version, as a person reads it.</param>
/// <param name="Address">Host and port.</param>
public sealed record RuntimeAddress(string Name, string Address);
