using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.PackageManager;
using DevServer.Core.Results;
using Microsoft.Extensions.Logging;

namespace DevServer.Core.Modules.EnvironmentManager.Workflow;

/// <summary>
/// The Environment Manager: the one type that realizes <see cref="IEnvironmentOperations"/>.
/// </summary>
/// <remarks>
/// <para>
/// Composed of the workflows rather than containing them, so each stays independently
/// testable and none of them is reachable from outside the module. That is §6.14 rule 5a in
/// practice: the contract is the module's whole public surface, and the conformance suite
/// fails the build if another module reaches past it.
/// </para>
/// <para>
/// One edge out: Package Manager, for the only question this module cannot answer itself —
/// whether a Package is installed at a usable version (§6.10). <b>Still no edge to the Service
/// Manager</b>, now that CR-46 has made this module start things: what it holds is
/// <see cref="ISuppliedServiceControl"/>, a capability contract belonging to no module (§8.2
/// Category A) taking the two fields a <c>SuppliedPackage</c> already carries. The states that
/// depend on services still arrive as an argument the way resolved steps and resolved
/// requirements do, and §6.11's permitted-edge table is unchanged.
/// </para>
/// <para>
/// It defines, validates, reports — and, since CR-46 was answered, activates. It still never
/// installs or configures anything, and the enforcement is that there is no method here that
/// could: boundary by capability rather than by discipline. Activation is the one exception
/// `05` always described, and what it may do is bounded by the two operations
/// <see cref="ISuppliedServiceControl"/> offers rather than by this module's restraint.
/// </para>
/// <para>
/// <b>Nothing here carries a Project identifier</b> (CR-24). An Environment several Projects
/// share cannot hold a reference to one of them; "which Projects use this Environment" is a
/// query the Project Manager can always answer, while a stored back-reference has to be
/// maintained and is wrong from the first Project that is removed.
/// </para>
/// </remarks>
public sealed class EnvironmentManagerModule : IEnvironmentOperations
{
    /// <summary>Names this module in a <see cref="Problem"/>, per `07`.</summary>
    private const string Component = "EnvironmentManager";

    private readonly IEnvironmentStore _store;
    private readonly EnvironmentValidator _validator;
    private readonly EnvironmentActivator _activator;
    private readonly IClock _clock;
    private readonly ILogger<EnvironmentManagerModule> _log;

    /// <summary>Creates the module over the store it reads, the module it asks, and the two
    /// capabilities activation needs.</summary>
    /// <remarks>
    /// <see cref="ISuppliedServiceControl"/> and <see cref="IDeclaredDependencySource"/> are
    /// both contracts belonging to no module, and neither is a module edge: the first is how
    /// this module starts a service without reaching into the Service Manager, the second is
    /// how it learns the order without reading a declaration itself — Rule 3 leaves that to L2,
    /// and this is the same projection T-210 built for the pre-approval dependency check.
    /// </remarks>
    public EnvironmentManagerModule(
        IEnvironmentStore store,
        IPackageOperations packages,
        ISuppliedServiceControl services,
        IDeclaredDependencySource dependencies,
        IClock clock,
        ILogger<EnvironmentManagerModule> log)
    {
        _store = store;
        _clock = clock;
        _log = log;
        _validator = new EnvironmentValidator(packages, log);
        _activator = new EnvironmentActivator(services, dependencies, log);
    }

    /// <inheritdoc />
    public async Task<OperationResult<DevelopmentEnvironment>> CreateAsync(
        CreateEnvironmentRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (string.IsNullOrWhiteSpace(request.Name))
        {
            return OperationResult<DevelopmentEnvironment>.Failure(
                Problem.Error(ProblemCodes.EnvironmentNameMissing, component: Component));
        }

        // Nothing is checked about what it supplies. An Environment may be created with a
        // Package that is not installed, or with none at all: refusing would make the order
        // of the work the user's problem — install everything, then describe what you wanted
        // — and `05` has an Incomplete state precisely so that describing and satisfying can
        // happen in either order.
        var environment = new DevelopmentEnvironment
        {
            Id = EnvironmentId.New(),
            Name = request.Name,
            Supplies = request.Supplies,
            IsAutomatic = request.IsAutomatic,

            // From the injected clock (Rule 12). Read from a static, two Environments created
            // inside one test would carry times that differ by whatever the machine was doing
            // between the two calls.
            CreatedAt = _clock.UtcNow,
        };

        var stored = await _store.AddAsync(environment, cancellationToken).ConfigureAwait(false);

        if (!stored.IsSuccess)
        {
            _log.LogWarning(
                "Defining environment {Environment} could not be recorded",
                environment.Id.Value);

            // Reporting success here would hand back an identifier that resolves to nothing
            // the next time anybody asks for it.
            return OperationResult<DevelopmentEnvironment>.Failure(Carried(stored.Problems));
        }

        return OperationResult<DevelopmentEnvironment>.Success(environment);
    }

