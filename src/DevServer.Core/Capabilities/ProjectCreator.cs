using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.EnvironmentManager;
using DevServer.Core.Modules.ProjectManager;
using DevServer.Core.Modules.VersionManager;
using DevServer.Core.Results;
using Microsoft.Extensions.Logging;

namespace DevServer.Core.Capabilities;

/// <summary>Makes a new Project from the recipe of its kind (CR-65).</summary>
public sealed class ProjectCreator : IProjectCreator
{
    private readonly IProjectTypeSource _types;
    private readonly IProjectBuilder _builder;
    private readonly IProjectOperations _projects;
    private readonly IProjectEnvironmentSetup _setup;
    private readonly IProjectTools _tools;
    private readonly IProjectSettings _settings;
    private readonly IEnvironmentOperations _environments;
    private readonly IVersionManager _versions;
    private readonly IPackageIndexSource _packages;
    private readonly IDatabases _databases;
    private readonly ISuppliedServiceControl _services;
    private readonly IProjectConfigurationStore _configuration;
    private readonly IProjectActivity _activity;
    private readonly ILogger<ProjectCreator> _log;
    private readonly IRunningWork _work;
    private readonly IOutsideServers? _outside;
    private readonly IPackageModules? _modules;
    private readonly IProblemFixes? _fixes;

