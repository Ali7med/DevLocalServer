using DevServer.Core.Results;

namespace DevServer.Core.Abstractions;

/// <summary>
/// How much disk this application's storage areas use, kept between two visits of a page.
/// </summary>
/// <remarks>
/// <see cref="IDiskUsageReporter"/> walks every file of every installed Package, and answers with a number that
/// changes only when something is installed, removed or downloaded. A page shows <see cref="Last"/> at once and
/// then asks <see cref="RefreshAsync"/>, which measures only when that can be another number.
/// </remarks>
public interface IKeptDiskUsage
{
    /// <summary>What was measured last, however long ago. Null before the first time.</summary>
    DiskUsage? Last { get; }

    /// <summary>
    /// Whether <see cref="Last"/> still says what there is: nothing has ended since that could have changed it, both
    /// areas could be measured, and it is not hours old.
    /// </summary>
    bool IsCurrent { get; }

    /// <summary>Answers with <see cref="Last"/> while it is current, and measures otherwise.</summary>
    /// <remarks>
    /// Never two measurements beside each other: who asks during one waits for its end, and measures only if it was
    /// stopped. Null when <paramref name="cancellationToken"/> stopped this one, and then what was kept stays.
    /// </remarks>
    Task<DiskUsage?> RefreshAsync(CancellationToken cancellationToken = default);

    /// <summary>Says that something was deleted, so that the next question measures again.</summary>
    void Forget();
}

/// <summary>Both areas, measured together.</summary>
/// <param name="Packages">What is installed: a size, or why there is none.</param>
/// <param name="Artifacts">What was downloaded and kept.</param>
public sealed record DiskUsage(OperationResult<long> Packages, OperationResult<long> Artifacts, DateTimeOffset MeasuredAt);
