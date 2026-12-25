using DevServer.Core.Abstractions;

namespace DevServer.Tests.Support;

/// <summary>
/// An <see cref="IPortProbe"/> that reports exactly the ports a test declared held.
/// </summary>
/// <remarks>
/// The real probe reads the machine's listener table, which is the one input a test cannot
/// arrange without binding a port — and binding one to test port-conflict detection would
/// make the test the conflict. Defaults to every port free, so a test about anything else
/// does not have to describe the network.
/// </remarks>
internal sealed class FakePortProbe : IPortProbe
{
    /// <summary>Ports to report as already in use.</summary>
    public IReadOnlyCollection<int> InUse { get; init; } = [];

    /// <summary>What <see cref="DescribeListenerAsync"/> says, when it says anything.</summary>
    public string? Listener { get; init; }

    /// <summary>How many questions find every port free first: a service opens its port only once it runs.</summary>
    public int FreeAtFirst { get; init; }

    /// <summary>After how many questions every port is free: Windows gives one back a moment after its program ended.</summary>
    public int FreeAfter { get; init; } = int.MaxValue;

    /// <summary>Ports asked about, in order.</summary>
    public List<int> Asked { get; } = [];

    public Task<bool> IsInUseAsync(int port, CancellationToken cancellationToken = default)
    {
        Asked.Add(port);
        OnAsked?.Invoke();
        return Task.FromResult(Asked.Count > FreeAtFirst && Asked.Count <= FreeAfter && InUse.Contains(port));
    }

    /// <summary>What happens on the machine while a port is looked at.</summary>
    public Action? OnAsked { get; init; }

    /// <summary>Whether what listens does so on <c>::1</c> only.</summary>
    public bool OnIpv6 { get; set; }

    public Task<bool> IsOnlyOnIpv6Async(int port, CancellationToken cancellationToken = default) => Task.FromResult(OnIpv6);

    public Task<string?> DescribeListenerAsync(int port, CancellationToken cancellationToken = default) =>
        Task.FromResult(InUse.Contains(port) ? Listener : null);
}
