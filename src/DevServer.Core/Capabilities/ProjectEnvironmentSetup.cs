using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.EnvironmentManager;
using DevServer.Core.Modules.ProjectManager;
using DevServer.Core.Modules.VersionManager;
using DevServer.Core.Results;

namespace DevServer.Core.Capabilities;

/// <summary>Chooses or creates the Environment of a Project (CR-57).</summary>
public sealed class ProjectEnvironmentSetup : IProjectEnvironmentSetup
{
    private readonly IProjectOperations _projects;
    private readonly IEnvironmentOperations _environments;
    private readonly IVersionManager _versions;
    private readonly IProjectTypeSource _types;
    private readonly IPackageIndexSource _packages;

    public ProjectEnvironmentSetup(
        IProjectOperations projects,
        IEnvironmentOperations environments,
        IVersionManager versions,
        IProjectTypeSource types,
        IPackageIndexSource packages)
    {
        _projects = projects;
        _environments = environments;
        _versions = versions;
        _types = types;
        _packages = packages;
    }

    /// <inheritdoc />
    public async Task<OperationResult<ProjectEnvironmentOutcome>> SetUpAsync(
        ProjectId projectId,
        CancellationToken cancellationToken = default)
    {
        var project = await _projects.GetAsync(projectId, cancellationToken).ConfigureAwait(false);
        var assigned = await _projects.AssignedEnvironmentAsync(projectId, cancellationToken).ConfigureAwait(false);

        if (project.Value is not { } known || !assigned.IsSuccess)
        {
            return Failed([.. project.Problems, .. assigned.Problems]);
        }

        if (assigned.Value is { } current)
        {
            var existing = await _environments.GetAsync(current, cancellationToken).ConfigureAwait(false);
            return Done(new ProjectEnvironmentOutcome { EnvironmentName = existing.Value?.Name });
        }

        var types = await _types.ReadAsync(cancellationToken).ConfigureAwait(false);

        // A kind the user typed, or one that runs nothing here. There is nothing to suggest.
        if (types.Value?.FirstOrDefault(type => type.Type == known.Type) is not { Needs.Count: > 0 } kind)
        {
            return types.IsSuccess ? Done(new ProjectEnvironmentOutcome()) : Failed(types.Problems);
        }

        var needed = new List<Pick>();
        var missing = new List<IReadOnlyList<PackageId>>();

        foreach (var group in kind.Needs)
        {
            if (await PickAsync(group, cancellationToken).ConfigureAwait(false) is { } pick)
            {
                needed.Add(pick);
            }
            else
            {
                missing.Add(group);
            }
        }

        var names = await NamesAsync(cancellationToken).ConfigureAwait(false);

        if (missing.Count > 0)
        {
            return Done(new ProjectEnvironmentOutcome
            {
                Missing = [.. missing.Select(group => (IReadOnlyList<string>)[.. group.Select(id => NameOf(id, names))])],
            });
        }

        foreach (var group in kind.Uses)
        {
            if (await PickAsync(group, cancellationToken).ConfigureAwait(false) is { } pick)
            {
                needed.Add(pick);
            }
        }

        var environment = await FittingAsync(needed, cancellationToken).ConfigureAwait(false);

        if (environment is null)
        {
            var created = await _environments
                .CreateAsync(
                    new CreateEnvironmentRequest
                    {
                        Name = string.Join(", ", needed.Select(pick => $"{NameOf(pick.Package, names)} {pick.Version}")),
                        Supplies = [.. needed.Select(pick => new SuppliedPackage { PackageId = pick.Package, Version = pick.Version })],
                    },
                    cancellationToken)
                .ConfigureAwait(false);

            if (created.Value is not { } fresh)
            {
                return Failed(created.Problems);
            }

            environment = fresh;
        }

        var result = await _projects.AssignEnvironmentAsync(projectId, environment.Id, cancellationToken).ConfigureAwait(false);

        return result.IsSuccess
            ? Done(new ProjectEnvironmentOutcome { EnvironmentName = environment.Name })
            : Failed(result.Problems);
    }