    public ProjectCreator(
        IProjectTypeSource types,
        IProjectBuilder builder,
        IProjectOperations projects,
        IProjectEnvironmentSetup setup,
        IProjectTools tools,
        IProjectSettings settings,
        IEnvironmentOperations environments,
        IVersionManager versions,
        IPackageIndexSource packages,
        IDatabases databases,
        ISuppliedServiceControl services,
        IProjectConfigurationStore configuration,
        IProjectActivity activity,
        ILogger<ProjectCreator> log,
        IRunningWork? work = null,
        IOutsideServers? outside = null,
        IPackageModules? modules = null,
        IProblemFixes? fixes = null)
    {
        _outside = outside;
        _modules = modules;
        _fixes = fixes;
        _work = work ?? new RunningWork();
        _types = types;
        _builder = builder;
        _projects = projects;
        _setup = setup;
        _tools = tools;
        _settings = settings;
        _environments = environments;
        _versions = versions;
        _packages = packages;
        _databases = databases;
        _services = services;
        _configuration = configuration;
        _activity = activity;
        _log = log;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<ProjectTypeMarks>> KindsAsync(CancellationToken cancellationToken = default)
    {
        var types = await _types.ReadAsync(cancellationToken).ConfigureAwait(false);

        return [.. (types.Value ?? []).Where(type => type.Create is not null)];
    }

    /// <inheritdoc />
    public async Task<NewProjectNeeds> NeedsAsync(ProjectType type, CancellationToken cancellationToken = default)
    {
        var kinds = await KindsAsync(cancellationToken).ConfigureAwait(false);

        if (kinds.FirstOrDefault(kind => kind.Type == type) is not { Create: { } recipe } kind)
        {
            return new NewProjectNeeds([]);
        }

        var missing = new List<WantedPackage>();

        foreach (var group in kind.Needs.Concat(recipe.Needs))
        {
            if (group.Count > 0 && !await IsAnyInstalledAsync(group, cancellationToken).ConfigureAwait(false))
            {
                missing.Add(new WantedPackage(group[0]));
            }
        }

        if (kind.Settings is null)
        {
            return new NewProjectNeeds(missing);
        }

        var servers = ((await _packages.ReadAsync(cancellationToken).ConfigureAwait(false)).Value ?? [])
            .Where(package => package.Type == PackageType.DatabaseServer)
            .Select(package => package.PackageId)
            .ToHashSet();

        // One of a group can be a server that is not in the catalog, because somebody else installs it (CR-107).
        foreach (var group in kind.Uses.Where(group => group.Any(servers.Contains)))
        {
            var choices = await ChoicesAsync(group, kind.Settings, cancellationToken).ConfigureAwait(false);

            return new NewProjectNeeds(
                missing, await IsAnyInstalledAsync(group, cancellationToken).ConfigureAwait(false) ? null : new WantedPackage(group[0]))
            {
                Choices = choices,
            };
        }

        return new NewProjectNeeds(missing);
    }

    private async Task<IReadOnlyList<DatabaseChoice>> ChoicesAsync(
        IReadOnlyList<PackageId> group, ProjectSettingsFile settings, CancellationToken cancellationToken)
    {
        var names = ((await _packages.ReadAsync(cancellationToken).ConfigureAwait(false)).Value ?? [])
            .Concat((await OutsideAsync(cancellationToken).ConfigureAwait(false)).Select(entry => entry.Package!))
            .DistinctBy(package => package.PackageId)
            .ToDictionary(package => package.PackageId, package => package.Name);
        var choices = new List<DatabaseChoice>();

        foreach (var package in group)
        {
            var installed = await _versions.InstalledAsync(package, cancellationToken).ConfigureAwait(false);
            var preferred = await _versions.DefaultVersionAsync(package, cancellationToken).ConfigureAwait(false);
            var module = settings.With.FirstOrDefault(part => part.Packages.Contains(package))?.Module;

            choices.AddRange(installed.OrderByDescending(record => record.Version == preferred).Select(record => new DatabaseChoice(
                new SuppliedPackage { PackageId = package, Version = record.Version },
                $"{names.GetValueOrDefault(package, package.Value)} {record.Version}",
                module?.Name)));
        }

        return choices;
    }

    private async Task<IReadOnlyList<InstalledService>> OutsideAsync(CancellationToken cancellationToken) =>
        _outside is null ? [] : await _outside.ListAsync(cancellationToken).ConfigureAwait(false);

    private async Task<bool> IsAnyInstalledAsync(IReadOnlyList<PackageId> group, CancellationToken cancellationToken)
    {
        foreach (var package in group)
        {
            if ((await _versions.InstalledAsync(package, cancellationToken).ConfigureAwait(false)).Any(record => record.Outside is null))
            {
                return true;
            }
        }

        return false;
    }

    /// <inheritdoc />
    public async Task<OperationResult<NewProject>> CreateAsync(
        NewProjectRequest request,
        IProgress<NewProjectProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        using var work = _work.Begin(RunningWorkKind.CreateProject, request.Name, cancellationToken: cancellationToken);
        cancellationToken = work.Token;

        var kinds = await KindsAsync(cancellationToken).ConfigureAwait(false);

        if (kinds.FirstOrDefault(kind => kind.Type == request.Type) is not { Create: { } recipe } kind)
        {
            return Failed([Problem.Error(ProblemCodes.ProjectTypeUnsupported, detail: request.Type.Value)]);
        }

        if (string.IsNullOrWhiteSpace(request.Name))
        {
            return Failed([Problem.Error(ProblemCodes.ProjectNameMissing)]);
        }

        // Asked before anything is made, so that a missing Package leaves nothing behind.
        var missing = await MissingAsync([.. kind.Needs, .. recipe.Needs], cancellationToken).ConfigureAwait(false);

        if (missing.Count > 0)
        {
            return OperationResult<NewProject>.Success(new NewProject { Missing = missing });
        }

        // From here on everybody can see it, and stop it, also when the page that asked for it is gone (CR-88).
        using var job = _activity.Begin(ProjectJobKind.Make, request.Name.Trim(), cancellationToken: cancellationToken);
        var telling = new Telling(job, progress);
        telling.Reaches(NewProjectStage.Preparing);

        Made? made = null;

        try
        {
            var claimed = await _builder.ClaimFolderAsync(request.Parent, request.Name, job.Token).ConfigureAwait(false);

            if (claimed.Value is not { } folder)
            {
                return Failed(claimed.Problems);
            }

            made = new Made(folder);
            var result = await MakeAsync(request, kind, recipe, made, telling, job.Token).ConfigureAwait(false);

            if (!result.IsSuccess)
            {
                job.Reaches(ProjectJobStep.TakingAway);
                await TakeAwayAsync(made).ConfigureAwait(false);
            }

            return result;
        }
        catch (Exception ex)
        {
            if (made is not null)
            {
                job.Reaches(ProjectJobStep.TakingAway);
                await TakeAwayAsync(made).ConfigureAwait(false);
            }

            if (ex is OperationCanceledException)
            {
                return OperationResult<NewProject>.Cancelled();
            }

            throw;
        }
    }

    private async Task<OperationResult<NewProject>> MakeAsync(
        NewProjectRequest request,
        ProjectTypeMarks kind,
        ProjectRecipe recipe,
        Made made,
        Telling telling,
        CancellationToken cancellationToken)
    {
        // Registered first: its Environment decides which versions fill the folder.
        var registered = await _projects.RegisterAsync(
            new ProjectRegistrationRequest { Name = request.Name.Trim(), Location = made.Folder, Type = kind.Type },
            cancellationToken).ConfigureAwait(false);

        if (registered.Value is not { } project)
        {
            return Failed(registered.Problems);
        }

        made.Project = project.Id;

        // Said first: whoever reads the list in between must not find one that nobody is making.
        telling.Concerns(project.Id);

        // Written down, because DevServer can end before this does.
        var marked = await MarkAsync(project.Id, isUnfinished: true).ConfigureAwait(false);

        if (!marked.IsSuccess)
        {
            return Failed(marked.Problems);
        }

        var prepared = request.Database is { } wanted
            ? await _setup.SetUpAsync(project.Id, wanted, cancellationToken).ConfigureAwait(false)
            : await _setup.SetUpAsync(project.Id, cancellationToken).ConfigureAwait(false);
        var tools = await _tools.ForAsync(project.Id, cancellationToken).ConfigureAwait(false);

        if (!prepared.IsSuccess || tools.Value is not { } toolset)
        {
            return Failed([.. prepared.Problems, .. tools.Problems]);
        }

        var files = await WorkAsync(toolset, recipe.Fetch, NewProjectStage.Files, telling, cancellationToken).ConfigureAwait(false);

        if (!files.IsSuccess)
        {
            return Ended(files);
        }

        telling.Reaches(NewProjectStage.Database);

        if (request.Database is { } chosen)
        {
            var ready = await TurnOnModuleAsync(project, kind, chosen.PackageId, cancellationToken).ConfigureAwait(false);

            if (!ready.IsSuccess)
            {
                return Ended(ready);
            }
        }

        if (kind.Settings is not null)
        {
            var database = await MakeDatabaseAsync(project, made, cancellationToken).ConfigureAwait(false);

            if (!database.IsSuccess)
            {
                return Ended(database);
            }

            var written = await _settings.WriteAsync(
                project.Id,
                made is { Server: { } server, Database: { } name } ? new ProjectDatabase(server.PackageId, server.Version, name) : null,
                ProjectSettingsUse.New,
                cancellationToken).ConfigureAwait(false);

            if (!written.IsSuccess)
            {
                return Ended(written);
            }
        }

        var last = recipe.Finish.Where(work => work.IsFor(made.Server?.PackageId)).ToArray();
        var finished = await WorkAsync(toolset, last, NewProjectStage.Finishing, telling, cancellationToken).ConfigureAwait(false);

        if (finished.IsSuccess)
        {
            finished = await MarkAsync(project.Id, isUnfinished: false).ConfigureAwait(false);
        }

        return finished.IsSuccess
            ? OperationResult<NewProject>.Success(new NewProject { Project = project, Database = made.Database })
            : Ended(finished);
    }

    /// <summary>
    /// Has the runtime of the Project speak to the server that was chosen. Its own kinds of server it knows from the start,
    /// and one that somebody else installed may need a part that is fetched first (CR-107).
    /// </summary>
    private async Task<OperationResult> TurnOnModuleAsync(Project project, ProjectTypeMarks kind, PackageId server, CancellationToken cancellationToken)
    {
        if (kind.Settings?.With.FirstOrDefault(part => part.Packages.Contains(server))?.Module is not { } needed || _modules is null || _fixes is null)
        {
            return OperationResult.Success();
        }

        var assigned = await _projects.AssignedEnvironmentAsync(project.Id, cancellationToken).ConfigureAwait(false);
        var environment = assigned.Value is { } id ? (await _environments.GetAsync(id, cancellationToken).ConfigureAwait(false)).Value : null;
        var version = environment?.Supplies.FirstOrDefault(supplied => supplied.PackageId == needed.Package)?.Version;
        var record = (await _versions.InstalledAsync(needed.Package, cancellationToken).ConfigureAwait(false)).FirstOrDefault(entry => entry.Version == version);

        if (record is null || await _modules.ReadAsync(record, cancellationToken).ConfigureAwait(false) is not { } modules)
        {
            return OperationResult.Success();
        }

        var module = modules.Modules.FirstOrDefault(entry => string.Equals(entry.Name, needed.Name, StringComparison.OrdinalIgnoreCase));

        if (module is not ({ IsPresent: true } or { Addition.Version: not null }))
        {
            return OperationResult.Failure(Problem.Error(ProblemCodes.ProjectRuntimeModuleMissing, needed.Name, $"{needed.Package.Value} {version}"));
        }

        // What is on already is left as it is.
        var turned = await _fixes.ApplyAsync(
            new ProblemFix.TurnOnModule(ServiceSubjectFactory.Of(record, configuration: null), $"{needed.Package.Value} {version}", module.Name, IsFetched: !module.IsPresent),
            progress: null, cancellationToken).ConfigureAwait(false);

        return turned.Problems.FirstOrDefault(problem => problem.Code == ProblemCodes.StepLibraryNeedsNewer) is { } old
            ? OperationResult.Failure(Problem.Error(ProblemCodes.ProjectRuntimeTooOld, $"{needed.Package.Value} {version}", old.Detail))
            : turned;
    }

    private async Task<OperationResult> MarkAsync(ProjectId project, bool isUnfinished)
    {
        // Not the caller's token: half of this would be worse than either.
        var read = await _configuration.ReadAsync(project, CancellationToken.None).ConfigureAwait(false);

        return read.Value is { } configuration
            ? await _configuration.WriteAsync(configuration with { IsUnfinished = isUnfinished }, CancellationToken.None).ConfigureAwait(false)
            : OperationResult.Failure([.. read.Problems]);
    }

    private async Task<OperationResult> WorkAsync(
        ProjectToolset tools,
        IReadOnlyList<ProjectWork> pieces,
        NewProjectStage stage,
        Telling telling,
        CancellationToken cancellationToken)
    {
        telling.Reaches(stage);

        foreach (var work in pieces)
        {
            var result = await _builder
                .WorkAsync(tools, work, new Activity(stage, telling), cancellationToken)
                .ConfigureAwait(false);

            if (!result.IsSuccess)
            {
                return result;
            }
        }

        return OperationResult.Success();
    }

    /// <summary>One of its own, when its Environment has a server. Another Project's is never shared.</summary>
    private async Task<OperationResult> MakeDatabaseAsync(Project project, Made made, CancellationToken cancellationToken)
    {
        var assigned = await _projects.AssignedEnvironmentAsync(project.Id, cancellationToken).ConfigureAwait(false);
        var environment = assigned.Value is { } id
            ? (await _environments.GetAsync(id, cancellationToken).ConfigureAwait(false)).Value
            : null;

        foreach (var supplied in environment?.Supplies ?? [])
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
                    return started;
                }
            }

