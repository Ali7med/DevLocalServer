using System.Collections.Concurrent;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.EnvironmentManager;
using DevServer.Core.Modules.ProjectManager;
using DevServer.Core.Modules.VersionManager;
using DevServer.Core.Results;

namespace DevServer.Core.Capabilities;

/// <inheritdoc />
public sealed class ProjectPreparation : IProjectPreparation
{
    private readonly IProjectOperations _projects;
    private readonly IEnvironmentOperations _environments;
    private readonly IProjectEnvironmentSetup _setup;
    private readonly IVersionManager _versions;
    private readonly IPackageIndexSource _catalog;
    private readonly IPackageInstaller _installer;
    private readonly IProjectTypeSource _types;
    private readonly IProjectTools _tools;
    private readonly IProjectBuilder _builder;
    private readonly IProjectFolder _folder;
    private readonly IProjectBlueprintFile _blueprint;
    private readonly IProjectConfigurationStore _configuration;
    private readonly IDatabases _databases;
    private readonly IPortProbe _probe;
    private readonly IProjectActivity _activity;
    private readonly IRunningWork _work;
    private readonly ProjectRestoring _restoring;

    /// <summary>
    /// What each server answered, also that it did not. A program is started to ask it, and a page looks at several
    /// projects at once and again every few seconds.
    /// </summary>
    private readonly ConcurrentDictionary<string, Lazy<Task<IReadOnlyList<string>?>>> _answers = new(StringComparer.Ordinal);

    /// <summary>The work that went on when it was looked at last.</summary>
    private HashSet<string> _going = [];

    public ProjectPreparation(
        IProjectOperations projects,
        IEnvironmentOperations environments,
        IProjectEnvironmentSetup setup,
        IVersionManager versions,
        IPackageIndexSource catalog,
        IPackageInstaller installer,
        IProjectTypeSource types,
        IProjectTools tools,
        IProjectBuilder builder,
        IProjectFolder folder,
        IProjectBlueprintFile blueprint,
        IProjectSettings settings,
        IProjectConfigurationStore configuration,
        IDatabases databases,
        ISuppliedServiceControl services,
        IPortProbe probe,
        IProjectActivity activity,
        IRunningWork work)
    {
        _probe = probe;
        _projects = projects;
        _environments = environments;
        _setup = setup;
        _versions = versions;
        _catalog = catalog;
        _installer = installer;
        _types = types;
        _tools = tools;
        _builder = builder;
        _folder = folder;
        _blueprint = blueprint;
        _configuration = configuration;
        _databases = databases;
        _activity = activity;
        _work = work;
        _restoring = new ProjectRestoring(tools, builder, settings, databases, services, configuration, folder);

        // Restoring a backup, making a project and bringing some over from another tool all make databases.
        _work.Changed += (_, _) =>
        {
            var now = _work.Current.Select(item => item.Id).ToHashSet(StringComparer.Ordinal);

            if (!Interlocked.Exchange(ref _going, now).IsSubsetOf(now))
            {
                Forget();
            }
        };
    }

    /// <inheritdoc />
    public void Forget() => _answers.Clear();

    /// <inheritdoc />
    public async Task<ProjectReadiness> LookAsync(ProjectId projectId, CancellationToken cancellationToken = default) =>
        (await _projects.GetAsync(projectId, cancellationToken).ConfigureAwait(false)).Value is { } project &&
        await KindOfAsync(project, cancellationToken).ConfigureAwait(false) is { } kind
            ? (await LookAsync(project, kind, cancellationToken).ConfigureAwait(false)).Said
            : new ProjectReadiness { IsKnown = false };

    /// <inheritdoc />
    public async Task<IReadOnlyList<WantedPackage>> PackagesAsync(ProjectId projectId, CancellationToken cancellationToken = default) =>
        (await _projects.GetAsync(projectId, cancellationToken).ConfigureAwait(false)).Value is { } project &&
        await KindOfAsync(project, cancellationToken).ConfigureAwait(false) is { } kind
            ? (await LookAsync(project, kind, cancellationToken).ConfigureAwait(false)).Packages
            : [];

