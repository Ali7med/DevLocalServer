using DevServer.Core.Abstractions;
using DevServer.Core.Domain;

namespace DevServer.Tests.Support;

/// <summary>Projects that go along with an update, as arranged.</summary>
internal sealed class FakeProjectUpdates : IProjectUpdates
{
    public IReadOnlyList<string> WouldMove { get; init; } = [];

    public ProjectsMoved Outcome { get; init; } = new();

    /// <summary>Every move asked for, as "package from to".</summary>
    public List<string> Moves { get; } = [];

    public Task<IReadOnlyList<string>> WouldMoveAsync(
        PackageId packageId, string from, string to, CancellationToken cancellationToken = default) => Task.FromResult(WouldMove);

    public Task<ProjectsMoved> MoveAsync(
        PackageId packageId, string from, string to, CancellationToken cancellationToken = default)
    {
        Moves.Add($"{packageId.Value} {from} {to}");

        return Task.FromResult(Outcome);
    }
}
