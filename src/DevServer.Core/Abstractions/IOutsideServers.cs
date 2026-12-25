using DevServer.Core.Domain;

namespace DevServer.Core.Abstractions;

/// <summary>
/// Servers that are on this computer and have an installer of their own, so that this application only uses them
/// (CR-107). Whoever asks what is installed and could be repaired, updated or removed does not get them.
/// </summary>
public interface IOutsideServers
{
    /// <summary>Every one Windows has now.</summary>
    Task<IReadOnlyList<InstalledService>> ListAsync(CancellationToken cancellationToken = default);

    /// <summary>The name Windows has for the one that is called this here, or null for one that was not on the list.</summary>
    string? ServiceOf(ServiceName name);
}
