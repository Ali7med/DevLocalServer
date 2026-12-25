using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.EnvironmentManager;
using DevServer.Core.Modules.PackageManager;
using DevServer.Core.Modules.ServiceManager;
using DevServer.Core.Results;
using Microsoft.Extensions.Logging;

namespace DevServer.Core.Modules.ProjectManager.Workflow;

/// <summary>
/// The Project Manager: the one type that realizes <see cref="IProjectOperations"/>.
/// </summary>
/// <remarks>
/// <para>
/// Composed of the workflows rather than containing them, so each stays independently
/// testable and none of them is reachable from outside the module. That is `14` §6.14 rule
/// 5a in practice: the contract is the module's whole public surface, and the conformance
/// suite fails the build if another module reaches past it.
/// </para>
/// <para>
/// <b>Three edges out, and all three of the ones §6.11 permits.</b> The Package Manager, for
/// required-package verification (slice 3.7) — whether a Package is installed at a version
/// this Project can use is the one question this module cannot answer from anything it owns.
/// The Environment Manager, for whether an Environment meets those requirements before it is
/// assigned (CR-24). And, since CR-46 was answered, the Service Manager, which the start, stop
/// and restart verbs act through. Everything else injected here is an outward capability
/// contract belonging to no module (§8.2 Category A), including
/// <see cref="IProjectServiceResolver"/> — CR-43's answer, and the reason the list stops at
/// three rather than growing to include the Version and Configuration Managers.
/// </para>
/// <para>
/// <b>The Package Manager edge carries a question, not a command.</b> Of its nine operations
/// this module uses exactly one, <see cref="IPackageOperations.StatusAsync"/>, and it is
/// handed to a static workflow rather than held as a field — so nothing on any path here can
/// install, update, repair or remove a Package. `04` asks for Packages to be
/// <em>verified</em> before a Project starts, and a module that could also install them
/// would eventually be asked to. The Environment Manager edge is the same shape: one
/// question, <c>CanAssignAsync</c>, handed to <see cref="ProjectEnvironmentAssigner"/>.
/// </para>
/// <para>
/// <b>The Service Manager edge is the one that acts</b>, and it is held for a reason nothing
/// else could serve: a start made through it records
/// <c>ServiceRequester.ForProject</c>, which is the fact CR-4 needs. Resolving what to start
/// is kept off it entirely — that is <see cref="IProjectServiceResolver"/>, which changes
/// nothing and could not have recorded who asked.
/// </para>
/// <para>
/// <b>The user's source tree is read and never written.</b> Of the contracts injected
/// here, exactly one can change anything under the Project's own directory
/// (<see cref="IProjectFileRemover"/>), it is held only by <see cref="ProjectRemover"/>, and
/// it runs only when the user chose it in the question a removal asks. `04` states that
/// guarantee twice — importing must not modify the project files, removing must not delete
/// them — and this is what makes it a property of the object graph rather than of everyone's
/// care.
/// </para>
/// </remarks>
public sealed class ProjectManagerModule : IProjectOperations
{
    /// <summary>Names this module in a <see cref="Problem"/>, per `07`.</summary>
    private const string Component = "ProjectManager";

    private readonly IProjectStore _store;
    private readonly IStartedProjects _started;
    private readonly IProjectInspector _inspector;
    private readonly IProjectTypeSource _types;
    private readonly IProjectSites _sites;
    private readonly IProjectConfigurationStore _configuration;
    private readonly IPackageOperations _packages;
    private readonly IEnvironmentOperations _environments;
    private readonly IServiceOperations _services;
    private readonly IProjectServiceResolver _resolver;
    private readonly IDeclaredDependencySource _dependencies;
    private readonly IProjectProcesses _processes;
    private readonly IProjectActivity _activity;
    private readonly ProjectRegistrar _registrar;
    private readonly ProjectRemover _remover;
    private readonly ILogger<ProjectManagerModule> _log;

    /// <summary>One at a time: an Environment is not deleted while a Project is being given it.</summary>
    private readonly SemaphoreSlim _assigning = new(1, 1);

