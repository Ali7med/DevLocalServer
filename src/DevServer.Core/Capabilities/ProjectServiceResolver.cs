using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.EnvironmentManager;
using DevServer.Core.Modules.ServiceManager;
using DevServer.Core.Modules.VersionManager;
using DevServer.Core.Results;
using Microsoft.Extensions.Logging;

namespace DevServer.Core.Capabilities;

/// <summary>
/// The one type that realizes <see cref="IProjectServiceResolver"/> — CR-43's answer, built.
/// </summary>
/// <remarks>
/// <para>
/// <b>It belongs to no module, and that is the point.</b> `14` §8.2 Category A: an outward
/// capability contract, declared in <c>DevServer.Core.Abstractions</c> and realized outside
/// every module namespace, so the conformance suite sees no edge and
/// <c>ModuleEdgeTests.PermittedEdges["ProjectManager"]</c> keeps its three entries. What it
/// composes — the Version Manager, the package configuration store, the Environment Manager
/// and the declared dependencies — is exactly the set the Project Manager would otherwise have
/// had to be granted, and granting it would have made the module `02` scoped to the fewest
/// connections in the graph into one of the widest.
/// </para>
/// <para>
/// <b>It reads no declaration.</b> Rule 3 leaves that to L2, so what one Package requires
/// arrives through <see cref="IDeclaredDependencySource"/> — the same projection T-210 built
/// for the pre-approval dependency check, rather than a second reader of the same fields.
/// </para>
/// <para>
/// <b>It changes nothing.</b> Every contract it holds is asked a question; none of them is
/// asked to act. A resolver that could also start something would eventually be asked to, and
/// the record of <em>who</em> asked — the fact CR-4 needs — would then be made here, where
/// nothing knows.
/// </para>
/// </remarks>
public sealed class ProjectServiceResolver : IProjectServiceResolver
{
    /// <summary>Names this capability in a <see cref="Problem"/>, per `07`.</summary>
    private const string Component = "ProjectServiceResolver";

    private readonly IProjectStore _projects;
    private readonly IEnvironmentOperations _environments;
    private readonly IVersionManager _versions;
    private readonly IPackageConfigurationStore _configuration;
    private readonly IDeclaredDependencySource _dependencies;
    private readonly ILogger<ProjectServiceResolver> _log;

    public ProjectServiceResolver(
        IProjectStore projects,
        IEnvironmentOperations environments,
        IVersionManager versions,
        IPackageConfigurationStore configuration,
        IDeclaredDependencySource dependencies,
        ILogger<ProjectServiceResolver> log)
    {
        _projects = projects;
        _environments = environments;
        _versions = versions;
        _configuration = configuration;
        _dependencies = dependencies;
        _log = log;
    }

    /// <inheritdoc />
    public async Task<OperationResult<IReadOnlyList<ServiceSubject>>> ResolveAsync(
        ProjectId projectId,
        CancellationToken cancellationToken = default)
    {
        var assigned = await _projects
            .GetAssignedEnvironmentAsync(projectId, cancellationToken)
            .ConfigureAwait(false);

        if (!assigned.IsSuccess)
        {
            // The store's own problems, unaltered. It is the store that knows whether the
            // Project is absent or unreadable, and those lead somewhere different.
            return OperationResult<IReadOnlyList<ServiceSubject>>.Failure([.. assigned.Problems]);
        }

        if (assigned.Value is not { } environmentId)
        {
            return OperationResult<IReadOnlyList<ServiceSubject>>.Failure(Problem.Error(
                ProblemCodes.ProjectEnvironmentUnassigned,
                component: Component,
                detail: projectId.Value));
        }

        var found = await _environments.GetAsync(environmentId, cancellationToken).ConfigureAwait(false);

        if (found is not { IsSuccess: true, Value: { } environment })
        {
            // A Project pointing at an Environment that is gone. Reported rather than treated
            // as unassigned: the two have different repairs — one is "choose an Environment",
            // the other is "the one you chose no longer exists".
            return OperationResult<IReadOnlyList<ServiceSubject>>.Failure([.. found.Problems]);
        }

        return await ResolveSuppliesAsync(environment, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Every supplied Package as a subject, in start order.</summary>
    private async Task<OperationResult<IReadOnlyList<ServiceSubject>>> ResolveSuppliesAsync(
        DevelopmentEnvironment environment,
        CancellationToken cancellationToken)
    {
        // CR-46(a), and the reason it is applied here rather than left to the caller: the
        // Project Manager starting its services and the Environment Manager activating the
        // same Environment must use one order, and a caller that sorted for itself would be
        // the second definition of it.
        var ordered = StartOrder.Of(
            [.. environment.Supplies.Select(supplied => supplied.PackageId)],
            Requires);

        var subjects = new List<ServiceSubject>(ordered.Count);
        var reported = new List<Problem>();

        foreach (var packageId in ordered)
        {
            var supplied = environment.Supplies.First(candidate => candidate.PackageId == packageId);

            var resolved = await ServiceSubjectFactory
                .ResolveAsync(packageId, supplied.Version, _versions, _configuration, Component, cancellationToken)
                .ConfigureAwait(false);

            if (resolved is not { IsSuccess: true, Value: { } subject })
            {
                // The whole resolution fails, rather than the rest being returned. Starting
                // what could be resolved would half-start the Project and report success —
                // and "what is missing" is a question VerifyRequirementsAsync answers before
                // anything is started, not one to be discovered during.
                _log.LogWarning(
                    "Project services cannot be resolved: {Package} {Version} is not installed",
                    packageId.Value,
                    supplied.Version);

                return OperationResult<IReadOnlyList<ServiceSubject>>.Failure([.. resolved.Problems]);
            }

            reported.AddRange(resolved.Problems);
            subjects.Add(subject);
        }

        return reported.Count > 0
            ? OperationResult<IReadOnlyList<ServiceSubject>>.SuccessWithProblems(subjects, [.. reported])
            : OperationResult<IReadOnlyList<ServiceSubject>>.Success(subjects);
    }

    /// <summary>What one Package declares it requires, for the ordering.</summary>
    /// <remarks>
    /// Read through <see cref="DeclaredRequirements"/>, which is also what the Environment
    /// Manager's activation orders by — one reading of the declaration, so a Project's services
    /// and the Environment that supplies them cannot be put in two different orders.
    /// </remarks>
    private IReadOnlyList<PackageId> Requires(PackageId packageId) =>
        DeclaredRequirements.Of(_dependencies, packageId);
}
