using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Results;

namespace DevServer.Tests.Support;

/// <summary>
/// An in-memory restore-point service that records what it was asked to protect and can
/// be told to fail either half of the job.
/// </summary>
/// <remarks>
/// <para>
/// The pipeline behaviour CR-23 fixes is about <em>when</em> a point is taken, released
/// and restored from — not about how bytes reach a disk. Arranging a real capture for
/// every pipeline test would make those assertions depend on a file system, and the
/// interesting case, a restore that fails, is the one that is hardest to arrange for
/// real. Here it is one property.
/// </para>
/// <para>
/// Nothing here is static. A fake with static state would let one test's points leak into
/// the next, and the leak would look exactly like the "survives restart" behaviour the
/// real service is supposed to provide.
/// </para>
/// </remarks>
internal sealed class FakeRestorePointService : IRestorePointService
{
    private readonly List<Held> _points = [];
    private readonly List<RestorePointRequest> _captureRequests = [];
    private readonly List<RestorePointId> _released = [];
    private readonly List<RestorePointId> _restoreAttempts = [];

    private int _captureCount;

    /// <summary>When true, capture reports failure and takes no point.</summary>
    public bool FailCapture { get; init; }

    /// <summary>
    /// When true, restore reports that nothing was put back and keeps the point.
    /// </summary>
    /// <remarks>
    /// Keeping it is the behaviour under test, not a shortcut: CR-23 retains a point whose
    /// restore failed so a second attempt is possible.
    /// </remarks>
    public bool FailRestore { get; init; }

    /// <summary>Every capture that was asked for, in order.</summary>
    public IReadOnlyList<RestorePointRequest> CaptureRequests => _captureRequests;

    /// <summary>Points still held, newest first.</summary>
    public IReadOnlyList<RestorePoint> Points => [.. Enumerable.Reverse(_points).Select(h => h.Point)];

    /// <summary>Points that were released, in order.</summary>
    public IReadOnlyList<RestorePointId> Released => _released;

    /// <summary>Points a restore was attempted from, in order.</summary>
    public IReadOnlyList<RestorePointId> RestoreAttempts => _restoreAttempts;

    public Task<OperationResult<RestorePoint>> CaptureAsync(
        RestorePointRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var record = request.InstallationRecord;

        // As the real one answers it: a result, and never a half-taken point.
        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromResult(OperationResult<RestorePoint>.Cancelled());
        }

        if (FailCapture)
        {
            return Task.FromResult(OperationResult<RestorePoint>.Failure(Problem.Error(
                ProblemCodes.RestorePointCaptureFailed,
                component: record.PackageId.Value)));
        }

        _captureRequests.Add(request);

        var point = new RestorePoint
        {
            Id = NextId(),
            PackageId = record.PackageId,
            Version = record.Version,
            Operation = request.Operation,
            CapturedAt = record.InstalledAt,
            ConfigurationFileCount = request.ConfigurationFiles.Count,
            IncludesServiceDefinition = request.ServiceDefinition is not null,
        };

        _points.Add(new Held(point, request));

        return Task.FromResult(OperationResult<RestorePoint>.Success(point));
    }

    public Task<RestoreReport> RestoreAsync(
        PackageId packageId,
        RestorePointId pointId,
        CancellationToken cancellationToken = default)
    {
        _restoreAttempts.Add(pointId);

        // The real one cannot even read the point with a cancelled token, and puts nothing back.
        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromResult(new RestoreReport
            {
                PointId = pointId,
                PackageId = packageId,
                Status = OperationStatus.Cancelled,
                Restored = [],
                NotRestored = [],
            });
        }

        var held = _points.FirstOrDefault(h => h.Point.Id == pointId && h.Point.PackageId == packageId);

        if (held is null)
        {
            return Task.FromResult(new RestoreReport
            {
                PointId = pointId,
                PackageId = packageId,
                Status = OperationStatus.Failed,
                Restored = [],
                NotRestored = [],
                Problems = [Problem.Error(ProblemCodes.RestorePointNotFound, packageId.Value)],
            });
        }

        var items = ItemsOf(held.Request);

        return Task.FromResult(new RestoreReport
        {
            PointId = pointId,
            PackageId = packageId,
            Status = FailRestore ? OperationStatus.Failed : OperationStatus.Succeeded,
            Restored = FailRestore ? [] : items,
            NotRestored = FailRestore ? items : [],
            ServiceDefinition = held.Request.ServiceDefinition,
            Problems = FailRestore
                ? [Problem.Error(ProblemCodes.RestorePointRestoreFailed, packageId.Value)]
                : [],
        });
    }

    public Task<OperationResult> ReleaseAsync(
        PackageId packageId,
        RestorePointId pointId,
        CancellationToken cancellationToken = default)
    {
        _released.Add(pointId);
        _points.RemoveAll(h => h.Point.Id == pointId && h.Point.PackageId == packageId);

        // Releasing something that is not held is success here for the same reason it is
        // in the real service: the caller releases after an operation that worked.
        return Task.FromResult(OperationResult.Success());
    }

    public Task<IReadOnlyList<RestorePoint>> ListAsync(
        PackageId packageId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<RestorePoint>>(
            [.. Enumerable.Reverse(_points).Where(h => h.Point.PackageId == packageId).Select(h => h.Point)]);

    private static IReadOnlyList<RestoredItem> ItemsOf(RestorePointRequest request) =>
    [
        .. request.ConfigurationFiles.Select(f => new RestoredItem
        {
            Kind = RestoredItemKind.Configuration,
            Name = f,
        }),
        new RestoredItem
        {
            Kind = RestoredItemKind.InstallationRecord,
            Name = request.InstallationRecord.Version,
        },
    ];

    private RestorePointId NextId()
    {
        _captureCount++;

        return RestorePointId.TryCreate($"point-{_captureCount}", out var id)
            ? id.Value
            : throw new InvalidOperationException("The fake generated an identifier its own type rejects.");
    }

    private sealed record Held(RestorePoint Point, RestorePointRequest Request);
}
