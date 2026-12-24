using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.EnvironmentManager;
using DevServer.Core.Modules.PackageManager;
using DevServer.Core.Modules.ProjectManager;
using DevServer.Core.Modules.VersionManager;
using DevServer.Core.Results;

namespace DevServer.Core.Capabilities;

/// <summary>Describes a Project's environment in a file, and builds one from such a file (CR-69).</summary>
public sealed class ProjectBlueprints : IProjectBlueprints
{
    private const string Component = "ProjectBlueprints";

    /// <summary>8.5 in 8.5.9. Within it a provider only corrects mistakes.</summary>
    private const int LineNumbers = 2;

    private readonly IProjectBlueprintFile _file;
    private readonly IProjectOperations _projects;
    private readonly IEnvironmentOperations _environments;
    private readonly IVersionManager _versions;
    private readonly IPackageIndexSource _catalog;
    private readonly IPackageConfigurationStore _configuration;
    private readonly IPackageModules _modules;
    private readonly IPackageInstaller _installer;
    private readonly IPackageOperationPlanner _planner;
    private readonly IPackageOperations _packages;
    private readonly IProjectTypeSource _types;
    private readonly IProjectTools _tools;
    private readonly IProjectBuilder _builder;
    private readonly IProjectSettings _settings;
    private readonly IDatabases _databases;
    private readonly ISuppliedServiceControl _services;
    private readonly IRunningWork _work;
    private readonly IProjectActivity _activity;

    public ProjectBlueprints(
        IProjectBlueprintFile file,
        IProjectOperations projects,
        IEnvironmentOperations environments,
        IVersionManager versions,
        IPackageIndexSource catalog,
        IPackageConfigurationStore configuration,
        IPackageModules modules,
        IPackageInstaller installer,
        IPackageOperationPlanner planner,
        IPackageOperations packages,
        IProjectTypeSource types,
        IProjectTools tools,
        IProjectBuilder builder,
        IProjectSettings settings,
        IDatabases databases,
        ISuppliedServiceControl services,
        IProjectActivity activity,
        IRunningWork? work = null)
    {
        _work = work ?? new RunningWork();
        _file = file;
        _projects = projects;
        _environments = environments;
        _versions = versions;
        _catalog = catalog;
        _configuration = configuration;
        _modules = modules;
        _installer = installer;
        _planner = planner;
        _packages = packages;
        _types = types;
        _tools = tools;
        _builder = builder;
        _settings = settings;
        _databases = databases;
        _services = services;
        _activity = activity;
    }

