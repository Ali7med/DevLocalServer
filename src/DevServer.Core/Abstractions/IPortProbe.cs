namespace DevServer.Core.Abstractions;

/// <summary>
/// Asks the machine whether a local port is already taken.
/// </summary>
/// <remarks>
/// <para>
/// Reads only. Nothing here connects to anything, sends anything, or holds a port open —
/// a probe that bound the port to find out would itself become the conflict it was looking
/// for, and would do it during a run the user did not ask for.
/// </para>
/// <para>
/// A port is a platform concept, not a tool's. Rule 3 forbids the Core knowing about PHP
/// or MySQL; it does not forbid it knowing what `07` requires it to detect, and "Port
/// Conflicts" is one of the five categories named there.
/// </para>
/// </remarks>
public interface IPortProbe
{
    /// <summary>Whether something answers at this port on <c>::1</c> and nothing on <c>127.0.0.1</c>.</summary>
    Task<bool> IsOnlyOnIpv6Async(int port, CancellationToken cancellationToken = default);

    /// <summary>
    /// True when something on this machine is already listening on the port.
    /// </summary>
    /// <remarks>
    /// The answer is about this moment. A port is free until the developer starts the
    /// other thing, so a run that reports no conflict is reporting the truth about the
    /// machine as it stands rather than a guarantee about the machine later — which is
    /// what makes re-running the rule the only honest way to verify a repair.
    /// </remarks>
    Task<bool> IsInUseAsync(int port, CancellationToken cancellationToken = default);

    /// <summary>
    /// Whether nothing is listening on the port any more, asked again for up to two seconds.
    /// </summary>
    /// <remarks>
    /// Windows gives a port back a moment after the program that had it is gone.
    /// </remarks>
    async Task<bool> IsReleasedAsync(int port, CancellationToken cancellationToken = default)
    {
        const int looks = 8;

        for (var look = 0; look < looks; look++)
        {
            if (!await IsInUseAsync(port, cancellationToken).ConfigureAwait(false))
            {
                return true;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(250), cancellationToken).ConfigureAwait(false);
        }

        return false;
    }

    /// <summary>
    /// What is listening, when the platform will say. Null when it will not.
    /// </summary>
    /// <remarks>
    /// For the report only, so the developer knows what to close. Never null-coalesced
    /// into a guess: naming the wrong process is worse than naming none, because the
    /// developer acts on it.
    /// </remarks>
    Task<string?> DescribeListenerAsync(int port, CancellationToken cancellationToken = default);
}