            var created = await _databases.CreateAsync(server, project.Name, cancellationToken).ConfigureAwait(false);

            if (created.Value is not { } name)
            {
                return created.IsCancelled ? OperationResult.Cancelled() : OperationResult.Failure([.. created.Problems]);
            }

            made.Server = server;
            made.Database = name;
            break;
        }

        return OperationResult.Success();
    }

    /// <summary>Nothing half made stays: not the folder, not the row, not the database.</summary>
    private async Task TakeAwayAsync(Made made)
    {
        // Not the caller's token: after the user stopped it, this still has to be done.
        if (made is { Server: { } server, Database: { } database })
        {
            var removed = await _databases.RemoveAsync(server, database, CancellationToken.None).ConfigureAwait(false);

            if (!removed.IsSuccess)
            {
                _log.LogWarning("The database {Database} of an unfinished project was not removed", database);
            }
        }

        await _builder.DiscardAsync(made.Folder).ConfigureAwait(false);

        // Last, so that one whose folder is only half gone when DevServer ends is still on the list as unfinished.
        if (made.Project is { } project)
        {
            await _projects.RemoveAsync(new RemoveProjectRequest { ProjectId = project }, CancellationToken.None).ConfigureAwait(false);
        }
    }

    private async Task<IReadOnlyList<IReadOnlyList<string>>> MissingAsync(
        IReadOnlyList<IReadOnlyList<PackageId>> needs,
        CancellationToken cancellationToken)
    {
        var listed = await _packages.ReadAsync(cancellationToken).ConfigureAwait(false);
        var missing = new List<IReadOnlyList<string>>();

        foreach (var group in needs)
        {
            if (!await IsAnyInstalledAsync(group, cancellationToken).ConfigureAwait(false))
            {
                missing.Add([.. group.Select(package =>
                    listed.Value?.FirstOrDefault(entry => entry.PackageId == package)?.Name ?? package.Value)]);
            }
        }

        return missing;
    }

    private static OperationResult<NewProject> Ended(OperationResult result) =>
        result.IsCancelled ? OperationResult<NewProject>.Cancelled() : Failed(result.Problems);

    private static OperationResult<NewProject> Failed(IReadOnlyList<Problem> problems) =>
        OperationResult<NewProject>.Failure([.. problems]);

    /// <summary>What exists so far, so that it can be taken away.</summary>
    private sealed class Made(string folder)
    {
        public string Folder { get; } = folder;

        public ProjectId? Project { get; set; }

        public DatabaseServer? Server { get; set; }

        public string? Database { get; set; }
    }

    /// <summary>Passes on what a program says, with the stage it belongs to.</summary>
    private sealed class Activity(NewProjectStage stage, Telling telling) : IProgress<string>
    {
        public void Report(string value) => telling.Reaches(stage, value);
    }

    /// <summary>Says how far it is, to whoever asked for it and to whoever looks.</summary>
    private sealed class Telling(IProjectJobHandle job, IProgress<NewProjectProgress>? progress)
    {
        public void Reaches(NewProjectStage stage, string? detail = null)
        {
            job.Reaches(
                stage switch
                {
                    NewProjectStage.Files => ProjectJobStep.Files,
                    NewProjectStage.Database => ProjectJobStep.Database,
                    NewProjectStage.Finishing => ProjectJobStep.Finishing,
                    _ => ProjectJobStep.Preparing,
                },
                detail);
            progress?.Report(new NewProjectProgress(stage, detail));
        }

        public void Concerns(ProjectId project)
        {
            job.Concerns(project);
            progress?.Report(new NewProjectProgress(NewProjectStage.Preparing, Project: project));
        }
    }
}