    /// <inheritdoc />
    public Task<OperationResult<BlueprintOutcome>> PrepareAsync(
        ProjectId projectId,
        IProgress<BlueprintProgress>? progress = null,
        CancellationToken cancellationToken = default) =>
        DoAsync(projectId, progress, PrepareAsync, cancellationToken);

    /// <inheritdoc />
    public async Task<OperationResult> MakeTablesAsync(
        ProjectId projectId,
        IProgress<BlueprintProgress>? progress = null,
        CancellationToken cancellationToken = default) =>
        await DoAsync(projectId, progress, async (project, kind, telling, token) =>
        {
            var made = await _restoring.MakeTablesAsync(project, kind, telling, token).ConfigureAwait(false);

            return made.IsSuccess ? OperationResult<BlueprintOutcome>.Success(new BlueprintOutcome { EnvironmentName = string.Empty }) : Ended(made);
        }, cancellationToken).ConfigureAwait(false);

    /// <summary>Does work in the Project's folder, so that everybody sees it and nobody does something else there meanwhile.</summary>
    private async Task<OperationResult<BlueprintOutcome>> DoAsync(
        ProjectId projectId,
        IProgress<BlueprintProgress>? progress,
        Func<Project, ProjectTypeMarks, ProjectBlueprints.Telling, CancellationToken, Task<OperationResult<BlueprintOutcome>>> work,
        CancellationToken cancellationToken)
    {
        var found = await _projects.GetAsync(projectId, cancellationToken).ConfigureAwait(false);

        if (found.Value is not { } project)
        {
            return Failed(found.Problems);
        }

        if (await KindOfAsync(project, cancellationToken).ConfigureAwait(false) is not { } kind)
        {
            return Failed([Problem.Error(ProblemCodes.ProjectTypeUnsupported, detail: project.Type.Value)]);
        }

        using var running = _work.Begin(RunningWorkKind.PrepareProject, project.Name, cancellationToken: cancellationToken);
        using var job = _activity.Begin(ProjectJobKind.SetUp, project.Name, projectId, running.Token);

        if (await _restoring.RefusalAsync(_activity, project, job, cancellationToken).ConfigureAwait(false) is { } refusal)
        {
            return Failed([refusal]);
        }

        // What was seen while the page was open may have changed since, and this one acts on it.
        Forget();

        // Said first and written down then: whoever reads the list in between must not find one that was cut short.
        var marked = await _restoring.MarkAsync(projectId, isPreparing: true).ConfigureAwait(false);

        if (!marked.IsSuccess)
        {
            return Failed(marked.Problems);
        }

        try
        {
            return await work(project, kind, new ProjectBlueprints.Telling(job, progress), job.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return OperationResult<BlueprintOutcome>.Cancelled();
        }
        finally
        {
            // Also after it was stopped or failed. What is missing then can be seen, and the user may bring it.
            Forget();
            await _restoring.EndAsync(_projects, projectId).ConfigureAwait(false);
        }
    }

    private async Task<OperationResult<BlueprintOutcome>> PrepareAsync(
        Project project,
        ProjectTypeMarks kind,
        ProjectBlueprints.Telling progress,
        CancellationToken cancellationToken)
    {
        var looked = await LookAsync(project, kind, cancellationToken).ConfigureAwait(false);
        var installed = await _installer
            .InstallAsync(looked.Packages, new ProjectBlueprints.Installing(progress), cancellationToken)
            .ConfigureAwait(false);

        if (installed.Value is not { } fresh)
        {
            return Ended(installed);
        }

        var environment = await EnvironmentAsync(project, kind, looked, cancellationToken).ConfigureAwait(false);

        if (environment.Value is not { } chosen)
        {
            return Ended(environment);
        }

        var made = await _restoring
            .RunAsync(project, kind, await PlanAsync(project, kind, looked, chosen, cancellationToken).ConfigureAwait(false), progress, cancellationToken)
            .ConfigureAwait(false);

        if (!made.IsSuccess)
        {
            return Ended(made);
        }

        var names = await NamesAsync(cancellationToken).ConfigureAwait(false);

        return OperationResult<BlueprintOutcome>.Success(new BlueprintOutcome
        {
            EnvironmentName = chosen.Name,
            Installed = [.. fresh.Select(record => $"{names.GetValueOrDefault(record.PackageId) ?? record.PackageId.Value} {record.Version}")],
            DatabaseMade = made.Value is { Length: > 0 } database ? database : null,
        });
    }

    /// <summary>What is wanted of the settings and the database, now that what it runs on is known.</summary>
    private async Task<RestorePlan> PlanAsync(
        Project project, ProjectTypeMarks kind, Looked looked, DevelopmentEnvironment environment, CancellationToken cancellationToken)
    {
        var plan = new RestorePlan { Supplies = environment.Supplies, LeavesSettings = true };

        if (kind.Settings is not { } file)
        {
            return plan;
        }

        if (!looked.HasSettings)
        {
            var described = (await _blueprint.ReadAsync(project.Location, cancellationToken).ConfigureAwait(false)).Value?.Database;

            return plan with
            {
                // The kind of server its example speaks of before any other.
                Supplies = [.. environment.Supplies.OrderBy(supplied => looked.Wanted?.Packages.Contains(supplied.PackageId) == true ? 0 : 1)],
                CanWriteSettings = looked.CanMakeSettings,
                WantsDatabase = looked.CanMakeSettings,
                Database = described is { Length: > 0 } && DatabaseName.IsUsable(described) ? described : null,
            };
        }

        // Asked again: its server may have come only now.
        var said = await _restoring.SaidAsync(project.Location, file, cancellationToken).ConfigureAwait(false);

        return ProjectDatabasePlace.On(file, said, await ServersAsync(environment, cancellationToken).ConfigureAwait(false)) is { } own
            ? plan with
            {
                Supplies = [new SuppliedPackage { PackageId = own.Package, Version = own.Version }],
                WantsDatabase = true,
                Database = own.Name,
            }
            : plan;
    }

    /// <summary>The Environment it has, or gets now, with everything that was missing in it.</summary>
    private async Task<OperationResult<DevelopmentEnvironment>> EnvironmentAsync(
        Project project, ProjectTypeMarks kind, Looked looked, CancellationToken cancellationToken)
    {
        var given = await _setup.SetUpAsync(project.Id, cancellationToken).ConfigureAwait(false);

        if (given.Value is not { } outcome)
        {
            return given.IsCancelled
                ? OperationResult<DevelopmentEnvironment>.Cancelled()
                : OperationResult<DevelopmentEnvironment>.Failure([.. given.Problems]);
        }

        if (outcome.Missing.Count > 0)
        {
            return OperationResult<DevelopmentEnvironment>.Failure(Problem.Error(
                ProblemCodes.ProjectRequirementsUnmet, project.Name, string.Join(", ", outcome.Missing.Select(group => group[0]))));
        }

        var environment = await EnvironmentOfAsync(project.Id, cancellationToken).ConfigureAwait(false);

        // Versions it names and that are gone, and a database server it never had.
        foreach (var package in looked.Packages)
        {
            if (environment is null)
            {
                break;
            }

            var isItsOwn = environment.Supplies.Any(supplied => supplied.PackageId == package.PackageId && supplied.Version == package.Version);
            var isItsServer = looked.Wanted?.Packages.Contains(package.PackageId) == true &&
                !environment.Supplies.Any(supplied => looked.Wanted.Packages.Contains(supplied.PackageId));

            if ((isItsOwn || isItsServer) &&
                await UsedAsync(package, cancellationToken).ConfigureAwait(false) is { } version &&
                !environment.Supplies.Any(supplied => supplied.PackageId == package.PackageId && supplied.Version == version))
            {
                var moved = await _setup.UseRuntimeAsync(project.Id, package.PackageId, version, cancellationToken).ConfigureAwait(false);

                if (!moved.IsSuccess)
                {
                    return moved.IsCancelled
                        ? OperationResult<DevelopmentEnvironment>.Cancelled()
                        : OperationResult<DevelopmentEnvironment>.Failure([.. moved.Problems]);
                }

                environment = await EnvironmentOfAsync(project.Id, cancellationToken).ConfigureAwait(false);
            }
        }

        return environment is not null
            ? OperationResult<DevelopmentEnvironment>.Success(environment)
            : OperationResult<DevelopmentEnvironment>.Failure(Problem.Error(ProblemCodes.ProjectEnvironmentUnassigned, project.Name));
    }

    /// <summary>The version asked for, or the newest there is of its line.</summary>
    private async Task<string?> UsedAsync(WantedPackage wanted, CancellationToken cancellationToken)
    {
        var installed = await _versions.InstalledAsync(wanted.PackageId, cancellationToken).ConfigureAwait(false);

        return (installed.FirstOrDefault(record => record.Version == wanted.Version)
            ?? installed.FirstOrDefault(record => wanted.Version is null || ProjectBlueprints.IsSameLine(record.Version, wanted.Version)))?.Version;
    }

    // ----- looking ------------------------------------------------------------------------

    private async Task<Looked> LookAsync(Project project, ProjectTypeMarks kind, CancellationToken cancellationToken)
    {
        var names = await NamesAsync(cancellationToken).ConfigureAwait(false);
        var configuration = (await _configuration.ReadAsync(project.Id, cancellationToken).ConfigureAwait(false)).Value;
        IReadOnlyList<string> notMissed = configuration?.NotMissed ?? [];
        var packages = new List<WantedPackage>();
        var needs = new List<ProjectNeed>();
        var unseen = new List<ProjectNeed>();

        if (configuration is { IsUnfinished: true, IsPreparing: true })
        {
            needs.Add(new ProjectNeed(ProjectNeedKind.Interrupted, project.Name));
        }

        var environment = await EnvironmentOfAsync(project.Id, cancellationToken).ConfigureAwait(false);

        if (environment is not null)
        {
            foreach (var supplied in environment.Supplies)
            {
                if ((await _versions.InstalledAsync(supplied.PackageId, cancellationToken).ConfigureAwait(false)).All(record => record.Version != supplied.Version))
                {
                    Want(supplied.PackageId, supplied.Version);
                }
            }
        }
        else
        {
            foreach (var group in kind.Needs)
            {
                if (await InstalledOfAsync(group, cancellationToken).ConfigureAwait(false) is null)
                {
                    Want(group[0], version: null);
                }
            }
        }

        foreach (var package in await _restoring.MissingProgramsAsync(project.Id, kind, notMissed, cancellationToken).ConfigureAwait(false))
        {
            Want(package, version: null);
        }

        await LookForFoldersAsync().ConfigureAwait(false);

        var looked = new Looked(new ProjectReadiness { IsKnown = kind.SaysWhatItNeeds }, packages, HasSettings: true, CanMakeSettings: false, Wanted: null);

        if (kind.Settings is { } file)
        {
            looked = await LookAtSettingsAsync(file).ConfigureAwait(false);
        }

        return looked with { Said = looked.Said with { Needs = needs, Unseen = unseen } };

        void Want(PackageId package, string? version)
        {
            if (packages.All(wanted => wanted.PackageId != package))
            {
                packages.Add(new WantedPackage(package, version) { OrSameLine = true });
                needs.Add(new ProjectNeed(ProjectNeedKind.Package, $"{names.GetValueOrDefault(package) ?? package.Value} {version}".TrimEnd()));
            }
        }

        // One that is installed already is only given to the Project. Without an Environment it gets one with it.
        async Task WantServerAsync(IReadOnlyList<PackageId> group)
        {
            if (packages.Any(wanted => group.Contains(wanted.PackageId)))
            {
                return;
            }

            if (await InstalledOfAsync(group, cancellationToken).ConfigureAwait(false) is { } installed)
            {
                packages.Add(new WantedPackage(installed));
            }
            else
            {
                Want(group[0], version: null);
            }
        }

        async Task LookForFoldersAsync()
        {
            var tools = (await _tools.ForAsync(project.Id, cancellationToken).ConfigureAwait(false)).Value ??
                new ProjectToolset { Location = project.Location, Tools = [] };

            foreach (var piece in await _restoring.PiecesAsync(tools, [.. kind.Restore?.Files ?? [], .. kind.Restore?.Finish ?? []], cancellationToken).ConfigureAwait(false))
            {
                if (piece is not { IsDone: false, Work.Folder: { } folder } || notMissed.Contains(folder) ||
                    ProjectRestoring.IsStoodInFor(piece.Work, kind, configuration))
                {
                    continue;
                }

                // The user may run that command by hand, which nobody here sees. So it is not said to be missing, and
                // the Project is not said to be complete either.
                if (piece.Work.Instead is not null)
                {
                    unseen.Add(new ProjectNeed(ProjectNeedKind.Unbuilt, folder, piece.CanBeDone));
                    continue;
                }

                if (!piece.CanBeDone && piece.Work is { Run: { } program, Hint: { } hint } &&
                    needs.All(need => need.Kind != ProjectNeedKind.Program || need.Name != program))
                {
                    needs.Add(new ProjectNeed(ProjectNeedKind.Program, program, CanBeBrought: false, hint));
                }

                needs.Add(new ProjectNeed(ProjectNeedKind.Folder, folder, piece.CanBeDone, piece.Work.IsOnlySaid ? string.Empty : null));
            }
        }

        async Task<Looked> LookAtSettingsAsync(ProjectSettingsFile settings)
        {
            var servers = environment is null ? [] : await ServersAsync(environment, cancellationToken).ConfigureAwait(false);

            if (!await _folder.HasContentAsync(project.Location, settings.File, cancellationToken).ConfigureAwait(false))
            {
                return await WithoutSettingsAsync(settings, servers).ConfigureAwait(false);
            }

            if (await _restoring.LacksKeyAsync(project.Location, settings, cancellationToken).ConfigureAwait(false))
            {
                needs.Add(new ProjectNeed(ProjectNeedKind.Key, settings.Key!, Detail: settings.File));
            }

            var said = await _restoring.SaidAsync(project.Location, settings, cancellationToken).ConfigureAwait(false);
            var wanted = ProjectDatabasePlace.Wanted(settings, said);

            if (await _restoring.MissingFileDatabaseAsync(project.Location, settings, cancellationToken).ConfigureAwait(false) is { } missing)
            {
                needs.Add(new ProjectNeed(ProjectNeedKind.Database, missing));
            }
            else if (ProjectDatabasePlace.On(settings, said, servers) is { } own)
            {
                await LookForAsync(own, servers.First(server => server.PackageId == own.Package && server.Version == own.Version)).ConfigureAwait(false);
            }
            else if (wanted is not null)
            {
                // The user's own server may answer there, and then nothing is missing.
                if (environment?.Supplies.Any(supplied => wanted.Packages.Contains(supplied.PackageId)) == true ||
                    ProjectDatabasePlace.PortHere(wanted, said) is not { } port ||
                    await _probe.IsInUseAsync(port, cancellationToken).ConfigureAwait(false))
                {
                    unseen.Add(new ProjectNeed(ProjectNeedKind.DatabaseElsewhere, settings.File, CanBeBrought: false));
                }
                else
                {
                    await WantServerAsync(wanted.Packages).ConfigureAwait(false);
                    needs.Add(new ProjectNeed(ProjectNeedKind.Database, string.Empty));
                }
            }

            return new Looked(new ProjectReadiness { IsKnown = kind.SaysWhatItNeeds }, packages, HasSettings: true, CanMakeSettings: false, wanted);
        }

        async Task<Looked> WithoutSettingsAsync(ProjectSettingsFile settings, IReadOnlyList<DatabaseServer> servers)
        {
            var canMake = settings.From is not { } from || await _folder.HasFileAsync(project.Location, from, cancellationToken).ConfigureAwait(false);
            needs.Add(new ProjectNeed(ProjectNeedKind.Settings, settings.File, canMake, canMake ? null : settings.From));

            if (!canMake)
            {
                return new Looked(new ProjectReadiness { IsKnown = kind.SaysWhatItNeeds }, packages, HasSettings: false, CanMakeSettings: false, Wanted: null);
            }

            // Its example says which kind of server it was written for.
            var said = await _restoring.SaidAsync(project.Location, settings with { File = settings.From ?? settings.File }, cancellationToken).ConfigureAwait(false);
            var wanted = ProjectDatabasePlace.Wanted(settings, said);

            if (servers.Count == 0 && wanted is not null)
            {
                await WantServerAsync(wanted.Packages).ConfigureAwait(false);
            }

            if (servers.Count > 0 || wanted is not null)
            {
                needs.Add(new ProjectNeed(ProjectNeedKind.Database, string.Empty));
            }

            return new Looked(new ProjectReadiness { IsKnown = kind.SaysWhatItNeeds }, packages, HasSettings: false, CanMakeSettings: true, wanted);
        }

        async Task LookForAsync(ProjectDatabase own, DatabaseServer server)
        {
            // One that never got its tables is as good as missing.
            var isUnfilled = string.Equals(configuration?.UnfilledDatabase, own.Name, StringComparison.OrdinalIgnoreCase);

            if (!isUnfilled && !server.IsRunning)
            {
                // It is asked again once it runs.
                _answers.TryRemove(KeyOf(server), out _);
                unseen.Add(new ProjectNeed(ProjectNeedKind.DatabaseUnseen, own.Name, CanBeBrought: false));
                return;
            }

            var there = isUnfilled ? [] : await NamesOnAsync(server, cancellationToken).ConfigureAwait(false);

            if (there is null)
            {
                unseen.Add(new ProjectNeed(ProjectNeedKind.DatabaseUnseen, own.Name, CanBeBrought: false));
            }
            else if (!there.Contains(own.Name, StringComparer.OrdinalIgnoreCase))
            {
                needs.Add(new ProjectNeed(ProjectNeedKind.Database, own.Name));
            }
        }
    }

    /// <returns>Null when it does not say.</returns>
    private Task<IReadOnlyList<string>?> NamesOnAsync(DatabaseServer server, CancellationToken cancellationToken) =>
        // Whoever stops looking does not take the answer from the others that wait for the same one.
        _answers
            .GetOrAdd(KeyOf(server), _ => new Lazy<Task<IReadOnlyList<string>?>>(async () => (await _databases.ListAsync(server, CancellationToken.None).ConfigureAwait(false)).Value))
            .Value.WaitAsync(cancellationToken);

    private static string KeyOf(DatabaseServer server) => $"{server.PackageId.Value} {server.Version}";

    private async Task<PackageId?> InstalledOfAsync(IReadOnlyList<PackageId> group, CancellationToken cancellationToken)
    {
        foreach (var package in group)
        {
            if ((await _versions.InstalledAsync(package, cancellationToken).ConfigureAwait(false)).Count > 0)
            {
                return package;
            }
        }

        return null;
    }

    private async Task<IReadOnlyList<DatabaseServer>> ServersAsync(DevelopmentEnvironment environment, CancellationToken cancellationToken)
    {
        var servers = new List<DatabaseServer>();

        foreach (var supplied in environment.Supplies)
        {
            if (await _databases.ServerAsync(supplied.PackageId, supplied.Version, cancellationToken).ConfigureAwait(false) is { } server)
            {
                servers.Add(server);
            }
        }

        return servers;
    }

    private async Task<ProjectTypeMarks?> KindOfAsync(Project project, CancellationToken cancellationToken) =>
        (await _types.ReadAsync(cancellationToken).ConfigureAwait(false)).Value?.FirstOrDefault(type => type.Type == project.Type);

    private async Task<DevelopmentEnvironment?> EnvironmentOfAsync(ProjectId projectId, CancellationToken cancellationToken)
    {
        var assigned = await _projects.AssignedEnvironmentAsync(projectId, cancellationToken).ConfigureAwait(false);

        return assigned.Value is { } id ? (await _environments.GetAsync(id, cancellationToken).ConfigureAwait(false)).Value : null;
    }

    private async Task<Dictionary<PackageId, string>> NamesAsync(CancellationToken cancellationToken) =>
        ((await _catalog.ReadAsync(cancellationToken).ConfigureAwait(false)).Value ?? []).ToDictionary(package => package.PackageId, package => package.Name);

    private static OperationResult<BlueprintOutcome> Failed(IReadOnlyList<Problem> problems) =>
        OperationResult<BlueprintOutcome>.Failure([.. problems]);

    private static OperationResult<BlueprintOutcome> Ended(OperationResult result) =>
        result.IsCancelled ? OperationResult<BlueprintOutcome>.Cancelled() : Failed(result.Problems);

    /// <param name="Packages">What has to be installed for it.</param>
    /// <param name="HasSettings">Whether its settings file is there, or it needs none.</param>
    /// <param name="Wanted">The kind of database server its settings, or their example, speak of.</param>
    private sealed record Looked(
        ProjectReadiness Said, IReadOnlyList<WantedPackage> Packages, bool HasSettings, bool CanMakeSettings, PackageSettings? Wanted);
}
