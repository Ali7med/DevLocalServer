using System.Text.RegularExpressions;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.EnvironmentManager;
using DevServer.Core.Modules.ProjectManager;
using DevServer.Core.Modules.VersionManager;
using DevServer.Core.Results;
using Microsoft.Extensions.Logging;

namespace DevServer.Core.Capabilities;

/// <summary>Takes the Projects along when a Package they run on is updated (CR-75).</summary>
public sealed class ProjectUpdates : IProjectUpdates
{
    private const string Component = "ProjectUpdates";

    /// <summary>The numbers that make a release line where the Package does not say.</summary>
    private const int UsualLine = 2;

    private readonly IProjectOperations _projects;
    private readonly IEnvironmentOperations _environments;
    private readonly IVersionManager _versions;
    private readonly IPackageIndexSource _packages;
    private readonly ISuppliedServiceControl _services;
    private readonly ILogger<ProjectUpdates> _log;
    private readonly IRunningWork _work;

    public ProjectUpdates(
        IProjectOperations projects,
        IEnvironmentOperations environments,
        IVersionManager versions,
        IPackageIndexSource packages,
        ISuppliedServiceControl services,
        ILogger<ProjectUpdates> log,
        IRunningWork? work = null)
    {
        _work = work ?? new RunningWork();
        _projects = projects;
        _environments = environments;
        _versions = versions;
        _packages = packages;
        _services = services;
        _log = log;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<string>> WouldMoveAsync(
        PackageId packageId,
        string from,
        string to,
        CancellationToken cancellationToken = default) =>
        await IsSameLineAsync(packageId, from, to, cancellationToken).ConfigureAwait(false)
            ? Names((await UsingAsync(packageId, from, cancellationToken).ConfigureAwait(false)).Projects)
            : [];

    /// <inheritdoc />
    public async Task<ProjectsMoved> MoveAsync(
        PackageId packageId,
        string from,
        string to,
        CancellationToken cancellationToken = default)
    {
        // Never stopped half way: the version they were on may be gone already.
        var known = (await _packages.ReadAsync(cancellationToken).ConfigureAwait(false)).Value?.FirstOrDefault(package => package.PackageId == packageId);
        using var work = _work.Begin(RunningWorkKind.MoveProjects, known?.Name ?? packageId.Value, canStop: false, cancellationToken);

        var (environments, projects) = await UsingAsync(packageId, from, cancellationToken).ConfigureAwait(false);
        var names = Names(projects);

        var installed = await _versions.InstalledAsync(packageId, cancellationToken).ConfigureAwait(false);

        if (installed.Any(record => record.Version == from) &&
            !await IsSameLineAsync(packageId, from, to, cancellationToken).ConfigureAwait(false))
        {
            return new ProjectsMoved { Staying = names };
        }

        if (environments.Count == 0)
        {
            return new ProjectsMoved { IsDefault = await FollowAsync(packageId, from, to).ConfigureAwait(false) };
        }

        // All or none. Both versions answer at the same address, so only one of them can run.
        foreach (var project in projects)
        {
            var required = await _projects.RequirementsAsync(project.Id, cancellationToken).ConfigureAwait(false);

            if ((required.Value ?? []).Any(requirement =>
                requirement.PackageId == packageId && !PackageVersion.Satisfies(to, requirement.Minimum, requirement.Maximum)))
            {
                return Stay([Problem.Error(ProblemCodes.ProjectEnvironmentIncompatible, component: Component, detail: project.Name)]);
            }
        }

        var isRunning = await _services.IsRunningAsync(packageId, from, cancellationToken).ConfigureAwait(false) is { IsSuccess: true, Value: true };

        if (isRunning && await _services.StopAsync(packageId, from, cancellationToken).ConfigureAwait(false) is { IsSuccess: false } stopped)
        {
            return Stay(stopped.Problems);
        }

        // From here to the end: half of it would leave the Projects without a server.
        var problems = await SwitchAsync().ConfigureAwait(false);

        if (problems.Count == 0)
        {
            return new ProjectsMoved { Moved = names, IsDefault = await FollowAsync(packageId, from, to).ConfigureAwait(false) };
        }

        _log.LogWarning("The projects stay on {Package} {Version}: {Codes}",
            packageId.Value, from, string.Join(", ", problems.Select(problem => problem.Code)));

        foreach (var environment in environments)
        {
            problems = [.. problems, .. (await _environments.ChangeAsync(environment, CancellationToken.None).ConfigureAwait(false)).Problems];
        }

        if (isRunning)
        {
            problems = [.. problems, .. (await _services.StartAsync(packageId, from, CancellationToken.None).ConfigureAwait(false)).Problems];
        }

        return Stay(problems);

        ProjectsMoved Stay(IReadOnlyList<Problem> reasons) => new() { Staying = names, Problems = reasons };

        async Task<IReadOnlyList<Problem>> SwitchAsync()
        {
            foreach (var environment in environments)
            {
                var changed = await _environments.ChangeAsync(Moved(environment, packageId, from, to), CancellationToken.None).ConfigureAwait(false);

                if (!changed.IsSuccess)
                {
                    return changed.Problems;
                }
            }

            if (!isRunning)
            {
                return [];
            }

            // After the Environments, because a web server is given the sites of those that name it.
            var started = await _services.StartAsync(packageId, to, CancellationToken.None).ConfigureAwait(false);

            if (started.IsSuccess)
            {
                return [];
            }

            await _services.StopAsync(packageId, to, CancellationToken.None).ConfigureAwait(false);

            return started.Problems;
        }
    }

    /// <summary>
    /// What a terminal finds goes along too. New Projects are given the default version, so they would
    /// otherwise begin on the one just left.
    /// </summary>
    private async Task<bool> FollowAsync(PackageId packageId, string from, string to)
    {
        if (await _versions.DefaultVersionAsync(packageId, CancellationToken.None).ConfigureAwait(false) != from)
        {
            return false;
        }

        var made = await _versions.MakeDefaultAsync(packageId, to, CancellationToken.None).ConfigureAwait(false);

        if (!made.IsSuccess)
        {
            _log.LogWarning("{Package} {Version} could not be made the default: {Codes}",
                packageId.Value, to, string.Join(", ", made.Problems.Select(problem => problem.Code)));
        }

        return made.IsSuccess;
    }

    /// <summary>The Environments with this version that Projects use, and those Projects.</summary>
    private async Task<(IReadOnlyList<DevelopmentEnvironment> Environments, IReadOnlyList<Project> Projects)> UsingAsync(
        PackageId packageId,
        string version,
        CancellationToken cancellationToken)
    {
        var supplying = (await _environments.ListAsync(cancellationToken).ConfigureAwait(false))
            .Where(environment => environment.Supplies.Any(supplied => supplied.PackageId == packageId && supplied.Version == version))
            .ToDictionary(environment => environment.Id);
        var used = new HashSet<EnvironmentId>();
        var projects = new List<Project>();

        foreach (var project in supplying.Count == 0 ? [] : await _projects.ListAsync(cancellationToken).ConfigureAwait(false))
        {
            var assigned = await _projects.AssignedEnvironmentAsync(project.Id, cancellationToken).ConfigureAwait(false);

            if (assigned.Value is { } id && supplying.ContainsKey(id))
            {
                used.Add(id);
                projects.Add(project);
            }
        }

        return ([.. supplying.Values.Where(environment => used.Contains(environment.Id))], projects);
    }

    private async Task<bool> IsSameLineAsync(PackageId packageId, string from, string to, CancellationToken cancellationToken)
    {
        var listed = await _packages.ReadAsync(cancellationToken).ConfigureAwait(false);
        var numbers = listed.Value?.FirstOrDefault(package => package.PackageId == packageId)?.ReleaseLine ?? UsualLine;

        return PackageVersion.LineOf(from, numbers) == PackageVersion.LineOf(to, numbers);
    }

    /// <summary>
    /// The same Environment with the new version. Its name usually says the versions, so it is changed
    /// there too, unless something else in it has the same one.
    /// </summary>
    private static DevelopmentEnvironment Moved(DevelopmentEnvironment environment, PackageId packageId, string from, string to) => environment with
    {
        Name = environment.Supplies.Count(supplied => supplied.Version == from) == 1
            ? Regex.Replace(environment.Name, $@"(?<![\d.]){Regex.Escape(from)}(?!\.?\d)", to)
            : environment.Name,
        Supplies = [.. environment.Supplies.Select(supplied => supplied.PackageId == packageId ? supplied with { Version = to } : supplied)],
    };

    private static IReadOnlyList<string> Names(IReadOnlyList<Project> projects) =>
        [.. projects.Select(project => project.Name).Order(StringComparer.CurrentCultureIgnoreCase)];
}