    /// <summary>
    /// An Environment that already covers every need, so that Projects share one instead of each
    /// getting its own. The web server and the database may be any the user put there. Where a
    /// need has only one answer, the version has to be the current one, or a new Project would
    /// start on a version the user has already moved on from.
    /// </summary>
    private async Task<DevelopmentEnvironment?> FittingAsync(List<Pick> needed, CancellationToken cancellationToken)
    {
        var fitting = new List<DevelopmentEnvironment>();

        foreach (var environment in await _environments.ListAsync(cancellationToken).ConfigureAwait(false))
        {
            var covers = true;

            foreach (var pick in needed)
            {
                covers &= pick.Alternatives.Count == 1
                    ? environment.Supplies.Any(supplied => Is(supplied, pick))
                    : await SuppliesOneAsync(environment, pick.Alternatives, cancellationToken).ConfigureAwait(false);
            }

            if (covers)
            {
                fitting.Add(environment);
            }
        }

        // The one closest to what would have been created, then the smallest: everything an
        // Environment supplies is started with the Project.
        return fitting
            .OrderByDescending(environment => needed.Count(pick => environment.Supplies.Any(supplied => Is(supplied, pick))))
            .ThenBy(environment => environment.Supplies.Count)
            .ThenBy(environment => environment.CreatedAt)
            .FirstOrDefault();
    }

    private async Task<bool> SuppliesOneAsync(
        DevelopmentEnvironment environment,
        IReadOnlyList<PackageId> alternatives,
        CancellationToken cancellationToken)
    {
        foreach (var supplied in environment.Supplies.Where(supplied => alternatives.Contains(supplied.PackageId)))
        {
            var installed = await _versions.InstalledAsync(supplied.PackageId, cancellationToken).ConfigureAwait(false);

            if (installed.Any(record => string.Equals(record.Version, supplied.Version, StringComparison.Ordinal)))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The first of these Packages that is installed, at its default version or its newest.</summary>
    private async Task<Pick?> PickAsync(IReadOnlyList<PackageId> alternatives, CancellationToken cancellationToken)
    {
        foreach (var package in alternatives)
        {
            var installed = await _versions.InstalledAsync(package, cancellationToken).ConfigureAwait(false);

            if (installed.Count == 0)
            {
                continue;
            }

            var preferred = await _versions.DefaultVersionAsync(package, cancellationToken).ConfigureAwait(false);
            var record = installed.FirstOrDefault(candidate => candidate.Version == preferred) ?? installed[0];

            return new Pick(package, record.Version, alternatives);
        }

        return null;
    }

    private async Task<Dictionary<PackageId, string>> NamesAsync(CancellationToken cancellationToken)
    {
        var listed = await _packages.ReadAsync(cancellationToken).ConfigureAwait(false);

        return (listed.Value ?? []).ToDictionary(package => package.PackageId, package => package.Name);
    }

    private static string NameOf(PackageId package, Dictionary<PackageId, string> names) =>
        names.GetValueOrDefault(package) ?? package.Value;

    private static bool Is(SuppliedPackage supplied, Pick pick) =>
        supplied.PackageId == pick.Package && string.Equals(supplied.Version, pick.Version, StringComparison.Ordinal);

    private static OperationResult<ProjectEnvironmentOutcome> Done(ProjectEnvironmentOutcome outcome) =>
        OperationResult<ProjectEnvironmentOutcome>.Success(outcome);

    private static OperationResult<ProjectEnvironmentOutcome> Failed(IReadOnlyList<Problem> problems) =>
        OperationResult<ProjectEnvironmentOutcome>.Failure([.. problems]);

    private sealed record Pick(PackageId Package, string Version, IReadOnlyList<PackageId> Alternatives);
}
