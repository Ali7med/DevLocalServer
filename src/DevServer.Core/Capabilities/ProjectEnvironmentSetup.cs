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
    private readonly IProjectInspector _files;

    public ProjectEnvironmentSetup(
        IProjectOperations projects,
        IEnvironmentOperations environments,
        IVersionManager versions,
        IProjectTypeSource types,
        IPackageIndexSource packages,
        IProjectInspector files)
    {
        _files = files;
        _projects = projects;
        _environments = environments;
        _versions = versions;
        _types = types;
        _packages = packages;
    }

    /// <inheritdoc />
    public Task<OperationResult<ProjectEnvironmentOutcome>> SetUpAsync(
        ProjectId projectId,
        CancellationToken cancellationToken = default) => ChooseAsync(projectId, chosen: null, again: false, cancellationToken);

    /// <inheritdoc />
    public Task<OperationResult<ProjectEnvironmentOutcome>> ChooseAgainAsync(
        ProjectId projectId,
        CancellationToken cancellationToken = default) => ChooseAsync(projectId, chosen: null, again: true, cancellationToken);

    /// <inheritdoc />
    public Task<OperationResult<ProjectEnvironmentOutcome>> SetUpAsync(
        ProjectId projectId,
        SuppliedPackage chosen,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(chosen);

        return ChooseAsync(projectId, chosen, again: false, cancellationToken);
    }

    private async Task<OperationResult<ProjectEnvironmentOutcome>> ChooseAsync(
        ProjectId projectId,
        SuppliedPackage? chosen,
        bool again,
        CancellationToken cancellationToken)
    {
        var project = await _projects.GetAsync(projectId, cancellationToken).ConfigureAwait(false);
        var assigned = await _projects.AssignedEnvironmentAsync(projectId, cancellationToken).ConfigureAwait(false);

        if (project.Value is not { } known || !assigned.IsSuccess)
        {
            return Failed([.. project.Problems, .. assigned.Problems]);
        }

        if (assigned.Value is { } current && !again)
        {
            var existing = await _environments.GetAsync(current, cancellationToken).ConfigureAwait(false);
            return Done(new ProjectEnvironmentOutcome { EnvironmentName = existing.Value?.Name });
        }

        var types = await _types.ReadAsync(cancellationToken).ConfigureAwait(false);

        // A kind the user typed, or one that runs nothing here. There is nothing to suggest.
        if (types.Value?.FirstOrDefault(type => type.Type == known.Type) is not { } kind || (kind.Needs.Count == 0 && kind.Uses.Count == 0))
        {
            return types.IsSuccess ? Done(new ProjectEnvironmentOutcome()) : Failed(types.Problems);
        }

        var needed = new List<Pick>();
        var missing = new List<IReadOnlyList<PackageId>>();

        foreach (var group in kind.Needs)
        {
            if (await PickAsync(group, chosen, known.Location, cancellationToken).ConfigureAwait(false) is { } pick)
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
            if (await PickAsync(group, chosen, known.Location, cancellationToken).ConfigureAwait(false) is { } pick)
            {
                needed.Add(pick);
            }
        }

        // Nothing of what it could use is installed, and it needs none of it.
        if (needed.Count == 0)
        {
            return Done(new ProjectEnvironmentOutcome());
        }

        var environment = await FittingAsync(needed, cancellationToken).ConfigureAwait(false);

        if (environment is null)
        {
            var created = await CreateAsync(
                [.. needed.Select(pick => new SuppliedPackage { PackageId = pick.Package, Version = pick.Version })],
                names,
                cancellationToken).ConfigureAwait(false);

            if (created.Value is not { } fresh)
            {
                return Failed(created.Problems);
            }

            environment = fresh;
        }

        return await AssignAsync(projectId, environment, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<ProjectRuntime>> RuntimesAsync(ProjectId projectId, CancellationToken cancellationToken = default)
    {
        var project = await _projects.GetAsync(projectId, cancellationToken).ConfigureAwait(false);

        if (project.Value is not { } known ||
            await EnvironmentOfAsync(projectId, cancellationToken).ConfigureAwait(false) is not { } environment)
        {
            return [];
        }

        var listed = await _packages.ReadAsync(cancellationToken).ConfigureAwait(false);
        var types = await _types.ReadAsync(cancellationToken).ConfigureAwait(false);
        var kind = types.Value?.FirstOrDefault(type => type.Type == known.Type);
        var runtimes = new List<ProjectRuntime>();

        // Its own first, in their order.
        foreach (var package in environment.Supplies.Select(supplied => supplied.PackageId)
            .Concat((kind?.Needs ?? []).Concat(kind?.Uses ?? []).SelectMany(group => group))
            .Distinct())
        {
            if ((listed.Value ?? []).FirstOrDefault(candidate => candidate.PackageId == package) is not { Type: PackageType.Runtime } described)
            {
                continue;
            }

            var installed = await _versions.InstalledAsync(package, cancellationToken).ConfigureAwait(false);
            var supplied = environment.Supplies.FirstOrDefault(candidate => candidate.PackageId == package);

            if (supplied is not null || installed.Count > 0)
            {
                runtimes.Add(new ProjectRuntime
                {
                    PackageId = package,
                    Name = described.Name,
                    Version = supplied?.Version,
                    Installed = [.. installed.Select(record => record.Version)],
                });
            }
        }

        return runtimes;
    }

    /// <inheritdoc />
    public async Task<OperationResult<ProjectEnvironmentOutcome>> UseRuntimeAsync(
        ProjectId projectId,
        PackageId packageId,
        string version,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(version);

        if (await EnvironmentOfAsync(projectId, cancellationToken).ConfigureAwait(false) is not { } current)
        {
            return Failed([Problem.Error(ProblemCodes.ProjectEnvironmentUnassigned, detail: projectId.Value)]);
        }

        var installed = await _versions.InstalledAsync(packageId, cancellationToken).ConfigureAwait(false);

        if (installed.All(record => record.Version != version))
        {
            return Failed([Problem.Error(ProblemCodes.RequestedVersionNotInstalled, packageId.Value, version)]);
        }

        var chosen = new SuppliedPackage { PackageId = packageId, Version = version };
        SuppliedPackage[] wanted = current.Supplies.Any(supplied => supplied.PackageId == packageId)
            ? [.. current.Supplies.Select(supplied => supplied.PackageId == packageId ? chosen : supplied)]
            : [.. current.Supplies, chosen];

        var environments = await _environments.ListAsync(cancellationToken).ConfigureAwait(false);
        var environment = environments
            .Where(candidate => candidate.Supplies.Count == wanted.Length && wanted.All(candidate.Supplies.Contains))
            .OrderBy(candidate => candidate.CreatedAt)
            .FirstOrDefault();

        if (environment is null)
        {
            var names = await NamesAsync(cancellationToken).ConfigureAwait(false);
            var created = await CreateAsync(wanted, names, cancellationToken).ConfigureAwait(false);

            if (created.Value is not { } fresh)
            {
                return Failed(created.Problems);
            }

            environment = fresh;
        }

        return await AssignAsync(projectId, environment, cancellationToken).ConfigureAwait(false);
    }

    private async Task<DevelopmentEnvironment?> EnvironmentOfAsync(ProjectId projectId, CancellationToken cancellationToken)
    {
        var assigned = await _projects.AssignedEnvironmentAsync(projectId, cancellationToken).ConfigureAwait(false);

        return assigned.Value is { } id
            ? (await _environments.GetAsync(id, cancellationToken).ConfigureAwait(false)).Value
            : null;
    }

    private Task<OperationResult<DevelopmentEnvironment>> CreateAsync(
        IReadOnlyList<SuppliedPackage> supplies,
        Dictionary<PackageId, string> names,
        CancellationToken cancellationToken) => _environments.CreateAsync(
            new CreateEnvironmentRequest
            {
                Name = string.Join(", ", supplies.Select(supplied => $"{NameOf(supplied.PackageId, names)} {supplied.Version}")),
                Supplies = supplies,
                IsAutomatic = true,
            },
            cancellationToken);

    private async Task<OperationResult<ProjectEnvironmentOutcome>> AssignAsync(
        ProjectId projectId,
        DevelopmentEnvironment environment,
        CancellationToken cancellationToken)
    {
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

            if (covers && await HasOnlyAskedForAsync(environment, needed, cancellationToken).ConfigureAwait(false))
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

    /// <summary>Whether it starts nothing that somebody else installed, unless that is what is wanted (CR-107).</summary>
    private async Task<bool> HasOnlyAskedForAsync(DevelopmentEnvironment environment, List<Pick> needed, CancellationToken cancellationToken)
    {
        foreach (var supplied in environment.Supplies.Where(supplied => !needed.Any(pick => Is(supplied, pick))))
        {
            if ((await _versions.InstalledAsync(supplied.PackageId, cancellationToken).ConfigureAwait(false)).Any(record => record.Outside is not null))
            {
                return false;
            }
        }

        return true;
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
    private async Task<Pick?> PickAsync(
        IReadOnlyList<PackageId> alternatives,
        SuppliedPackage? chosen,
        string location,
        CancellationToken cancellationToken)
    {
        // Alone among its alternatives, so that an Environment with another one does not fit.
        if (chosen is not null && alternatives.Contains(chosen.PackageId))
        {
            return new Pick(chosen.PackageId, chosen.Version, [chosen.PackageId]);
        }

        foreach (var package in alternatives)
        {
            var installed = await _versions.InstalledAsync(package, cancellationToken).ConfigureAwait(false);

            // One that somebody else installed is only ever used when it was chosen: a Project needs more for it, and it is
            // not this application's to start for whoever did not ask.
            if (installed.Count == 0 || installed[0].Outside is not null)
            {
                continue;
            }

            var preferred = await AskedForAsync(package, installed, location, cancellationToken).ConfigureAwait(false)
                ?? await _versions.DefaultVersionAsync(package, cancellationToken).ConfigureAwait(false);
            var record = installed.FirstOrDefault(candidate => candidate.Version == preferred) ?? installed[0];

            return new Pick(package, record.Version, alternatives);
        }

        return null;
    }

    /// <summary>
    /// The installed version the Project itself names, in a file such as <c>.nvmrc</c> (CR-77). "22" is any
    /// 22, and "22.11.0" is that one or another of its release line.
    /// </summary>
    private async Task<string?> AskedForAsync(
        PackageId package,
        IReadOnlyList<InstallationRecord> installed,
        string location,
        CancellationToken cancellationToken)
    {
        var listed = await _packages.ReadAsync(cancellationToken).ConfigureAwait(false);

        if (listed.Value?.FirstOrDefault(candidate => candidate.PackageId == package) is not { VersionFiles.Count: > 0 } described ||
            (await _files.ReadWordAsync(location, described.VersionFiles, cancellationToken).ConfigureAwait(false))?.TrimStart('v') is not { Length: > 0 } word)
        {
            return null;
        }

        var numbers = word.Split('.').Length;
        var line = Math.Min(numbers, described.ReleaseLine ?? numbers);

        return (installed.FirstOrDefault(record => PackageVersion.LineOf(record.Version, numbers) == word)
            ?? installed.FirstOrDefault(record => PackageVersion.LineOf(record.Version, line) == PackageVersion.LineOf(word, line)))?.Version;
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
