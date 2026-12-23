using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.PackageManager;
using DevServer.Core.Results;

namespace DevServer.Tests.Support;

/// <summary>
/// The operation planner as a caller above the Package Definition layer sees it: it takes a
/// Package, a version and the caller's choices, and answers with a request or with a reason.
/// </summary>
/// <remarks>
/// <para>
/// A double rather than <c>DeclaredOperationPlanner</c> over the shipped declarations, for
/// the reason Rule 12 gives: a screen test driven by shipped content would change its
/// meaning every time a declaration was edited, and the assertions here are about what the
/// screen does with an answer rather than about which answer the catalog gives. What the
/// shipped catalog actually plans is asserted where it belongs, in the planning tests.
/// </para>
/// <para>
/// <b>Every plan request is recorded, and that is the load-bearing part.</b> The one rule
/// this double exists to police is that a ViewModel never builds a request itself: only the
/// Package Definition layer may read a declaration (Rule 3, `14` §7.2 rule 2), so a screen
/// that produced an <see cref="InstallRequest"/> without coming through here would have read
/// one. A test asserts the request arrived, and a test asserts what was in it.
/// </para>
/// <para>
/// Refusals are arranged rather than default, because a refusal is the interesting case for
/// this build: the shipped catalog refuses every repair during planning (CR-28), and the
/// screen has to render that as an explanation with nothing changed.
/// </para>
/// </remarks>
internal sealed class FakePackageOperationPlanner : IPackageOperationPlanner
{
    private readonly List<InstallPlanRequest> _installs = [];
    private readonly List<UpdatePlanRequest> _updates = [];
    private readonly List<RepairPlanRequest> _repairs = [];
    private readonly List<RemovalPlanRequest> _removals = [];
    private readonly List<PackageId> _discoveries = [];

    /// <summary>Every installation the screen asked to have planned, in order.</summary>
    public IReadOnlyList<InstallPlanRequest> Installs => _installs;

    /// <summary>Every update the screen asked to have planned, in order.</summary>
    public IReadOnlyList<UpdatePlanRequest> Updates => _updates;

    /// <summary>Every repair the screen asked to have planned, in order.</summary>
    public IReadOnlyList<RepairPlanRequest> Repairs => _repairs;

    /// <summary>Every removal the screen asked to have planned, in order.</summary>
    public IReadOnlyList<RemovalPlanRequest> Removals => _removals;

    /// <summary>When set, planning an installation reports this instead of answering.</summary>
    public Problem? RefusesInstall { get; init; }

    /// <summary>When set, planning an update reports this instead of answering.</summary>
    public Problem? RefusesUpdate { get; init; }

    /// <summary>
    /// When set, planning a repair reports this instead of answering.
    /// </summary>
    /// <remarks>
    /// The state every shipped Package is in (CR-28): repair retrieves no artifact and every
    /// shipped repair acts on one, so it is refused here — before approval and before a
    /// restore point, with nothing on the machine touched.
    /// </remarks>
    public Problem? RefusesRepair { get; init; }

    /// <summary>When set, planning a removal reports this instead of answering.</summary>
    public Problem? RefusesRemoval { get; init; }

    /// <summary>Every Package the screen asked to have discovery planned for, in order.</summary>
    public IReadOnlyList<PackageId> Discoveries => _discoveries;

    /// <summary>When set, planning a discovery reports this instead of answering.</summary>
    public Problem? RefusesDiscovery { get; init; }

    /// <summary>
    /// What every operation of every Package is reported to need. Nothing, by default.
    /// </summary>
    /// <remarks>
    /// Nothing by default because most Packages need nothing, and a double that demanded a
    /// value from every test would make each unrelated screen test arrange one. The tests
    /// that care set it, which is also what makes the requirement visible in the test that
    /// asserts it.
    /// </remarks>
    public DeclaredValues Requires { get; init; } =
        new() { Values = [], RequiresDataDirectory = false };

    /// <summary>When set, asking what an operation needs reports this instead.</summary>
    /// <remarks>
    /// The catalog having no such Package, mostly. A screen that met this while building
    /// its form must not go on to offer an operation it cannot describe.
    /// </remarks>
    public Problem? RefusesRequiredValues { get; init; }