    /// <summary>Creates the module over the stores it reads and the capabilities it uses.</summary>
    /// <remarks>
    /// <paramref name="packages"/>, <paramref name="environments"/> and
    /// <paramref name="services"/> are the three module edges §6.11 permits, and all three
    /// arrive as published contracts rather than as workflows of the modules that realize them
    /// — §6.14 rule 5a, checked by the conformance suite. The first two are used for one
    /// question each and never for an operation; the third is the only one that acts, and it
    /// acts only from the three verbs `04` names. Everything else is Category A:
    /// <paramref name="resolver"/> answers what a Project's services are (CR-43) and
    /// <paramref name="dependencies"/> what one Package requires, which is what CR-46(a)
    /// orders by.
    /// </remarks>
    public ProjectManagerModule(
        IProjectStore store,
        IStartedProjects started,
        IProjectConfigurationStore configuration,
        IProjectInspector inspector,
        IProjectTypeSource types,
        IProjectSites sites,
        IProjectFileRemover files,
        IPackageOperations packages,
        IEnvironmentOperations environments,
        IServiceOperations services,
        IProjectServiceResolver resolver,
        IDeclaredDependencySource dependencies,
        IProjectProcesses processes,
        IProjectActivity activity,
        IApprovalService approval,
        IClock clock,
        ILogger<ProjectManagerModule> log)
    {
        _store = store;
        _started = started;
        _inspector = inspector;
        _types = types;
        _sites = sites;
        _configuration = configuration;
        _packages = packages;
        _environments = environments;
        _services = services;
        _resolver = resolver;
        _dependencies = dependencies;
        _processes = processes;
        _activity = activity;
        _log = log;
        _registrar = new ProjectRegistrar(store, inspector, clock, log);
        _remover = new ProjectRemover(store, configuration, files, processes, approval, StopStartedAsync, IsMaking, log);
    }

    /// <inheritdoc />
    public Task<OperationResult<Project>> RegisterAsync(
        ProjectRegistrationRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        return _registrar.RegisterAsync(request, ProjectOrigin.Registered, cancellationToken);
    }

