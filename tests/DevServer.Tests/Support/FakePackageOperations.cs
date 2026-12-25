using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.PackageManager;
using DevServer.Core.Results;

namespace DevServer.Tests.Support;

/// <summary>
/// The Package Manager as the two modules that reach it see it: recorded, and answerable
/// for exactly the members they use.
/// </summary>
/// <remarks>
/// <para>
/// Two module edges arrive here and each uses one member. The <b>Repair Manager</b> reaches
/// <see cref="RepairAsync"/>, and the interesting cases are what it does around that call —
/// refusing to make it at all without approval and a captured point, and putting the
/// environment back when it fails. Standing the real <c>PackageManagerModule</c> up behind
/// it would give both modules the same restore-point double, and "which of the two took this
/// point" is precisely what those tests are about.
/// </para>
/// <para>
/// The <b>Project Manager</b> reaches <see cref="StatusAsync"/>, for slice 3.7: whether a
/// required Package is installed at a usable version. A double is what makes that testable
/// at all — the alternative is a verification whose answer depends on what happens to be
/// installed on the machine running the tests, which is the one kind of test that cannot be
/// relied on (Rule 12).
/// </para>
/// <para>
/// The <b>Packages screen</b> is the third caller and it reaches five operations, so
/// install, update, remove and discover are arrangeable — but only by a test that says so. Left
/// unarranged they still throw, and that stays load-bearing: the Project Manager is supposed
/// to be able to ask a question and unable to run an operation, and a double that quietly
/// answered <c>InstallAsync</c> for everyone would let a regression through in the exact
/// place `04` cares about.
/// </para>
/// <para>
/// The remaining members throw unconditionally. A double that answered them would be
/// inventing a Package Manager no test asserts anything about, and the first caller to reach
/// one by accident should find out rather than be handed an empty report that looks like a
/// result.
/// </para>
/// </remarks>
internal sealed class FakePackageOperations : IPackageOperations
{
    /// <summary>What a question for several operations is made of, told by the Package and its version.</summary>
    public ApprovalRequest DescribeInstall(InstallRequest request) => new()
    {
        OperationCode = "PackageInstall",
        Component = request.PackageId.Value,
        Effects = [new ApprovalEffect { Kind = ApprovalEffectKind.Create, Target = $"{request.PackageId.Value}/{request.Version}" }],
    };

    private const string Unreached =
        "Only RepairAsync, StatusAsync, AvailableUpdateAsync and the arranged operations are reached.";

    private const string NotArranged =
        "This operation was reached without a test arranging it. Set the matching property.";

    private readonly List<RepairRequest> _repairs = [];
    private readonly List<InstallRequest> _installs = [];
    private readonly List<UpdateRequest> _updates = [];
    private readonly List<RemovalRequest> _removals = [];
    private readonly List<PackageId> _statusQueries = [];
    private readonly List<DiscoveryRequest> _discoveries = [];

    /// <summary>Every repair that was asked for, in order.</summary>
    public IReadOnlyList<RepairRequest> Repairs => _repairs;

    /// <summary>Every installation that was asked for, in order.</summary>
    public IReadOnlyList<InstallRequest> Installs => _installs;

    /// <summary>
    /// Every update that was actually run, in order.
    /// </summary>
    /// <remarks>
    /// Named apart from <see cref="Updates"/>, which arranges whether an update is
    /// <em>available</em>. The two are opposite ends of the same operation and sharing a name
    /// would make "no update was run" and "no update was offered" indistinguishable in a
    /// test — which is the exact distinction several of them are about.
    /// </remarks>
    public IReadOnlyList<UpdateRequest> UpdatesRun => _updates;

    /// <summary>Every removal that was asked for, in order.</summary>
    public IReadOnlyList<RemovalRequest> Removals => _removals;

    /// <summary>Every discovery that was asked for, in order.</summary>
    public IReadOnlyList<DiscoveryRequest> Discoveries => _discoveries;

