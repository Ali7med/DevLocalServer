using DevServer.Core.Domain;

namespace DevServer.Core.Abstractions;

/// <summary>Finds a port nothing uses, now or in the settings of what is installed (CR-68).</summary>
public interface IFreePorts
{
    /// <summary>The first free one from <paramref name="wanted"/> on.</summary>
    /// <param name="except">An installation whose own ports do not count.</param>
    Task<int> NextAsync(int wanted, InstallationRecord? except = null, CancellationToken cancellationToken = default);
}