    /// <inheritdoc />
    /// <remarks>
    /// The same workflow as <see cref="RegisterAsync"/>, with a different recorded origin.
    /// `04` gives the two operations the same inputs and no different behaviour, so this
    /// build gives them none either — and the one thing an import must not do, touching the
    /// project's files, it cannot do, because nothing on this path holds a contract that
    /// could.
    /// </remarks>
    public Task<OperationResult<Project>> ImportAsync(
        ProjectRegistrationRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        return _registrar.RegisterAsync(request, ProjectOrigin.Imported, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<OperationResult> ChangeAsync(
        ProjectId projectId, string name, ProjectType type, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return OperationResult.Failure(Problem.Error(ProblemCodes.ProjectNameMissing, component: Component));
        }

        if (string.IsNullOrEmpty(type.Value))
        {
            return OperationResult.Failure(Problem.Error(ProblemCodes.ProjectTypeUnsupported, component: Component));
        }

        // What makes it goes by its kind until it is finished.
        if (_activity.Current.Any(job => job.IsMaking && job.Project == projectId))
        {
            return OperationResult.Failure(Problem.Error(ProblemCodes.ProjectBeingMade, name));
        }

        return await _store.ChangeAsync(projectId, name.Trim(), type, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<ProjectTypeIdentification>> FindInsideAsync(string folder, CancellationToken cancellationToken = default)
    {
        var located = await _registrar.ResolveAsync(folder, cancellationToken).ConfigureAwait(false);
        var types = await _types.ReadAsync(cancellationToken).ConfigureAwait(false);

        if (located.FullPath is not { } fullPath || types.Value is not { } known)
        {
            return [];
        }

        var listed = (await _store.GetAllAsync(cancellationToken).ConfigureAwait(false))
            .Select(project => project.Location.TrimEnd('\\'))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var found = new List<ProjectTypeIdentification>();

        foreach (var inside in await _inspector.FoldersAsync(fullPath, cancellationToken).ConfigureAwait(false))
        {
            if (!listed.Contains(inside.TrimEnd('\\')) &&
                await _inspector.RecogniseAsync(inside, known, cancellationToken).ConfigureAwait(false) is { } type)
            {
                found.Add(ProjectTypeIdentifier.Recognised(inside, type));
            }
        }

        return found;
    }

    /// <inheritdoc />
    public async Task<ProjectTypeIdentification> IdentifyTypeAsync(
        string location,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(location))
        {
            return ProjectTypeIdentifier.Unexaminable(
                location ?? string.Empty,
                Problem.Error(ProblemCodes.ProjectLocationMissing, component: Component));
        }

        // The location is examined first: a folder that is not there and a folder this
        // application cannot classify are two different answers, and only one of them is
        // fixed by the user choosing a type by hand.
        var located = await _registrar.ResolveAsync(location, cancellationToken).ConfigureAwait(false);

        if (located.Problem is { } problem)
        {
            return ProjectTypeIdentifier.Unexaminable(location, problem);
        }

        var types = await _types.ReadAsync(cancellationToken).ConfigureAwait(false);

        if (types.Value is not { } known)
        {
            return ProjectTypeIdentifier.Unavailable(located.FullPath!, [.. types.Problems]);
        }

        return await _inspector.RecogniseAsync(located.FullPath!, known, cancellationToken).ConfigureAwait(false) is { } recognised
            ? ProjectTypeIdentifier.Recognised(located.FullPath!, recognised)
            : ProjectTypeIdentifier.Unavailable(located.FullPath!);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<Project>> ListAsync(CancellationToken cancellationToken = default)
    {
        var projects = await _store.GetAllAsync(cancellationToken).ConfigureAwait(false);

        // Ordered ordinally rather than by the user's culture. Names need not be unique, so
        // the identifier is what settles a tie and makes two reads agree; and a
        // culture-sensitive order would put the same rows in different places depending on
        // which language the shell happens to be showing, which is a difference nothing in
        // `04` asks for and one no caller could reproduce (Rule 12).
        return
        [
            .. projects
                .OrderBy(project => project.Name, StringComparer.OrdinalIgnoreCase)
                .ThenBy(project => project.Id.Value, StringComparer.Ordinal),
        ];
    }

    /// <inheritdoc />
    /// <remarks>
    /// The store's answer, unaltered. It is the store that knows whether the identifier holds
    /// nothing or could not be read at all, and those lead somewhere different — a caller
    /// that treats a locked file as an absence drops a registration over it. Replacing both
    /// with one code here would destroy that distinction at the only boundary that still has
    /// it.
    /// </remarks>
    public Task<OperationResult<Project>> GetAsync(
        ProjectId projectId,
        CancellationToken cancellationToken = default) =>
        _store.GetAsync(projectId, cancellationToken);

    /// <inheritdoc />
    public async Task<OperationResult<ProjectReport>> StatusAsync(
        ProjectId projectId,
        CancellationToken cancellationToken = default)
    {
        var found = await _store.GetAsync(projectId, cancellationToken).ConfigureAwait(false);

        if (found is not { IsSuccess: true, Value: not null })
        {
            // A reported absence rather than one of `04`'s four states. Those describe a
            // Project; none of them describes the absence of one, and pressing
            // <c>Failed</c> into that role would tell the user something went wrong with a
            // Project they do not have.
            return OperationResult<ProjectReport>.Failure(Carried(found.Problems));
        }

        var started = await _started.StartedAsync(cancellationToken).ConfigureAwait(false);
        var (report, _) = await ObserveAsync(projectId, started.Contains(projectId), cancellationToken).ConfigureAwait(false);

        return OperationResult<ProjectReport>.Success(report);
    }

    /// <summary>What a registered Project is doing, and the services that say so.</summary>
    private async Task<(ProjectReport Report, IReadOnlyList<ServiceReport> Services)> ObserveAsync(
        ProjectId projectId,
        bool started,
        CancellationToken cancellationToken)
    {
        var resolved = await _resolver.ResolveAsync(projectId, cancellationToken).ConfigureAwait(false);

        if (resolved is not { IsSuccess: true, Value: { } subjects })
        {
            // Registered, carrying why nothing could be looked at. A Project with no assigned
            // Environment, or one whose Environment supplies something that is not installed,
            // is a Project that cannot run — and none of `04`'s other three states says that.
            // Failed would say a start went wrong, when no start was ever attempted.
            return (new ProjectReport
            {
                ProjectId = projectId,
                Status = ProjectStatus.Registered,
                Problems = resolved.Problems,
            }, []);
        }

        var reports = await _services.StatusAsync(subjects, cancellationToken).ConfigureAwait(false);

        // Observed, never remembered. `14` §21 settled this for the Environment's status and
        // it holds here for the same reason: a status written down when a start succeeded is
        // wrong the moment anything else touches the machine, and the Services applet is
        // something else. A Package that declares no service is not counted — an Environment
        // supplying a toolchain with nothing to run would otherwise hold every Project that
        // uses it at Stopped forever.
        var declared = reports.Where(report => report.IsDeclared).ToArray();

        // Running services are not enough. Another Project may have started them, and one nobody
        // started must not keep them up when that one is stopped (CR-48). Its address may also
        // still answer with a page that is not its own (CR-53).
        var status = started && declared.Length > 0 && declared.All(report => report.IsRunning) &&
            await _sites.IsServedAsync(projectId, cancellationToken).ConfigureAwait(false) &&
            await _processes.AnswersAsync(projectId, cancellationToken).ConfigureAwait(false) is not false
            ? ProjectStatus.Running
            : ProjectStatus.Stopped;

        return (new ProjectReport
        {
            ProjectId = projectId,

            // Nothing declared at all is Registered rather than Stopped: there is no service
            // to be stopped, so saying so would describe a state this Project cannot be in.
            Status = declared.Length == 0 ? ProjectStatus.Registered : status,
            Problems = [.. resolved.Problems, .. declared.SelectMany(report => report.Problems)],
        }, declared);
    }

    /// <summary>Every other Project that was started and still runs, with its services (CR-48).</summary>
    private async Task<IReadOnlyList<(ProjectId Id, IReadOnlyList<ServiceReport> Services)>> OthersRunningAsync(
        ProjectId projectId,
        CancellationToken cancellationToken)
    {
        var running = new List<(ProjectId, IReadOnlyList<ServiceReport>)>();

        foreach (var other in await _started.StartedAsync(cancellationToken).ConfigureAwait(false))
        {
            if (other == projectId)
            {
                continue;
            }

            var (report, services) = await ObserveAsync(other, started: true, cancellationToken).ConfigureAwait(false);

            if (report.Status is ProjectStatus.Running)
            {
                running.Add((other, services));
            }
        }

        return running;
    }

    /// <summary>
    /// Forgets the Projects that were started once and are no longer running. After Windows is
    /// restarted, starting one Project must not bring back all of yesterday's.
    /// </summary>
    private async Task ForgetStoppedAsync(ProjectId starting, CancellationToken cancellationToken)
    {
        var running = await OthersRunningAsync(starting, cancellationToken).ConfigureAwait(false);

        foreach (var other in await _started.StartedAsync(cancellationToken).ConfigureAwait(false))
        {
            if (other != starting && running.All(entry => entry.Id != other))
            {
                await _started.SetStartedAsync(other, started: false, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Starts the commands of a Project whose servers run (CR-78). What fails is said, and the Project
    /// goes on: a page still answers when what works through its queue does not.
    /// </summary>
    private async Task<OperationResult> WithProcessesAsync(ProjectId projectId, OperationResult result, CancellationToken cancellationToken)
    {
        if (!result.IsSuccess)
        {
            return result;
        }

        var processes = await _processes.StartAsync(projectId, cancellationToken).ConfigureAwait(false);

        if (await _processes.HasMovedAsync(projectId, cancellationToken).ConfigureAwait(false))
        {
            // Starting what runs already only tells the web server about its sites again.
            await ProjectStarter.StartAsync(projectId, _resolver, _services, _dependencies, cancellationToken).ConfigureAwait(false);
        }

        return processes.Problems.Count == 0
            ? result
            : OperationResult.SuccessWithProblems([.. result.Problems, .. processes.Problems]);
    }

    /// <summary>
    /// Remembers that the user started this Project. One of its services may have failed, and it is
    /// still this Project's once the user has fixed it.
    /// </summary>
    private async Task<OperationResult> RememberStartedAsync(
        ProjectId projectId,
        OperationResult result,
        CancellationToken cancellationToken)
    {
        if (result.Status is OperationStatus.Failed or OperationStatus.Cancelled)
        {
            return result;
        }

        var remembered = await _started.SetStartedAsync(projectId, started: true, cancellationToken).ConfigureAwait(false);

        return remembered.IsSuccess ? result : OperationResult.Failure([.. result.Problems, .. remembered.Problems]);
    }

    /// <inheritdoc />
    public async Task<OperationResult<ProjectConfiguration>> GetConfigurationAsync(
        ProjectId projectId,
        CancellationToken cancellationToken = default)
    {
        // The Project is looked up first, so an identifier nothing answers to reports itself
        // rather than an empty configuration. The two are indistinguishable on the way back
        // — both are "no values" — and only one of them means the caller is holding a stale
        // identifier.
        var found = await _store.GetAsync(projectId, cancellationToken).ConfigureAwait(false);

        return found is { IsSuccess: true, Value: not null }
            ? await _configuration.ReadAsync(projectId, cancellationToken).ConfigureAwait(false)
            : OperationResult<ProjectConfiguration>.Failure(Carried(found.Problems));
    }

    /// <inheritdoc />
    public async Task<OperationResult<ProjectConfiguration>> ConfigureAsync(
        ConfigureProjectRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var found = await _store.GetAsync(request.ProjectId, cancellationToken).ConfigureAwait(false);

        if (found is not { IsSuccess: true, Value: not null })
        {
            // Refused before validation, so a configuration is never written for a Project
            // that is not registered. A file named after an unknown identifier would be
            // inherited by nothing and cleaned up by nothing.
            return OperationResult<ProjectConfiguration>.Failure(Carried(found.Problems));
        }

        var problems = ProjectConfigurationValidator.Validate(request.Values);

        if (problems.Count > 0)
        {
            // Nothing is written. `05` requires invalid configuration to be rejected and
            // `14` §11.5 rule 3 requires a set to be accepted whole or rejected whole — the
            // previous configuration is still exactly what it was, which is the state the
            // user can go back to.
            _log.LogInformation(
                "Configuration for project {Project} was rejected with {Count} problem(s)",
                request.ProjectId.Value,
                problems.Count);

            return OperationResult<ProjectConfiguration>.Failure([.. problems]);
        }

        // What runs with the Project is kept beside them, and is not theirs to clear.
        var before = await _configuration.ReadAsync(request.ProjectId, cancellationToken).ConfigureAwait(false);
        var configuration = (before.Value ?? new ProjectConfiguration { ProjectId = request.ProjectId, Values = request.Values }) with
        {
            Values = request.Values,
        };

        var written = await _configuration
            .WriteAsync(configuration, cancellationToken)
            .ConfigureAwait(false);

        // The written configuration is returned rather than a bare success, so the caller
        // holds what is now stored instead of what it asked to store. The two differ the
        // moment anything normalizes a value, and a screen showing the request rather than
        // the result is a screen that disagrees with the file.
        return written.IsSuccess
            ? OperationResult<ProjectConfiguration>.Success(configuration)
            : OperationResult<ProjectConfiguration>.Failure(Carried(written.Problems));
    }

    /// <inheritdoc />
    public async Task<ProjectRemovalReport> RemoveAsync(
        RemoveProjectRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var left = await _store.GetAssignedEnvironmentAsync(request.ProjectId, cancellationToken).ConfigureAwait(false);
        var report = await _remover.RemoveAsync(request, cancellationToken).ConfigureAwait(false);

        if (left.Value is { } environment)
        {
            await _assigning.WaitAsync(CancellationToken.None).ConfigureAwait(false);

            try
            {
                // Asked of the store and not of the report: one that was declined or failed is still there and uses it.
                await ForgetLeftAsync(environment).ConfigureAwait(false);
            }
            finally
            {
                _assigning.Release();
            }
        }

        return report;
    }

    /// <summary>
    /// Stops a Project that was started. One that was not has nothing of its own running, and what its
    /// Environment supplies may have been started by the user for something else.
    /// </summary>
    private async Task<OperationResult> StopStartedAsync(ProjectId projectId, CancellationToken cancellationToken) =>
        (await _started.StartedAsync(cancellationToken).ConfigureAwait(false)).Contains(projectId)
            ? await StopAsync(projectId, cancellationToken).ConfigureAwait(false)
            : OperationResult.Success();

    /// <inheritdoc />
    public Task<OperationResult<IReadOnlyList<PackageRequirement>>> RequirementsAsync(
        ProjectId projectId,
        CancellationToken cancellationToken = default) =>
        _store.GetRequirementsAsync(projectId, cancellationToken);

    /// <inheritdoc />
    public async Task<OperationResult<IReadOnlyList<PackageRequirement>>> SetRequirementsAsync(
        SetProjectRequirementsRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var found = await _store.GetAsync(request.ProjectId, cancellationToken).ConfigureAwait(false);

        if (found is not { IsSuccess: true, Value: not null })
        {
            // Refused before validation, so requirements are never written for a Project
            // that is not registered. Rows named after an unknown identifier would be
            // inherited by nothing and removed by nothing — the store's cascade only fires
            // for a registration that exists.
            return OperationResult<IReadOnlyList<PackageRequirement>>.Failure(Carried(found.Problems));
        }

        var problems = ProjectRequirementVerifier.Validate(request.Requires);

        if (problems.Count > 0)
        {
            // Nothing is written. The previous set is still exactly what it was, which is
            // the state the user can go back to — and the alternative, a half-written set,
            // would leave the Project verified against requirements nobody stated.
            _log.LogInformation(
                "Requirements for project {Project} were rejected with {Count} problem(s)",
                request.ProjectId.Value,
                problems.Count);

            return OperationResult<IReadOnlyList<PackageRequirement>>.Failure([.. problems]);
        }

        var written = await _store
            .SetRequirementsAsync(request.ProjectId, request.Requires, cancellationToken)
            .ConfigureAwait(false);

        return written.IsSuccess
            ? OperationResult<IReadOnlyList<PackageRequirement>>.Success(request.Requires)
            : OperationResult<IReadOnlyList<PackageRequirement>>.Failure(Carried(written.Problems));
    }

    /// <inheritdoc />
    public async Task<OperationResult<ProjectRequirementReport>> VerifyRequirementsAsync(
        ProjectId projectId,
        CancellationToken cancellationToken = default)
    {
        // The requirements are read through the store's own reported absence, so an
        // identifier nothing answers to is a failure rather than a report saying nothing is
        // missing. "This Project needs nothing" and "there is no such Project" are the same
        // empty list, and only one of them means the caller may start something.
        var requirements = await _store
            .GetRequirementsAsync(projectId, cancellationToken)
            .ConfigureAwait(false);

        if (requirements is not { IsSuccess: true, Value: not null })
        {
            return OperationResult<ProjectRequirementReport>.Failure(Carried(requirements.Problems));
        }

        var report = await ProjectRequirementVerifier
            .VerifyAsync(projectId, requirements.Value, _packages, cancellationToken)
            .ConfigureAwait(false);

        // Success even when requirements are unmet, and that is the distinction this return
        // type is drawing: the verification ran and produced an answer, which is what
        // succeeded. An unmet requirement is a fact about the machine, not a failure of the
        // check — reporting it as one would leave a caller unable to tell "the Project is
        // missing PHP" from "this Project could not be examined", and `14` §17.2 keeps
        // those apart everywhere else.
        _log.LogInformation(
            "Project {Project} requires {Checked} package(s); {Unmet} unmet",
            projectId.Value,
            report.Checked,
            report.Unmet.Count);

        return OperationResult<ProjectRequirementReport>.Success(report);
    }

    /// <inheritdoc />
    public Task<OperationResult<EnvironmentId?>> AssignedEnvironmentAsync(
        ProjectId projectId,
        CancellationToken cancellationToken = default) =>
        _store.GetAssignedEnvironmentAsync(projectId, cancellationToken);

    /// <inheritdoc />
    public async Task<OperationResult> AssignEnvironmentAsync(
        ProjectId projectId,
        EnvironmentId environmentId,
        CancellationToken cancellationToken = default)
    {
        await _assigning.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            var left = await _store.GetAssignedEnvironmentAsync(projectId, cancellationToken).ConfigureAwait(false);
            var assigned = await ProjectEnvironmentAssigner.AssignAsync(
                projectId,
                environmentId,
                _store,
                _environments,
                cancellationToken).ConfigureAwait(false);

            if (assigned.IsSuccess && left.Value is { } before && before != environmentId)
            {
                await ForgetLeftAsync(before).ConfigureAwait(false);
            }

            return assigned;
        }
        finally
        {
            _assigning.Release();
        }
    }

    /// <inheritdoc />
    public async Task<OperationResult> RemoveEnvironmentAsync(EnvironmentId environmentId, CancellationToken cancellationToken = default)
    {
        await _assigning.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            return await IsUsedAsync(environmentId, cancellationToken).ConfigureAwait(false)
                ? OperationResult.Failure(Problem.Error(ProblemCodes.EnvironmentInUse, component: Component, detail: environmentId.Value))
                : await _environments.RemoveAsync(environmentId, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _assigning.Release();
        }
    }

    /// <summary>
    /// Deletes an Environment this application made by itself, when the Project that left it was the last one.
    /// Every other choice of versions makes one, and nobody would ever clear them away.
    /// </summary>
    /// <remarks>Never a reason for what the user asked for to fail: at worst one stays that is not needed.</remarks>
    private async Task ForgetLeftAsync(EnvironmentId environmentId)
    {
        var environment = await _environments.GetAsync(environmentId, CancellationToken.None).ConfigureAwait(false);

        if (environment.Value is not { IsAutomatic: true } || await IsUsedAsync(environmentId, CancellationToken.None).ConfigureAwait(false))
        {
            return;
        }

        var removed = await _environments.RemoveAsync(environmentId, CancellationToken.None).ConfigureAwait(false);

        if (removed.IsSuccess)
        {
            _log.LogInformation("Environment {Environment} was deleted, because no project uses it any more", environmentId.Value);
        }
        else
        {
            _log.LogWarning("Environment {Environment} is not used any more and could not be deleted", environmentId.Value);
        }
    }

    /// <summary>Whether a Project uses it. Also when that could not be read: it is only asked before one is deleted.</summary>
    private async Task<bool> IsUsedAsync(EnvironmentId environmentId, CancellationToken cancellationToken)
    {
        foreach (var project in await _store.GetAllAsync(cancellationToken).ConfigureAwait(false))
        {
            var assigned = await _store.GetAssignedEnvironmentAsync(project.Id, cancellationToken).ConfigureAwait(false);

            if (!assigned.IsSuccess || assigned.Value == environmentId)
            {
                return true;
            }
        }

        return false;
    }

    /// <inheritdoc />
    public async Task<OperationResult> StartAsync(
        ProjectId projectId,
        CancellationToken cancellationToken = default)
    {
        if (await NotReadyAsync(projectId, cancellationToken).ConfigureAwait(false) is { } refusal)
        {
            return refusal;
        }

        using var job = await BeginAsync(ProjectJobKind.Start, projectId, cancellationToken).ConfigureAwait(false);
        cancellationToken = job.Token;

        // Preparing it may have begun since it was asked. Whichever of the two is seen first, one of them sees the other.
        if (IsMaking(projectId) && await NotReadyAsync(projectId, cancellationToken).ConfigureAwait(false) is { } late)
        {
            return late;
        }

        var unmet = await Unmet(projectId, cancellationToken).ConfigureAwait(false);

        if (unmet is not null)
        {
            return unmet;
        }

        await ForgetStoppedAsync(projectId, cancellationToken).ConfigureAwait(false);
        await _processes.PrepareAsync(projectId, cancellationToken).ConfigureAwait(false);

        var result = await ProjectStarter
            .StartAsync(projectId, _resolver, _services, _dependencies, cancellationToken)
            .ConfigureAwait(false);

        result = await RememberStartedAsync(projectId, result, cancellationToken).ConfigureAwait(false);
        result = await WithProcessesAsync(projectId, result, cancellationToken).ConfigureAwait(false);

        Log(projectId, "start", result);

        return result;
    }

    /// <inheritdoc />
    /// <remarks>
    /// <para>
    /// No requirement check. Stopping is how a user recovers from a Project whose Packages are
    /// half-removed, and refusing to stop it because something is missing would leave them with
    /// services running and no way through this application to stop them.
    /// </para>
    /// <para>
    /// What another running Project needs is left running, and reported (CR-48).
    /// </para>
    /// </remarks>
    public async Task<OperationResult> StopAsync(
        ProjectId projectId,
        CancellationToken cancellationToken = default)
    {
        using var job = await BeginAsync(ProjectJobKind.Stop, projectId, cancellationToken).ConfigureAwait(false);
        cancellationToken = job.Token;

        // Before what they work with, or a worker is cut off from its database in the middle of something.
        var ended = await _processes.StopAsync(projectId, cancellationToken).ConfigureAwait(false);

        if (!ended.IsSuccess)
        {
            return ended;
        }

        var others = await OthersRunningAsync(projectId, cancellationToken).ConfigureAwait(false);
        var needed = others
            .SelectMany(other => other.Services)
            .Select(service => (service.PackageId, service.Version))
            .ToHashSet();

        var result = await ProjectStarter
            .StopAsync(projectId, _resolver, _services, _dependencies, needed, cancellationToken)
            .ConfigureAwait(false);

        if (result.Status is not OperationStatus.Failed)
        {
            var forgotten = await _started.SetStartedAsync(projectId, started: false, cancellationToken).ConfigureAwait(false);

            result = !forgotten.IsSuccess ? OperationResult.Failure([.. result.Problems, .. forgotten.Problems])
                : result.IsSuccess ? await WithKeptAsync(projectId, result, others, cancellationToken).ConfigureAwait(false)
                : result;
        }

        Log(projectId, "stop", result);

        return result;
    }

    /// <inheritdoc />
    public async Task<OperationResult> RestartAsync(
        ProjectId projectId,
        CancellationToken cancellationToken = default)
    {
        if (await NotReadyAsync(projectId, cancellationToken).ConfigureAwait(false) is { } refusal)
        {
            return refusal;
        }

        using var job = await BeginAsync(ProjectJobKind.Restart, projectId, cancellationToken).ConfigureAwait(false);
        cancellationToken = job.Token;

        // Verified before the stop, not between the halves. A restart that stopped everything
        // and then refused to start it again would leave the Project worse off than the
        // request found it, over a fact that was already knowable.
        var unmet = await Unmet(projectId, cancellationToken).ConfigureAwait(false);

        if (unmet is not null)
        {
            return unmet;
        }

        var ended = await _processes.StopAsync(projectId, cancellationToken).ConfigureAwait(false);

        if (!ended.IsSuccess)
        {
            return ended;
        }

        await _processes.PrepareAsync(projectId, cancellationToken).ConfigureAwait(false);

        var result = await ProjectStarter
            .RestartAsync(projectId, _resolver, _services, _dependencies, cancellationToken)
            .ConfigureAwait(false);

        result = await RememberStartedAsync(projectId, result, cancellationToken).ConfigureAwait(false);
        result = await WithProcessesAsync(projectId, result, cancellationToken).ConfigureAwait(false);

        Log(projectId, "restart", result);

        return result;
    }

    /// <summary>Adds what was left running and for whom, or the stop would look incomplete (CR-48).</summary>
    private async Task<OperationResult> WithKeptAsync(
        ProjectId projectId,
        OperationResult result,
        IReadOnlyList<(ProjectId Id, IReadOnlyList<ServiceReport> Services)> others,
        CancellationToken cancellationToken)
    {
        if (others.Count == 0 ||
            (await _resolver.ResolveAsync(projectId, cancellationToken).ConfigureAwait(false)).Value is not { } own)
        {
            return result;
        }

        bool IsOwn(ServiceReport service) => own.Any(subject =>
            subject.Installation.PackageId == service.PackageId && subject.Installation.Version == service.Version);

        var sharing = others.Where(other => other.Services.Any(IsOwn)).ToArray();

        if (sharing.Length == 0)
        {
            return result;
        }

        var projects = await _store.GetAllAsync(cancellationToken).ConfigureAwait(false);
        var services = sharing
            .SelectMany(other => other.Services)
            .Where(IsOwn)
            .Select(service => $"{service.PackageId.Value} {service.Version}")
            .Distinct(StringComparer.Ordinal);

        return OperationResult.SuccessWithProblems(
        [
            .. result.Problems,
            Problem.Warning(
                ProblemCodes.ProjectServicesKept,
                component: string.Join(", ", projects.Where(project => sharing.Any(other => other.Id == project.Id)).Select(project => project.Name)),
                detail: string.Join(", ", services)),
        ]);
    }

    /// <summary>
    /// `04`'s "verify required Packages before starting the Project", as a refusal or nothing.
    /// </summary>
    /// <remarks>
    /// The same verification <see cref="VerifyRequirementsAsync"/> publishes, run through that
    /// operation rather than beside it — a second call into
    /// <see cref="ProjectRequirementVerifier"/> here would be a second answer to "can this
    /// Project run", and the two would eventually differ. The unmet requirements themselves are
    /// carried on the refusal, so a caller that starts without asking first still has what a
    /// screen needs to show.
    /// </remarks>
    private async Task<OperationResult?> Unmet(ProjectId projectId, CancellationToken cancellationToken)
    {
        var verified = await VerifyRequirementsAsync(projectId, cancellationToken).ConfigureAwait(false);

        if (verified is not { IsSuccess: true, Value: { } report })
        {
            return OperationResult.Failure(Carried(verified.Problems));
        }

        if (report.Unmet.Count == 0)
        {
            return null;
        }

        _log.LogWarning(
            "Project {Project} was not started: {Unmet} requirement(s) unmet",
            projectId.Value,
            report.Unmet.Count);

        return OperationResult.Failure(
        [
            Problem.Error(
                ProblemCodes.ProjectRequirementsUnmet,
                component: Component,
                detail: projectId.Value),
            .. report.Problems,
        ]);
    }

    /// <summary>
    /// Why there is nothing to start yet, or null (CR-88). A Project is on the list from the first second it is
    /// made, and its own programs would only complain about what is not there.
    /// </summary>
    private async Task<OperationResult?> NotReadyAsync(ProjectId projectId, CancellationToken cancellationToken)
    {
        var isMade = IsMaking(projectId);

        // Also when another program of DevServer asks, which cannot see what this one is doing.
        var written = isMade ? null : (await _configuration.ReadAsync(projectId, cancellationToken).ConfigureAwait(false)).Value;

        if (!isMade && written is not { IsUnfinished: true })
        {
            return null;
        }

        var refusal = OperationResult.Failure(Problem.Error(
            isMade ? ProblemCodes.ProjectBeingMade : written is { IsPreparing: true } ? ProblemCodes.ProjectNotPrepared : ProblemCodes.ProjectUnfinished,
            await NameOfAsync(projectId, cancellationToken).ConfigureAwait(false)));
        Log(projectId, "start", refusal);

        return refusal;
    }

    private bool IsMaking(ProjectId projectId) => _activity.Current.Any(job => job.IsMaking && job.Project == projectId);

    private async Task<IProjectJobHandle> BeginAsync(ProjectJobKind kind, ProjectId projectId, CancellationToken cancellationToken) =>
        _activity.Begin(kind, await NameOfAsync(projectId, cancellationToken).ConfigureAwait(false), projectId, cancellationToken);

    private async Task<string> NameOfAsync(ProjectId projectId, CancellationToken cancellationToken) =>
        (await _store.GetAsync(projectId, cancellationToken).ConfigureAwait(false)).Value?.Name ?? projectId.Value;

    /// <summary>What came of it, with what was reported: servers that started are no success for a program that did not.</summary>
    private void Log(ProjectId projectId, string what, OperationResult result)
    {
        if (result.Problems.Count == 0)
        {
            _log.LogInformation("Project {Project} {What}: {Outcome}", projectId.Value, what, result.Status);
        }
        else
        {
            _log.LogWarning(
                "Project {Project} {What}: {Outcome}, with {Problems}",
                projectId.Value, what, result.Status, string.Join(", ", result.Problems.Select(problem => problem.Code)));
        }
    }

    /// <summary>What the store reported, or a stand-in when it reported nothing.</summary>
    /// <remarks>
    /// A refusal carrying no problem would reach the caller as a failure with nothing in it
    /// to show the user or write to the log — the one outcome a reported condition exists to
    /// prevent.
    /// </remarks>
    private static Problem[] Carried(IReadOnlyList<Problem> reported) =>
        reported.Count > 0
            ? [.. reported]
            : [Problem.Error(ProblemCodes.ProjectUnavailable, component: Component)];
}
