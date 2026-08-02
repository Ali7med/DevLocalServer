using DevServer.Core.Abstractions;

namespace DevServer.Tests.Support;

/// <summary>
/// An environment probe that returns arranged candidates and versions.
/// </summary>
/// <remarks>
/// The seam that makes CR-17's two stages testable at all. Locating and confirming
/// against a real machine would depend on what happens to be installed on it, which is
/// the opposite of the determinism Rule 12 requires of a test.
/// </remarks>
internal sealed class FakeEnvironmentProbe : IEnvironmentProbe
{
    public IReadOnlyList<LocatedCandidate> Candidates { get; init; } = [];

    /// <summary>Versions keyed by candidate root. An absent key means "cannot confirm".</summary>
    public IReadOnlyDictionary<string, string> Versions { get; init; } =
        new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>When set, locating throws — the failing-probe case of §13.1 rule 4.</summary>
    public Exception? LocateThrows { get; init; }

    /// <summary>When set, confirming throws.</summary>
    public Exception? ProbeThrows { get; init; }

    public Task<IReadOnlyList<LocatedCandidate>> LocateAsync(
        DiscoveryPlan plan,
        CancellationToken cancellationToken = default) =>
        LocateThrows is not null
            ? Task.FromException<IReadOnlyList<LocatedCandidate>>(LocateThrows)
            : Task.FromResult(Candidates);

    public Task<string?> ProbeVersionAsync(
        LocatedCandidate candidate,
        VersionProbe probe,
        CancellationToken cancellationToken = default)
    {
        if (ProbeThrows is not null)
        {
            return Task.FromException<string?>(ProbeThrows);
        }

        return Task.FromResult(
            Versions.TryGetValue(candidate.Root, out var version) ? version : null);
    }
}
