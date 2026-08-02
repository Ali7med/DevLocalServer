using DevServer.Core.Abstractions;
using DevServer.Core.Domain;

namespace DevServer.Tests.Support;

/// <summary>
/// An <see cref="IServiceEndpointSource"/> that reports the ports a test declared.
/// </summary>
/// <remarks>
/// Stands in for the projection over a declaration. A test about the port-conflict rule is
/// about what happens once the ports are known; arranging a real catalog to get them would
/// make it a test of the parser as well, and it would fail for parser reasons.
/// </remarks>
internal sealed class FakeServiceEndpointSource : IServiceEndpointSource
{
    /// <summary>Ports to report for every Package asked about.</summary>
    public IReadOnlyList<int> Ports { get; init; } = [];

    /// <summary>The label reported alongside each port.</summary>
    public string Label { get; init; } = "bin/service.exe";

    public IReadOnlyList<DeclaredEndpoint> Endpoints(
        PackageId packageId,
        IReadOnlyDictionary<string, string> configurationValues) =>
        [.. Ports.Select(port => new DeclaredEndpoint { Port = port, ServiceLabel = Label })];
}
