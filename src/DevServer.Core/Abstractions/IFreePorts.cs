using DevServer.Core.Domain;
using DevServer.Core.Modules.ServiceManager;

namespace DevServer.Core.Abstractions;

/// <summary>Finds a port nothing uses, now or in the settings of what is installed (CR-68).</summary>
public interface IFreePorts
{
    /// <summary>The first free one from <paramref name="wanted"/> on.</summary>
    /// <param name="except">An installation whose own ports do not count.</param>
    Task<int> NextAsync(int wanted, InstallationRecord? except = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// One for each of <paramref name="wanted"/>, in the same order and never the same one twice, because a
    /// program that listens twice needs two.
    /// </summary>
    Task<IReadOnlyList<int>> ChooseAsync(IReadOnlyList<WantedPort> wanted, CancellationToken cancellationToken = default);

    /// <summary>
    /// Who has a port: an installation whose setting it is, running or not, and otherwise the program that
    /// listens on it. Null when nobody has it.
    /// </summary>
    /// <param name="except">An installation whose own ports do not count.</param>
    Task<PortHolder?> HolderAsync(int port, InstallationRecord? except = null, CancellationToken cancellationToken = default);

    /// <summary>The ports in the settings of one installation, by the name of the setting.</summary>
    IReadOnlyDictionary<string, int> PortsOf(ServiceSubject subject);
}

/// <summary>A port to begin looking from.</summary>
/// <param name="IsSuggested">
/// Whether nobody typed it. One the user typed gives way to another installation, since the two would refuse each
/// other the day both are started, and not to a program that has it now: that is the user's to clear.
/// </param>
public sealed record WantedPort(int Port, bool IsSuggested = true);

/// <param name="Name">What to call it. Null when somebody has the port and it cannot be said who.</param>
public sealed record PortHolder(string? Name);
