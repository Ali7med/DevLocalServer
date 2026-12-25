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
            IsAutomatic = request.IsAutomatic,
            CreatedAt = DateTimeOffset.UnixEpoch,
        };

        _environments.Add(environment);

        return Task.FromResult(OperationResult<DevelopmentEnvironment>.Success(environment));
    }

    /// <summary>When set, the Environment with this name cannot be changed.</summary>
    public string? CannotChange { get; init; }

    public Task<OperationResult> ChangeAsync(
        DevelopmentEnvironment environment,
        CancellationToken cancellationToken = default)
    {
        var index = _environments.FindIndex(e => e.Id == environment.Id);

        if (index < 0 || _environments[index].Name == CannotChange)
        {
            return Task.FromResult(OperationResult.Failure(
                Problem.Error(ProblemCodes.EnvironmentWriteFailed, detail: environment.Id.Value)));
        }

        _environments[index] = environment;

        return Task.FromResult(OperationResult.Success());
    }

    public Task<OperationResult> RemoveAsync(EnvironmentId environmentId, CancellationToken cancellationToken = default)
    {
        _environments.RemoveAll(environment => environment.Id == environmentId);
        return Task.FromResult(OperationResult.Success());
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

    /// <summary>Every status request received, in order, with the states the caller resolved.</summary>
    /// <remarks>
    /// Kept because the states are the interesting half. `EnvironmentStatusRequest` exists so
    /// that the caller observes what is running and the module only reads it, so a screen test
    /// that cannot see what was handed over cannot tell an observation from a guess.
    /// </remarks>
    public List<EnvironmentStatusRequest> StatusRequests { get; } = [];

    public Task<EnvironmentReport> StatusAsync(
        EnvironmentStatusRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        StatusRequests.Add(request);

        return Task.FromResult(
            Reports.TryGetValue(request.EnvironmentId, out var arranged)
                ? arranged
                : Observed(request));
    }

    /// <summary>The one rule <c>EnvironmentValidator.Observe</c> applies, applied here too.</summary>
    /// <remarks>
    /// Only the running/stopped half of it, and only when no report was arranged — a test that
    /// wants a particular status still says so. Duplicated deliberately and narrowly, because
    /// the alternative is a double that answers the same thing whatever it is handed, and a
    /// screen test against that cannot tell whether the screen observed anything at all.
    /// Everything that is not the running/stopped question stays <c>EnvironmentTests</c>'s.
    /// </remarks>
    private static EnvironmentReport Observed(EnvironmentStatusRequest request) => new()
    {
        EnvironmentId = request.EnvironmentId,
        Status = request.ServiceStates.Count == 0
            ? EnvironmentStatus.Ready
            : request.ServiceStates.All(state => state.IsRunning)
                ? EnvironmentStatus.Running
                : EnvironmentStatus.Stopped,
    };

    public Task<CompatibilityReport> CanAssignAsync(
        EnvironmentId environmentId,
        IReadOnlyList<PackageRequirement> requirements,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(CompatibilityReports.TryGetValue(environmentId, out var report)
            ? report
            : new CompatibilityReport { EnvironmentId = environmentId, Unmet = [] });

    /// <summary>Every activation and deactivation asked for, in order, as <c>"activate:&lt;id&gt;"</c>.</summary>
    /// <remarks>
    /// Recorded rather than performed. What an activation <em>does</em> — the order CR-46(a)
    /// derives and the containment CR-46(b) settles — is <c>EnvironmentTests</c>'s subject
    /// against the real module; a screen test asserts only that the button asked.
    /// </remarks>
    public List<string> Operations { get; } = [];

    /// <summary>When set, every activation refuses with it and records nothing else.</summary>
    public Problem? ActivationRefusal { get; init; }

    /// <summary>When set, every activation answers with it exactly, refusal or not.</summary>
    /// <remarks>
    /// The long way round <see cref="ActivationRefusal"/>, and it exists for one shape that a
    /// bare <see cref="Problem"/> cannot express: <c>Partial</c>. CR-46(b) makes a contained
    /// failure an ordinary outcome, so a screen that describes it as a plain refusal is wrong
    /// about the common case — and there is no way to test that without arranging one.
    /// </remarks>
    public OperationResult? ActivationOutcome { get; init; }

    public Task<OperationResult> ActivateAsync(
        EnvironmentId environmentId,
        CancellationToken cancellationToken = default) =>
        Record("activate", environmentId);

    public Task<OperationResult> DeactivateAsync(
        EnvironmentId environmentId,
        CancellationToken cancellationToken = default) =>
        Record("deactivate", environmentId);

    private Task<OperationResult> Record(string verb, EnvironmentId environmentId)
    {
        Operations.Add($"{verb}:{environmentId.Value}");

        if (ActivationOutcome is { } arranged)
        {
            return Task.FromResult(arranged);
        }

        return Task.FromResult(ActivationRefusal is { } refusal
            ? OperationResult.Failure(refusal)
            : OperationResult.Success());
    }

    private EnvironmentReport ReportFor(EnvironmentId environmentId) =>
        Reports.TryGetValue(environmentId, out var report)
            ? report
            : new EnvironmentReport { EnvironmentId = environmentId, Status = EnvironmentStatus.Ready };
}
