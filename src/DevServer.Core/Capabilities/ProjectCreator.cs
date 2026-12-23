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
    private readonly ILogger<ProjectCreator> _log;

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
        ILogger<ProjectCreator> log)
    {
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
        _log = log;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<ProjectTypeMarks>> KindsAsync(CancellationToken cancellationToken = default)
    {
        var types = await _types.ReadAsync(cancellationToken).ConfigureAwait(false);

        return [.. (types.Value ?? []).Where(type => type.Create is not null)];
    }

    /// <inheritdoc />
    public async Task<OperationResult<NewProject>> CreateAsync(
        NewProjectRequest request,
        IProgress<NewProjectProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var kinds = await KindsAsync(cancellationToken).ConfigureAwait(false);

        if (kinds.FirstOrDefault(kind => kind.Type == request.Type) is not { Create: { } recipe } kind)
        {
            return Failed([Problem.Error(ProblemCodes.ProjectTypeUnsupported, detail: request.Type.Value)]);
        }

        if (string.IsNullOrWhiteSpace(request.Name))
        {
            return Failed([Problem.Error(ProblemCodes.ProjectNameMissing)]);
        }

        progress?.Report(new NewProjectProgress(NewProjectStage.Preparing));

        // Asked before anything is made, so that a missing Package leaves nothing behind.
        var missing = await MissingAsync([.. kind.Needs, .. recipe.Needs], cancellationToken).ConfigureAwait(false);

        if (missing.Count > 0)
        {
            return OperationResult<NewProject>.Success(new NewProject { Missing = missing });
        }

        var claimed = await _builder.ClaimFolderAsync(request.Parent, request.Name, cancellationToken).ConfigureAwait(false);

        if (claimed.Value is not { } folder)
        {
            return Failed(claimed.Problems);
        }

        var made = new Made(folder);

        try
        {
            var result = await MakeAsync(request, kind, recipe, made, progress, cancellationToken).ConfigureAwait(false);

            if (!result.IsSuccess)
            {
                await TakeAwayAsync(made).ConfigureAwait(false);
            }

            return result;
        }
        catch (Exception ex)
        {
            await TakeAwayAsync(made).ConfigureAwait(false);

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
        IProgress<NewProjectProgress>? progress,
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

        var prepared = await _setup.SetUpAsync(project.Id, cancellationToken).ConfigureAwait(false);
        var tools = await _tools.ForAsync(project.Id, cancellationToken).ConfigureAwait(false);

        if (!prepared.IsSuccess || tools.Value is not { } toolset)
        {
            return Failed([.. prepared.Problems, .. tools.Problems]);
        }

        var files = await WorkAsync(toolset, recipe.Fetch, NewProjectStage.Files, progress, cancellationToken).ConfigureAwait(false);

        if (!files.IsSuccess)
        {
            return Ended(files);
        }

        progress?.Report(new NewProjectProgress(NewProjectStage.Database));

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
        var finished = await WorkAsync(toolset, last, NewProjectStage.Finishing, progress, cancellationToken).ConfigureAwait(false);

        return finished.IsSuccess
            ? OperationResult<NewProject>.Success(new NewProject { Project = project, Database = made.Database })
            : Ended(finished);
    }

    private async Task<OperationResult> WorkAsync(
        ProjectToolset tools,
        IReadOnlyList<ProjectWork> pieces,
        NewProjectStage stage,
        IProgress<NewProjectProgress>? progress,
        CancellationToken cancellationToken)
    {
        progress?.Report(new NewProjectProgress(stage));

        foreach (var work in pieces)
        {
            var result = await _builder
                .WorkAsync(tools, work, progress is null ? null : new Activity(stage, progress), cancellationToken)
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

        if (made.Project is { } project)
        {
            await _projects.RemoveAsync(new RemoveProjectRequest { ProjectId = project }, CancellationToken.None).ConfigureAwait(false);
        }

        await _builder.DiscardAsync(made.Folder).ConfigureAwait(false);
    }

    private async Task<IReadOnlyList<IReadOnlyList<string>>> MissingAsync(
        IReadOnlyList<IReadOnlyList<PackageId>> needs,
        CancellationToken cancellationToken)
    {
        var listed = await _packages.ReadAsync(cancellationToken).ConfigureAwait(false);
        var missing = new List<IReadOnlyList<string>>();

        foreach (var group in needs)
        {
            var installed = false;

            foreach (var package in group)
            {
                installed |= (await _versions.InstalledAsync(package, cancellationToken).ConfigureAwait(false)).Count > 0;
            }

            if (!installed)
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
    private sealed class Activity(NewProjectStage stage, IProgress<NewProjectProgress> progress) : IProgress<string>
    {
        public void Report(string value) => progress.Report(new NewProjectProgress(stage, value));
    }
}