    /// <summary>Every operation the screen asked about, in order.</summary>
    /// <remarks>
    /// Recorded for the same reason the plan requests are: the rule this double polices is
    /// that a screen asks what an operation needs <em>before</em> it asks for a plan, and
    /// asking at all is the observable half of it.
    /// </remarks>
    public IReadOnlyList<(PackageId PackageId, PackageOperation Operation)> Asked => _asked;

    private readonly List<(PackageId, PackageOperation)> _asked = [];

    public OperationResult<DeclaredValues> RequiredValues(PackageId packageId, PackageOperation operation)
    {
        _asked.Add((packageId, operation));

        return RefusesRequiredValues is { } problem
            ? OperationResult<DeclaredValues>.Failure(problem)
            : OperationResult<DeclaredValues>.Success(Requires);
    }

    public OperationResult<InstallRequest> PlanInstall(InstallPlanRequest request)
    {
        _installs.Add(request);

        return RefusesInstall is { } problem
            ? OperationResult<InstallRequest>.Failure(problem)
            : OperationResult<InstallRequest>.Success(
                Install(request.PackageId, request.Version, request.PackagesRoot));
    }

    public OperationResult<UpdateRequest> PlanUpdate(UpdatePlanRequest request)
    {
        _updates.Add(request);

        return RefusesUpdate is { } problem
            ? OperationResult<UpdateRequest>.Failure(problem)
            : OperationResult<UpdateRequest>.Success(new UpdateRequest
            {
                Current = request.Current,
                Target = Install(request.Current.PackageId, request.TargetVersion, request.PackagesRoot),
            });
    }

    public IReadOnlyList<string> WritesSettings { get; init; } = [];

    public IReadOnlyList<string> SettingsFiles(InstallationRecord record) => WritesSettings;

    public OperationResult<RepairRequest> PlanRepair(RepairPlanRequest request)
    {
        _repairs.Add(request);

        return RefusesRepair is { } problem
            ? OperationResult<RepairRequest>.Failure(problem)
            : OperationResult<RepairRequest>.Success(new RepairRequest
            {
                InstallationRecord = request.InstallationRecord,
                Steps = [],
            });
    }

    public OperationResult<RemovalRequest> PlanRemoval(RemovalPlanRequest request)
    {
        _removals.Add(request);

        return RefusesRemoval is { } problem
            ? OperationResult<RemovalRequest>.Failure(problem)
            : OperationResult<RemovalRequest>.Success(new RemovalRequest
            {
                InstallationRecord = request.InstallationRecord,
                Dependants = request.Dependants,
            });
    }

    public OperationResult<DiscoveryRequest> PlanDiscovery(PackageId packageId)
    {
        _discoveries.Add(packageId);

        return RefusesDiscovery is { } problem
            ? OperationResult<DiscoveryRequest>.Failure(problem)
            : OperationResult<DiscoveryRequest>.Success(new DiscoveryRequest
            {
                PackageId = packageId,
                Plan = new DiscoveryPlan(),
            });
    }

    /// <summary>
    /// The installation request a planner would compose, with a plan that carries one step.
    /// </summary>
    /// <remarks>
    /// A step rather than none, because an operation with nothing to do is refused by the
    /// pipeline before it starts — so an empty plan would make every arranged success test
    /// pass for a reason that has nothing to do with what is being asserted.
    /// </remarks>
    private static InstallRequest Install(PackageId packageId, string version, string packagesRoot) => new()
    {
        PackageId = packageId,
        Version = version,
        PackagesRoot = packagesRoot,
        Location = "artifact.zip",
        IntegrityReference = $"{packageId.Value}/{version}",
        DeclarationRevision = "1",
        Plan = new StepPlan
        {
            PackageId = packageId,
            Operation = "install",
            DeclarationRevision = "1",
            Steps = [new PlannedStep { Kind = "extractArchive", Label = "1:extractArchive", ModifiesEnvironment = true }],
        },
    };
}
