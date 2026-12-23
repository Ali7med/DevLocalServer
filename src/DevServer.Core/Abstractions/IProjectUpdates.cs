using DevServer.Core.Domain;
using DevServer.Core.Results;

namespace DevServer.Core.Abstractions;

/// <summary>Takes the Projects along when a Package they run on is updated (CR-75).</summary>
/// <remarks>
/// Only within a release line, which is where an update is fixes and not changes. A Package that
/// keeps one version has replaced the old one, so there the Projects always go along: they could not
/// start on a version that is gone.
/// </remarks>
public interface IProjectUpdates
{
    /// <summary>The names of the Projects that an update would take along.</summary>
    Task<IReadOnlyList<string>> WouldMoveAsync(
        PackageId packageId,
        string from,
        string to,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Moves the Projects from one installed version to another. Where the old version runs, the new one
    /// takes its place: they answer at the same address. If it does not start, everything goes back.
    /// </summary>
    Task<ProjectsMoved> MoveAsync(
        PackageId packageId,
        string from,
        string to,
        CancellationToken cancellationToken = default);
}

/// <summary>What became of the Projects after an update.</summary>
public sealed record ProjectsMoved
{
    /// <summary>The names of those that use the new version now.</summary>
    public IReadOnlyList<string> Moved { get; init; } = [];

    /// <summary>The names of those that are still on the old one.</summary>
    public IReadOnlyList<string> Staying { get; init; } = [];

    /// <summary>Whether a terminal finds the new version now, as it did the old one (CR-77).</summary>
    public bool IsDefault { get; init; }

    /// <summary>Why they could not be moved. Empty when they stay because it is another release line.</summary>
    public IReadOnlyList<Problem> Problems { get; init; } = [];
}
