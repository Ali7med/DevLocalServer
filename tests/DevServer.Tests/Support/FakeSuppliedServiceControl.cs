using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Results;

namespace DevServer.Tests.Support;

/// <summary>
/// CR-43's Category A control, as the Environment Manager sees it: a start, a stop, and a
/// record of the order they were asked in.
/// </summary>
/// <remarks>
/// <para>
/// The order is the whole point. CR-46(a) says an activation runs supplied Packages in an
/// order derived from their declared dependencies, and there is no way to assert that except
/// against a double that keeps what it was asked, in the sequence it was asked. The real
/// control resolves and starts a Windows service, which cannot decide whether these tests
/// pass (Rule 12).
/// </para>
/// <para>
/// Everything succeeds unless it was arranged to fail. CR-46(b) contains a failure to the
/// failing service and what depends on it, so a test states the one Package that refuses and
/// asserts what happened to the rest — rather than arranging six successes to observe one.
/// </para>
/// </remarks>
internal sealed class FakeSuppliedServiceControl : ISuppliedServiceControl
{
    private readonly Dictionary<string, Problem> _startRefusals = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Problem> _stopRefusals = new(StringComparer.Ordinal);
    private readonly List<string> _operations = [];

    /// <summary>Every start and stop asked for, in order, as <c>"start:&lt;package&gt;"</c>.</summary>
    public IReadOnlyList<string> Operations => _operations;

    /// <summary>Every package a start was asked for, in order.</summary>
    public IReadOnlyList<string> Started =>
        [.. _operations.Where(op => op.StartsWith("start:", StringComparison.Ordinal))
            .Select(op => op["start:".Length..])];

    /// <summary>Every package a stop was asked for, in order.</summary>
    public IReadOnlyList<string> Stopped =>
        [.. _operations.Where(op => op.StartsWith("stop:", StringComparison.Ordinal))
            .Select(op => op["stop:".Length..])];

    /// <summary>Arranges one Package's start to refuse, leaving everything else alone.</summary>
    public FakeSuppliedServiceControl RefusingStart(PackageId packageId, Problem? problem = null)
    {
        _startRefusals[packageId.Value] =
            problem ?? Problem.Error(ProblemCodes.ServiceStartFailed, detail: packageId.Value);

        return this;
    }

    /// <summary>Arranges one Package's stop to refuse, leaving everything else alone.</summary>
    public FakeSuppliedServiceControl RefusingStop(PackageId packageId, Problem? problem = null)
    {
        _stopRefusals[packageId.Value] =
            problem ?? Problem.Error(ProblemCodes.ServiceStopFailed, detail: packageId.Value);

        return this;
    }

    public Task<OperationResult> StartAsync(
        PackageId packageId,
        string version,
        CancellationToken cancellationToken = default) =>
        Record("start", packageId, _startRefusals);

    public Task<OperationResult> StopAsync(
        PackageId packageId,
        string version,
        CancellationToken cancellationToken = default) =>
        Record("stop", packageId, _stopRefusals);

    /// <summary>Arranges one Package's service to read as running, whatever was asked of it.</summary>
    /// <remarks>
    /// Set rather than derived from <see cref="Started"/>, because the two are different facts:
    /// a screen reads the state to show it, and the machine may well hold a service the user
    /// started somewhere else. Deriving it would make every "already running" case unreachable.
    /// </remarks>
    public HashSet<string> Running { get; } = new(StringComparer.Ordinal);

    /// <summary>Arranges one Package's run state to be unreadable rather than false.</summary>
    /// <remarks>
    /// A distinct case from "not running", and the reason it needs arranging: a caller that
    /// treats an unanswerable question as a "no" reports a stopped service it never observed.
    /// </remarks>
    public HashSet<string> Unreadable { get; } = new(StringComparer.Ordinal);

    public Task<OperationResult<bool>> IsRunningAsync(
        PackageId packageId,
        string version,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(Unreadable.Contains(packageId.Value)
            ? OperationResult<bool>.Failure(
                Problem.Error(ProblemCodes.ServiceStateUnreadable, detail: packageId.Value))
            : OperationResult<bool>.Success(Running.Contains(packageId.Value)));

    private Task<OperationResult> Record(
        string verb,
        PackageId packageId,
        Dictionary<string, Problem> refusals)
    {
        _operations.Add($"{verb}:{packageId.Value}");

        return Task.FromResult(refusals.TryGetValue(packageId.Value, out var refusal)
            ? OperationResult.Failure(refusal)
            : OperationResult.Success());
    }
}
