using DevServer.Core.Domain;
using DevServer.Core.Modules.EnvironmentManager;
using DevServer.Core.Modules.PackageManager;
using DevServer.Core.Results;

namespace DevServer.Tests.Support;

/// <summary>The Environment Manager as a screen sees it: create, list, validate, assign.</summary>
/// <remarks>
/// Compatibility itself is not re-implemented here — <c>EnvironmentTests</c> already covers
/// <c>EnvironmentCompatibilityChecker</c> against the real module. What this double answers
/// is arranged directly, so a presentation-layer test asserts what the screen does with an
/// answer rather than re-deriving the answer itself.
/// </remarks>
internal sealed class FakeEnvironmentOperations : IEnvironmentOperations
{
    private readonly List<DevelopmentEnvironment> _environments = [];

    /// <summary>Every Environment created so far, in creation order.</summary>
    public IReadOnlyList<DevelopmentEnvironment> Created => _environments;

    /// <summary>When set, every create is refused and nothing is stored.</summary>
    public Problem? CreateRefusal { get; init; }

    /// <summary>What <see cref="ValidateAsync"/>/<see cref="StatusAsync"/> answer, by identity.</summary>
    /// <remarks>Defaults to <see cref="EnvironmentStatus.Ready"/> with nothing unmet.</remarks>
    public Dictionary<EnvironmentId, EnvironmentReport> Reports { get; } = [];

    /// <summary>What <see cref="CanAssignAsync"/> answers, by identity.</summary>
    /// <remarks>Defaults to compatible, with nothing unmet.</remarks>
    public Dictionary<EnvironmentId, CompatibilityReport> CompatibilityReports { get; } = [];

    public FakeEnvironmentOperations With(DevelopmentEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(environment);
        _environments.Add(environment);
        return this;
    }

    public Task<OperationResult<DevelopmentEnvironment>> CreateAsync(
        CreateEnvironmentRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (CreateRefusal is { } refusal)
        {
            return Task.FromResult(OperationResult<DevelopmentEnvironment>.Failure(refusal));
        }

        var environment = new DevelopmentEnvironment
        {
            Id = EnvironmentId.New(),
            Name = request.Name,
            Supplies = request.Supplies,
            CreatedAt = DateTimeOffset.UnixEpoch,
        };

        _environments.Add(environment);

        return Task.FromResult(OperationResult<DevelopmentEnvironment>.Success(environment));
    }

    public Task<OperationResult<DevelopmentEnvironment>> GetAsync(
        EnvironmentId environmentId,
        CancellationToken cancellationToken = default)
    {
        var found = _environments.Find(e => e.Id == environmentId);

        return Task.FromResult(found is null
            ? OperationResult<DevelopmentEnvironment>.Failure(
                Problem.Error(ProblemCodes.EnvironmentNotFound, detail: environmentId.Value))
            : OperationResult<DevelopmentEnvironment>.Success(found));
    }

    public Task<IReadOnlyList<DevelopmentEnvironment>> ListAsync(
        CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<DevelopmentEnvironment>>([.. _environments]);

    public Task<EnvironmentReport> ValidateAsync(
        EnvironmentId environmentId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(ReportFor(environmentId));

    public Task<EnvironmentReport> StatusAsync(
        EnvironmentStatusRequest request,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(ReportFor(request.EnvironmentId));

    public Task<CompatibilityReport> CanAssignAsync(
        EnvironmentId environmentId,
        IReadOnlyList<PackageRequirement> requirements,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(CompatibilityReports.TryGetValue(environmentId, out var report)
            ? report
            : new CompatibilityReport { EnvironmentId = environmentId, Unmet = [] });

    public Task<OperationResult> ActivateAsync(
        EnvironmentId environmentId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(OperationResult.Failure(
            Problem.Error(ProblemCodes.EnvironmentActivationUnavailable, detail: "activate")));

    public Task<OperationResult> DeactivateAsync(
        EnvironmentId environmentId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(OperationResult.Failure(
            Problem.Error(ProblemCodes.EnvironmentActivationUnavailable, detail: "deactivate")));

    private EnvironmentReport ReportFor(EnvironmentId environmentId) =>
        Reports.TryGetValue(environmentId, out var report)
            ? report
            : new EnvironmentReport { EnvironmentId = environmentId, Status = EnvironmentStatus.Ready };
}