    /// <summary>
    /// What an installation does, when a test says it may happen at all.
    /// </summary>
    /// <remarks>
    /// A delegate rather than a report, so a test can hold the operation open — which is the
    /// only way to observe what the screen looks like <em>while</em> one is running, and
    /// "every other action is disabled" is a rule that only exists during that window.
    /// </remarks>
    public Func<InstallRequest, CancellationToken, Task<InstallReport>>? Installing { get; init; }

    /// <inheritdoc cref="Installing" />
    public Func<UpdateRequest, CancellationToken, Task<UpdateReport>>? Updating { get; init; }

    /// <inheritdoc cref="Installing" />
    public Func<RemovalRequest, CancellationToken, Task<RemovalReport>>? Removing { get; init; }

    /// <inheritdoc cref="Installing" />
    public Func<DiscoveryRequest, CancellationToken, Task<DiscoveryOutcome>>? Discovering { get; init; }

    /// <summary>Every Package whose state was asked for, in order.</summary>
    /// <remarks>
    /// Recorded so a test can assert that verification asked about each requirement once and
    /// about nothing else. A verifier that asked twice would be doing twice the work on a
    /// machine where the answer costs a directory walk, and one that asked about a Package
    /// nobody required would be reporting on something the Project never named.
    /// </remarks>
    public IReadOnlyList<PackageId> StatusQueries => _statusQueries;

    /// <summary>What is installed, by Package. Anything absent is installed nowhere.</summary>
    /// <remarks>
    /// Versions rather than a boolean, because the question slice 3.7 asks is not "is it
    /// there" but "is it there at a version this Project can use" — and the two answers part
    /// company exactly where <see cref="UnmetReason.VersionOutOfRange"/> lives.
    /// </remarks>
    public IReadOnlyDictionary<PackageId, IReadOnlyList<string>> Installed { get; init; } =
        new Dictionary<PackageId, IReadOnlyList<string>>();

    /// <summary>The update answer per Package, for the Packages screen.</summary>
    public IReadOnlyDictionary<PackageId, UpdateAvailability> Updates { get; init; } =
        new Dictionary<PackageId, UpdateAvailability>();

    /// <summary>
    /// The declared-dependency answer per Package, for the pre-approval check T-210 wires
    /// into installing. Absent from the dictionary means satisfied -- so existing tests
    /// that never arrange this keep installing without having to say so.
    /// </summary>
    public IReadOnlyDictionary<PackageId, OperationResult<DependencyReport>> OwnDependencies
        { get; init; } = new Dictionary<PackageId, OperationResult<DependencyReport>>();

    /// <summary>What else a repair does, such as stopping the service it is about.</summary>
    public Action? OnRepair { get; set; }

    /// <summary>When set, the repair reports this problem instead of succeeding.</summary>
    public Problem? Fails { get; init; }

    /// <summary>Whether a repair that fails had begun to change files.</summary>
    public bool FailsHalfWay { get; init; }

    /// <summary>Recorded paths the repair left absent, reported as the real one reports them.</summary>
    public IReadOnlyList<string> StillMissing { get; init; } = [];

    public Task<RepairReport> RepairAsync(
        RepairRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        _repairs.Add(request);
        OnRepair?.Invoke();

        var record = request.InstallationRecord;

        return Task.FromResult(new RepairReport
        {
            PackageId = record.PackageId,
            Version = record.Version,
            Result = Fails is not { } problem ? OperationResult.Success()
                : FailsHalfWay ? OperationResult.Partial([], ["1:extractArchive"], problem)
                : OperationResult.Failure(problem),
            StillMissing = StillMissing,
        });
    }