    /// <inheritdoc />
    public async Task<OperationResult> ChangeAsync(
        DevelopmentEnvironment environment,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(environment);

        return string.IsNullOrWhiteSpace(environment.Name)
            ? OperationResult.Failure(Problem.Error(ProblemCodes.EnvironmentNameMissing, component: Component))
            : await _store.ReplaceAsync(environment, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public Task<OperationResult> RemoveAsync(EnvironmentId environmentId, CancellationToken cancellationToken = default) =>
        _store.RemoveAsync(environmentId, cancellationToken);

    /// <inheritdoc />
    /// <remarks>
    /// The store's answer, unaltered. It is the store that knows whether the identifier holds
    /// nothing or could not be read at all, and those lead somewhere different — a caller that
    /// treats a locked file as an absence drops a Project's Environment reference over it.
    /// Replacing both with one code here would destroy that distinction at the only boundary
    /// that still has it.
    /// </remarks>
    public Task<OperationResult<DevelopmentEnvironment>> GetAsync(
        EnvironmentId environmentId,
        CancellationToken cancellationToken = default) =>
        _store.GetAsync(environmentId, cancellationToken);

    /// <inheritdoc />
    public async Task<IReadOnlyList<DevelopmentEnvironment>> ListAsync(
        CancellationToken cancellationToken = default)
    {
        var environments = await _store.GetAllAsync(cancellationToken).ConfigureAwait(false);

        // Ordered ordinally rather than by the user's culture. Names need not be unique, so
        // the identifier is what settles a tie and makes two reads agree; and a
        // culture-sensitive order would put the same rows in different places depending on
        // which language the shell happens to be showing, which is a difference nothing in
        // `05` asks for and one no caller could reproduce.
        return
        [
            .. environments
                .OrderBy(environment => environment.Name, StringComparer.OrdinalIgnoreCase)
                .ThenBy(environment => environment.Id.Value, StringComparer.Ordinal),
        ];
    }

    /// <inheritdoc />
    public async Task<EnvironmentReport> ValidateAsync(
        EnvironmentId environmentId,
        CancellationToken cancellationToken = default)
    {
        var found = await _store.GetAsync(environmentId, cancellationToken).ConfigureAwait(false);

        return found is { IsSuccess: true, Value: { } environment }
            ? await _validator.ValidateAsync(environment, cancellationToken).ConfigureAwait(false)
            : AbsentReport(environmentId, found.Problems);
    }

    /// <inheritdoc />
    public async Task<EnvironmentReport> StatusAsync(
        EnvironmentStatusRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var found = await _store
            .GetAsync(request.EnvironmentId, cancellationToken)
            .ConfigureAwait(false);

        if (found is not { IsSuccess: true, Value: { } environment })
        {
            return AbsentReport(request.EnvironmentId, found.Problems);
        }

        // Validation runs first and unconditionally, including when the caller has supplied
        // service states saying everything is up. Letting an observation override it would
        // report Running for an Environment whose Package is not installed, and a Project
        // started on the strength of that report would fail at the point of use — after the
        // user was told the Environment was fine.
        var validated = await _validator.ValidateAsync(environment, cancellationToken).ConfigureAwait(false);

        return validated with
        {
            Status = EnvironmentValidator.Observe(validated.Status, request.ServiceStates),
        };
    }

    /// <inheritdoc />
    public async Task<CompatibilityReport> CanAssignAsync(
        EnvironmentId environmentId,
        IReadOnlyList<PackageRequirement> requirements,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(requirements);

        var found = await _store.GetAsync(environmentId, cancellationToken).ConfigureAwait(false);

        if (found is not { IsSuccess: true, Value: { } environment })
        {
            // Not compatible, and for a reason no requirement explains — so the store's
            // problems travel and Unmet stays empty. Listing every requirement as unmet would
            // tell the user to add Packages to an Environment that is not there.
            return new CompatibilityReport
            {
                EnvironmentId = environmentId,
                Unmet = [],
                Problems = Carried(found.Problems),
            };
        }

        return EnvironmentCompatibilityChecker.Check(environment, requirements);
    }

    /// <inheritdoc />
    /// <remarks>
    /// <para>
    /// <b>Validated first, and refused if it is not Ready.</b> `05` requires validation before
    /// anything starts, and the alternative is worse than a refusal: starting the Packages that
    /// happen to be installed would leave an Environment the user was told is incomplete
    /// half-running, and the half that is missing is exactly the half a Project would then fail
    /// on. What comes back says which Packages are unmet, which is the answer that leads
    /// somewhere.
    /// </para>
    /// <para>
    /// Everything after that is <see cref="EnvironmentActivator"/>: the order derived from the
    /// declared dependencies, and CR-46(b)'s containment when one of them will not start.
    /// </para>
    /// </remarks>
    public async Task<OperationResult> ActivateAsync(
        EnvironmentId environmentId,
        CancellationToken cancellationToken = default)
    {
        var found = await _store.GetAsync(environmentId, cancellationToken).ConfigureAwait(false);

        if (found is not { IsSuccess: true, Value: { } environment })
        {
            return OperationResult.Failure(Carried(found.Problems));
        }

        var validated = await _validator.ValidateAsync(environment, cancellationToken).ConfigureAwait(false);

        if (validated.Status is not EnvironmentStatus.Ready)
        {
            _log.LogWarning(
                "Environment {Environment} was not activated: it is {Status}",
                environmentId.Value,
                validated.Status);

            return OperationResult.Failure(Carried(validated.Problems));
        }

        return await _activator.ActivateAsync(environment, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    /// <remarks>
    /// <b>Not validated first, unlike activation.</b> An Environment that has become incomplete
    /// — a Package uninstalled underneath it — is precisely one whose services someone still
    /// wants stopped, and refusing on the grounds that it is no longer Ready would leave them
    /// running with no way to stop them from here. What cannot be resolved is reported by the
    /// sweep, one Package at a time.
    /// </remarks>
    public async Task<OperationResult> DeactivateAsync(
        EnvironmentId environmentId,
        CancellationToken cancellationToken = default)
    {
        var found = await _store.GetAsync(environmentId, cancellationToken).ConfigureAwait(false);

        return found is { IsSuccess: true, Value: { } environment }
            ? await _activator.DeactivateAsync(environment, cancellationToken).ConfigureAwait(false)
            : OperationResult.Failure(Carried(found.Problems));
    }

    /// <summary>The report returned when the identifier answers to nothing.</summary>
    /// <remarks>
    /// <c>Invalid</c>, because the five states of `05` are closed — neither extended nor
    /// reduced — and it is the only one of them that does not assert something about a
    /// definition that is not there: <c>Incomplete</c> would invite the user to install a
    /// Package for an Environment nothing holds, and <c>Ready</c> would be a claim about
    /// nothing. Which of "it is not there" and "it could not be read" happened travels in the
    /// problems, where the store put it and where a caller reads it.
    /// </remarks>
    private static EnvironmentReport AbsentReport(
        EnvironmentId environmentId,
        IReadOnlyList<Problem> reported) => new()
        {
            EnvironmentId = environmentId,
            Status = EnvironmentStatus.Invalid,
            Problems = Carried(reported),
        };

    /// <summary>What the store reported, or a stand-in when it reported nothing.</summary>
    /// <remarks>
    /// A refusal carrying no problem would reach the caller as a failure with nothing in it to
    /// show the user or write to the log — the one outcome a reported condition exists to
    /// prevent.
    /// </remarks>
    private static Problem[] Carried(IReadOnlyList<Problem> reported)
    {
        if (reported.Count > 0)
        {
            return [.. reported];
        }

        return [Problem.Error(ProblemCodes.EnvironmentUnavailable, component: Component)];
    }
}