    /// <inheritdoc />
    public async Task<OperationResult<string>> WriteAsync(ProjectId projectId, CancellationToken cancellationToken = default)
    {
        var project = await _projects.GetAsync(projectId, cancellationToken).ConfigureAwait(false);

        if (project.Value is not { } known)
        {
            return OperationResult<string>.Failure([.. project.Problems]);
        }

        if (await EnvironmentOfAsync(projectId, cancellationToken).ConfigureAwait(false) is not { } environment)
        {
            return OperationResult<string>.Failure(Problem.Error(ProblemCodes.ProjectEnvironmentUnassigned, known.Name));
        }

        var modules = new Dictionary<PackageId, IReadOnlyList<string>>();

        foreach (var supplied in environment.Supplies)
        {
            if (await ModulesOfAsync(supplied, cancellationToken).ConfigureAwait(false) is { } on)
            {
                modules[supplied.PackageId] = on.Names;
            }
        }

        var configured = await _projects.GetConfigurationAsync(projectId, cancellationToken).ConfigureAwait(false);

        return await _file.WriteAsync(
            known.Location,
            new ProjectBlueprint
            {
                Name = known.Name,
                Type = known.Type,
                Packages = [.. environment.Supplies.Select(supplied => new WantedPackage(supplied.PackageId, supplied.Version))],
                Modules = modules,
                Database = await DatabaseOfAsync(known, cancellationToken).ConfigureAwait(false),
                Settings = configured.Value?.Values ?? new Dictionary<string, string>(StringComparer.Ordinal),
            },
            cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<ProjectBlueprint?> ReadAsync(string folder, CancellationToken cancellationToken = default) =>
        (await _file.ReadAsync(folder, cancellationToken).ConfigureAwait(false)).Value;

    /// <inheritdoc />
    public async Task<bool> IsMetAsync(ProjectId projectId, ProjectBlueprint blueprint, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(blueprint);

        if (await EnvironmentOfAsync(projectId, cancellationToken).ConfigureAwait(false) is not { } environment)
        {
            return false;
        }

        foreach (var wanted in blueprint.Packages)
        {
            if (environment.Supplies.FirstOrDefault(supplied => supplied.PackageId == wanted.PackageId) is not { } supplied ||
                (wanted.Version is { } version && !IsSameLine(supplied.Version, version)))
            {
                return false;
            }

            var installed = await _versions.InstalledAsync(supplied.PackageId, cancellationToken).ConfigureAwait(false);

            if (installed.All(record => record.Version != supplied.Version))
            {
                return false;
            }
        }

        return true;
    }

    /// <inheritdoc />
    public async Task<OperationResult<BlueprintOutcome>> BuildAsync(
        ProjectId projectId,
        IProgress<BlueprintProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var project = await _projects.GetAsync(projectId, cancellationToken).ConfigureAwait(false);

        if (project.Value is not { } known)
        {
            return Failed(project.Problems);
        }

        using var work = _work.Begin(RunningWorkKind.PrepareProject, known.Name, cancellationToken: cancellationToken);
        cancellationToken = work.Token;

        var read = await _file.ReadAsync(known.Location, cancellationToken).ConfigureAwait(false);

        if (read.Value is not { } blueprint)
        {
            return Failed(read.Problems.Count > 0 ? read.Problems : [Problem.Error(ProblemCodes.BlueprintMissing, known.Name)]);
        }

        // Its programs may be there only half until this is over, so nobody starts it meanwhile (CR-88).
        using var job = _activity.Begin(ProjectJobKind.SetUp, known.Name, known.Id, cancellationToken);
        cancellationToken = job.Token;
        progress = new Telling(job, progress);

        var kind = (await _types.ReadAsync(cancellationToken).ConfigureAwait(false)).Value?.FirstOrDefault(type => type.Type == known.Type);
        var installing = new Installing(progress);

        // What the Project runs on, and what is needed only to prepare it.
        IReadOnlyList<WantedPackage> preparing = kind?.Create is { Restore: not null } recipe
            ? [.. recipe.Needs.Where(group => group.Count > 0).Select(group => new WantedPackage(group[0]))]
            : [];
        var installed = await _installer
            .InstallAsync([.. blueprint.Packages.Select(package => package with { OrSameLine = true }), .. preparing], installing, cancellationToken)
            .ConfigureAwait(false);

        if (installed.Value is not { } fresh)
        {
            return Ended(installed);
        }

        var names = (await _catalog.ReadAsync(cancellationToken).ConfigureAwait(false)).Value ?? [];
        var supplies = new List<SuppliedPackage>();
        var replaced = new List<ReplacedVersion>();

        foreach (var wanted in blueprint.Packages)
        {
            if (await UsedAsync(wanted, cancellationToken).ConfigureAwait(false) is not { } version)
            {
                return Failed([Problem.Error(ProblemCodes.VersionNotObtainable, wanted.PackageId.Value, wanted.Version)]);
            }

            supplies.Add(new SuppliedPackage { PackageId = wanted.PackageId, Version = version });

            if (wanted.Version is { } asked && asked != version)
            {
                replaced.Add(new ReplacedVersion(NameOf(wanted.PackageId), asked, version));
            }
        }

        foreach (var supplied in supplies)
        {
            var switched = await TurnOnAsync(supplied, blueprint.Modules.GetValueOrDefault(supplied.PackageId) ?? [], cancellationToken).ConfigureAwait(false);

            if (!switched.IsSuccess)
            {
                return Ended(switched);
            }
        }

        var environment = await EnvironmentWithAsync(supplies, NameOf, cancellationToken).ConfigureAwait(false);

        if (environment.Value is not { } chosen)
        {
            return Failed(environment.Problems);
        }

        var assigned = await _projects.AssignEnvironmentAsync(projectId, chosen.Id, cancellationToken).ConfigureAwait(false);

        if (!assigned.IsSuccess)
        {
            return Ended(assigned);
        }

        if (blueprint.Settings.Count > 0)
        {
            await _projects
                .ConfigureAsync(new ConfigureProjectRequest { ProjectId = projectId, Values = blueprint.Settings }, cancellationToken)
                .ConfigureAwait(false);
        }

        var made = await PrepareAsync(known, kind, blueprint, supplies, progress, cancellationToken).ConfigureAwait(false);

        return made.IsSuccess
            ? OperationResult<BlueprintOutcome>.Success(new BlueprintOutcome
            {
                EnvironmentName = chosen.Name,
                Installed = [.. fresh.Select(record => $"{NameOf(record.PackageId)} {record.Version}")],
                Replaced = replaced,
                DatabaseMade = made.Value,
            })
            : Ended(made);

        string NameOf(PackageId package) => names.FirstOrDefault(entry => entry.PackageId == package)?.Name ?? package.Value;
    }

    /// <summary>Its files, its database, its settings, and what it does with them once.</summary>
    /// <returns>The database that was made, or an empty name when none was.</returns>
    private async Task<OperationResult<string>> PrepareAsync(
        Project project,
        ProjectTypeMarks? kind,
        ProjectBlueprint blueprint,
        IReadOnlyList<SuppliedPackage> supplies,
        IProgress<BlueprintProgress>? progress,
        CancellationToken cancellationToken)
    {
        var restore = kind?.Create?.Restore;
        var tools = await _tools.ForAsync(project.Id, cancellationToken).ConfigureAwait(false);

        if (tools.Value is not { } toolset)
        {
            return OperationResult<string>.Failure([.. tools.Problems]);
        }

        // Asked before anything is written into it.
        var hasSettings = kind?.Settings is not { } file || await SaysAnythingAsync(project.Location, file, cancellationToken).ConfigureAwait(false);

        var files = await WorkAsync(restore?.Files ?? [], BlueprintStage.Files).ConfigureAwait(false);

        if (!files.IsSuccess)
        {
            return Ended(files);
        }

        progress?.Report(new BlueprintProgress(BlueprintStage.Database));
        var database = await DatabaseAsync(blueprint, supplies, cancellationToken).ConfigureAwait(false);

        if (!database.IsSuccess)
        {
            return Ended(database);
        }

        var (own, isNew) = database.Value;

        try
        {
            var filled = await FillAsync().ConfigureAwait(false);

            if (!filled.IsSuccess && cancellationToken.IsCancellationRequested)
            {
                await TakeAwayAsync().ConfigureAwait(false);
            }

            return filled;
        }
        catch (OperationCanceledException)
        {
            await TakeAwayAsync().ConfigureAwait(false);
            throw;
        }

        // Its tables are made only in a database that is new. One that stayed empty, because this was stopped, would
        // be taken for a complete one the next time.
        async Task TakeAwayAsync()
        {
            if (isNew && own is { } made && await _databases.ServerAsync(made.Package, made.Version, CancellationToken.None).ConfigureAwait(false) is { } server)
            {
                await _databases.RemoveAsync(server, made.Name, CancellationToken.None).ConfigureAwait(false);
            }
        }

        async Task<OperationResult<string>> FillAsync()
        {
            var written = await _settings
                .WriteAsync(project.Id, own, hasSettings ? ProjectSettingsUse.Moved : ProjectSettingsUse.New, cancellationToken)
                .ConfigureAwait(false);

            if (!written.IsSuccess)
            {
                return Ended(written);
            }

            var finished = await WorkAsync(
                [.. (restore?.Finish ?? []).Where(work => work.IsFor(own?.Package)).Where(work => work.When switch
                {
                    WorkTime.NewSettings => !hasSettings,
                    WorkTime.NewDatabase => isNew,
                    _ => true,
                })],
                BlueprintStage.Finishing).ConfigureAwait(false);

            return finished.IsSuccess
                ? OperationResult<string>.Success(isNew ? own?.Name ?? string.Empty : string.Empty)
                : Ended(finished);
        }

        async Task<OperationResult> WorkAsync(IReadOnlyList<ProjectWork> pieces, BlueprintStage stage)
        {
            foreach (var work in pieces)
            {
                progress?.Report(new BlueprintProgress(stage));
                var result = await _builder
                    .WorkAsync(toolset, work, progress is null ? null : new Saying(stage, progress), cancellationToken)
                    .ConfigureAwait(false);

                if (!result.IsSuccess)
                {
                    return result;
                }
            }

            return OperationResult.Success();
        }

        static OperationResult<string> Ended(OperationResult result) => result.IsCancelled
            ? OperationResult<string>.Cancelled()
            : OperationResult<string>.Failure([.. result.Problems]);
    }

    /// <summary>The database the file names, made when it is not there. One that is there is used as it is.</summary>
    private async Task<OperationResult<(ProjectDatabase? Database, bool IsNew)>> DatabaseAsync(
        ProjectBlueprint blueprint,
        IReadOnlyList<SuppliedPackage> supplies,
        CancellationToken cancellationToken)
    {
        if (blueprint.Database is not { Length: > 0 } name)
        {
            return OperationResult<(ProjectDatabase?, bool)>.Success((null, false));
        }

        foreach (var supplied in supplies)
        {
            if (await _databases.ServerAsync(supplied.PackageId, supplied.Version, cancellationToken).ConfigureAwait(false) is not { } server)
            {
                continue;
            }

            if (!server.IsRunning)
            {
                var started = await _services.StartAsync(supplied.PackageId, supplied.Version, cancellationToken).ConfigureAwait(false);

                if (!started.IsSuccess)
                {
                    return OperationResult<(ProjectDatabase?, bool)>.Failure([.. started.Problems]);
                }
            }

            var own = new ProjectDatabase(supplied.PackageId, supplied.Version, name);
            var there = await _databases.ListAsync(server, cancellationToken).ConfigureAwait(false);

            if (there.Value is not { } names)
            {
                return OperationResult<(ProjectDatabase?, bool)>.Failure([.. there.Problems]);
            }

            if (names.Contains(name, StringComparer.OrdinalIgnoreCase))
            {
                return OperationResult<(ProjectDatabase?, bool)>.Success((own, false));
            }

            cancellationToken.ThrowIfCancellationRequested();

            // Finished once it is begun, so that it is known to be there and is taken away again.
            var made = await _databases.MakeAsync(server, name, CancellationToken.None).ConfigureAwait(false);

            return made.IsSuccess
                ? OperationResult<(ProjectDatabase?, bool)>.Success((own, true))
                : OperationResult<(ProjectDatabase?, bool)>.Failure([.. made.Problems]);
        }

        return OperationResult<(ProjectDatabase?, bool)>.Success((null, false));
    }

    /// <summary>
    /// Turns on what the Project had on. Nothing is turned off: the installation is shared, and
    /// another Project may need it.
    /// </summary>
    private async Task<OperationResult> TurnOnAsync(SuppliedPackage supplied, IReadOnlyList<string> wanted, CancellationToken cancellationToken)
    {
        if (wanted.Count == 0 || await ModulesOfAsync(supplied, cancellationToken).ConfigureAwait(false) is not { } now)
        {
            return OperationResult.Success();
        }

        var missing = wanted
            .Where(name => !now.Names.Contains(name, StringComparer.OrdinalIgnoreCase))
            .Where(name => now.Known.Contains(name, StringComparer.OrdinalIgnoreCase))
            .ToList();

        if (missing.Count == 0)
        {
            return OperationResult.Success();
        }

        var values = new Dictionary<string, string>(now.Values, StringComparer.Ordinal)
        {
            [now.Value] = ModuleList.Format(now.On.Concat(missing)),
        };
        var planned = _planner.PlanRepair(new RepairPlanRequest
        {
            InstallationRecord = now.Record,
            SuppliedValues = values,
            SettingsOnly = true,
            ModulesToFetch = [.. missing.Where(name => now.ToFetch.Contains(name, StringComparer.OrdinalIgnoreCase))],
        });

        if (planned.Value is not { } request)
        {
            return OperationResult.Failure([.. planned.Problems]);
        }

        var running = await _services.IsRunningAsync(supplied.PackageId, supplied.Version, cancellationToken).ConfigureAwait(false);
        var report = await _packages.RepairAsync(request, cancellationToken).ConfigureAwait(false);

        // It read its settings when it started.
        if (report.Result.IsSuccess && running.Value)
        {
            await _services.StopAsync(supplied.PackageId, supplied.Version, CancellationToken.None).ConfigureAwait(false);
            return await _services.StartAsync(supplied.PackageId, supplied.Version, CancellationToken.None).ConfigureAwait(false);
        }

        return report.Result;
    }

    private async Task<ModulesNow?> ModulesOfAsync(SuppliedPackage supplied, CancellationToken cancellationToken)
    {
        var resolved = await ServiceSubjectFactory
            .ResolveAsync(supplied.PackageId, supplied.Version, _versions, _configuration, Component, cancellationToken)
            .ConfigureAwait(false);

        if (resolved.Value is not { } subject ||
            await _modules.ReadAsync(subject.Installation, cancellationToken).ConfigureAwait(false) is not { } modules)
        {
            return null;
        }

        var on = ModuleList.Parse(subject.ConfigurationValues.GetValueOrDefault(modules.Value));

        // A debugger is this developer's choice and not the Project's.
        var own = modules.Modules.Where(module => module.Addition is not { IsPersonal: true }).ToList();

        return new ModulesNow(
            subject.Installation,
            subject.ConfigurationValues,
            modules.Value,
            on,
            [.. own.Where(module => module.IsSetByUser || on.Contains(module.Name, StringComparer.OrdinalIgnoreCase)).Select(module => module.Name)],
            [.. own.Where(module => module.IsPresent || module.Addition is { Version: not null }).Select(module => module.Name)],
            [.. own.Where(module => !module.IsPresent && module.Addition is not null).Select(module => module.Name)]);
    }

    private async Task<string?> DatabaseOfAsync(Project project, CancellationToken cancellationToken)
    {
        var types = await _types.ReadAsync(cancellationToken).ConfigureAwait(false);

        if (types.Value?.FirstOrDefault(type => type.Type == project.Type)?.Settings is not { } file)
        {
            return null;
        }

        // Some kinds write a path here for a database that is a file.
        return (await ProjectSettingsValues.DatabasesAsync(_builder, project.Location, file, cancellationToken).ConfigureAwait(false))
            .FirstOrDefault(DatabaseName.IsUsable);
    }

    private async Task<bool> SaysAnythingAsync(string folder, ProjectSettingsFile file, CancellationToken cancellationToken) =>
        (await _builder.ReadSettingsAsync(
            folder,
            file,
            [.. file.Values.Keys.Concat(file.With.SelectMany(part => part.Values.Keys)).Concat(file.Secrets).Distinct()],
            cancellationToken).ConfigureAwait(false)).Count > 0;

    /// <summary>The version asked for, or the newest of its line that is installed.</summary>
    private async Task<string?> UsedAsync(WantedPackage wanted, CancellationToken cancellationToken)
    {
        var installed = await _versions.InstalledAsync(wanted.PackageId, cancellationToken).ConfigureAwait(false);

        return installed.FirstOrDefault(record => record.Version == wanted.Version)?.Version
            ?? installed.FirstOrDefault(record => wanted.Version is null || IsSameLine(record.Version, wanted.Version))?.Version;
    }

    private async Task<OperationResult<DevelopmentEnvironment>> EnvironmentWithAsync(
        IReadOnlyList<SuppliedPackage> supplies,
        Func<PackageId, string> nameOf,
        CancellationToken cancellationToken)
    {
        var there = await _environments.ListAsync(cancellationToken).ConfigureAwait(false);

        if (there.FirstOrDefault(environment => environment.Supplies.Count == supplies.Count && supplies.All(environment.Supplies.Contains)) is { } same)
        {
            return OperationResult<DevelopmentEnvironment>.Success(same);
        }

        return await _environments.CreateAsync(
            new CreateEnvironmentRequest
            {
                Name = string.Join(", ", supplies.Select(supplied => $"{nameOf(supplied.PackageId)} {supplied.Version}")),
                Supplies = supplies,
            },
            cancellationToken).ConfigureAwait(false);
    }

    private async Task<DevelopmentEnvironment?> EnvironmentOfAsync(ProjectId projectId, CancellationToken cancellationToken)
    {
        var assigned = await _projects.AssignedEnvironmentAsync(projectId, cancellationToken).ConfigureAwait(false);

        return assigned.Value is { } id ? (await _environments.GetAsync(id, cancellationToken).ConfigureAwait(false)).Value : null;
    }

    internal static bool IsSameLine(string one, string other) =>
        PackageVersion.LineOf(one, LineNumbers) == PackageVersion.LineOf(other, LineNumbers);

    private static OperationResult<BlueprintOutcome> Failed(IReadOnlyList<Problem> problems) =>
        OperationResult<BlueprintOutcome>.Failure([.. problems]);

    private static OperationResult<BlueprintOutcome> Ended(OperationResult result) =>
        result.IsCancelled ? OperationResult<BlueprintOutcome>.Cancelled() : Failed(result.Problems);

    /// <param name="On">Everything that is on, as the setting has it.</param>
    /// <param name="Names">Those that are the Project's concern.</param>
    /// <param name="Known">Those that could be turned on.</param>
    /// <param name="ToFetch">Those of them that are not in the installation yet.</param>
    private sealed record ModulesNow(
        InstallationRecord Record,
        IReadOnlyDictionary<string, string> Values,
        string Value,
        IReadOnlyList<string> On,
        IReadOnlyList<string> Names,
        IReadOnlyList<string> Known,
        IReadOnlyList<string> ToFetch);

    /// <summary>Says how far it is, to whoever asked for it and to whoever looks.</summary>
    private sealed class Telling(IProjectJobHandle job, IProgress<BlueprintProgress>? asked) : IProgress<BlueprintProgress>
    {
        public void Report(BlueprintProgress value)
        {
            if (value.Install is { } install)
            {
                job.Installs(install);
            }
            else
            {
                job.Reaches(
                    value.Stage switch
                    {
                        BlueprintStage.Files => ProjectJobStep.Files,
                        BlueprintStage.Database => ProjectJobStep.Database,
                        BlueprintStage.Finishing => ProjectJobStep.Finishing,
                        _ => ProjectJobStep.Installing,
                    },
                    value.Detail);
            }

            asked?.Report(value);
        }
    }

    private sealed class Installing(IProgress<BlueprintProgress> progress) : IProgress<InstallProgress>
    {
        public void Report(InstallProgress value) => progress.Report(new BlueprintProgress(BlueprintStage.Installing, value));
    }

    private sealed class Saying(BlueprintStage stage, IProgress<BlueprintProgress> progress) : IProgress<string>
    {
        public void Report(string value) => progress.Report(new BlueprintProgress(stage, Detail: value));
    }
}