    public Task<OperationResult> ExecuteAsync(
        PackageOperationRequest request,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException(Unreached);

    /// <summary>Discovers, when a test arranged what discovery does.</summary>
    public Task<DiscoveryOutcome> DiscoverAsync(
        DiscoveryRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        // Several rows are looked for at once.
        lock (_discoveries)
        {
            _discoveries.Add(request);
        }

        return Discovering is { } discovering
            ? discovering(request, cancellationToken)
            : throw new NotSupportedException(NotArranged);
    }

    public Task<DependencyReport> VerifyDependenciesAsync(
        DependencyCheckRequest request,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException(Unreached);

    public Task<OperationResult<DependencyReport>> VerifyOwnDependenciesAsync(
        PackageId packageId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(OwnDependencies.TryGetValue(packageId, out var arranged)
            ? arranged
            : OperationResult<DependencyReport>.Success(new DependencyReport
            {
                PackageId = packageId,
                Unmet = [],
                Conflicts = [],
            }));

    /// <summary>Installs, when a test arranged what installing does.</summary>
    /// <remarks>
    /// The progress channel is passed through unused. Nothing here reports through it,
    /// because a <see cref="Progress{T}"/> hands its callback to whatever synchronization
    /// context created it — so a report raised from a test would arrive on the thread pool at
    /// a time no assertion can depend on. What progress <em>looks like</em> is asserted
    /// directly, against the presentation type that maps it.
    /// </remarks>
    public Task<InstallReport> InstallAsync(
        InstallRequest request,
        IProgress<RetrievalProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        _installs.Add(request);

        return Installing is { } installing
            ? installing(request, cancellationToken)
            : throw new NotSupportedException(NotArranged);
    }

    /// <summary>Whether an update can be taken, as the Packages screen asks it.</summary>
    /// <remarks>
    /// The default is <see cref="UpdateAvailabilityReason.NotInstalled"/> with no selected
    /// version, which is what the screen sees for a Package nothing is installed for.
    /// <see cref="Updates"/> arranges the interesting answers — in particular
    /// <see cref="UpdateAvailabilityReason.NewerVersionNotObtainable"/>, which must never
    /// read as "up to date" and is the state every shipped Package is in today.
    /// </remarks>
    public Task<UpdateAvailability> AvailableUpdateAsync(
        PackageId packageId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(Updates.TryGetValue(packageId, out var arranged)
            ? arranged
            : new UpdateAvailability
            {
                PackageId = packageId,
                Reason = UpdateAvailabilityReason.NotInstalled,
                Newer = [],
            });

    /// <inheritdoc cref="InstallAsync" />
    public Task<UpdateReport> UpdateAsync(
        UpdateRequest request,
        IProgress<RetrievalProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        _updates.Add(request);

        return Updating is { } updating
            ? updating(request, cancellationToken)
            : throw new NotSupportedException(NotArranged);
    }

    /// <summary>Removes, when a test arranged what removing does.</summary>
    public Task<RemovalReport> RemoveAsync(
        RemovalRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        _removals.Add(request);

        return Removing is { } removing
            ? removing(request, cancellationToken)
            : throw new NotSupportedException(NotArranged);
    }

    /// <summary>What is installed for one Package, as the real module reports it.</summary>
    /// <remarks>
    /// The same two states <c>PackageManagerModule.StatusAsync</c> reports:
    /// <see cref="PackageState.Available"/> with an empty version list when nothing is
    /// installed, <see cref="PackageState.Ready"/> otherwise. Both are answers rather than
    /// failures — `03` treats "not installed" as an ordinary state of a Package, and a double
    /// that reported it as a problem would have the Project Manager treating a missing
    /// requirement as a broken lookup.
    /// </remarks>
    public Task<PackageStatus> StatusAsync(
        PackageId packageId,
        CancellationToken cancellationToken = default)
    {
        _statusQueries.Add(packageId);

        var installed = Installed.TryGetValue(packageId, out var versions) ? versions : [];

        return Task.FromResult(new PackageStatus
        {
            PackageId = packageId,
            State = installed.Count > 0 ? PackageState.Ready : PackageState.Available,
            ResolvedVersion = installed.Count > 0 ? installed[0] : null,
            InstalledVersions = installed,
        });
    }
}
