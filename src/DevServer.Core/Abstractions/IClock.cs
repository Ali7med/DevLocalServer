namespace DevServer.Core.Abstractions;

/// <summary>
/// Supplies the current time.
/// </summary>
/// <remarks>
/// Injected rather than read from a static so that behaviour stays deterministic and
/// verifiable (Rule 12). Operation History and Diagnostics History are timestamped
/// through this.
/// </remarks>
public interface IClock
{
    /// <summary>The current instant, in UTC. Persisted values are always UTC.</summary>
    DateTimeOffset UtcNow { get; }
}
