using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.EnvironmentManager;
using DevServer.Core.Modules.ProjectManager;
using DevServer.Core.Results;

namespace DevServer.Core.Capabilities;

/// <summary>Copies sites and databases out of another tool, and makes Projects of them (CR-67).</summary>
public sealed class ProjectImporter : IProjectImporter
{
    private readonly IOtherToolSource _known;
    private readonly IOtherToolReader _reader;
    private readonly IProjectTypeSource _types;
    private readonly IProjectInspector _inspector;
    private readonly IProjectBuilder _builder;
    private readonly IProjectOperations _projects;
    private readonly IProjectEnvironmentSetup _setup;
    private readonly IProjectSettings _settings;
    private readonly IDatabases _databases;
    private readonly ISuppliedServiceControl _services;
    private readonly IPackageIndexSource _packages;

    public ProjectImporter(
        IOtherToolSource known,
        IOtherToolReader reader,
        IProjectTypeSource types,
        IProjectInspector inspector,
        IProjectBuilder builder,
        IProjectOperations projects,
        IProjectEnvironmentSetup setup,
        IProjectSettings settings,
        IDatabases databases,
        ISuppliedServiceControl services,
        IPackageIndexSource packages)
    {
        _known = known;
        _reader = reader;
        _types = types;
        _inspector = inspector;
        _builder = builder;
        _projects = projects;
        _setup = setup;
        _settings = settings;
        _databases = databases;
        _services = services;
        _packages = packages;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<ImportSource>> FindAsync(CancellationToken cancellationToken = default)
    {
        var known = await _known.ReadAsync(cancellationToken).ConfigureAwait(false);
        var sources = new List<ImportSource>();

        foreach (var tool in await _reader.FindAsync(known, cancellationToken).ConfigureAwait(false))
        {
            sources.Add(await DescribeAsync(tool, cancellationToken).ConfigureAwait(false));
        }

        return sources;
    }

    /// <inheritdoc />
    public async Task<ImportSource?> LookAsync(string folder, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);

        var known = await _known.ReadAsync(cancellationToken).ConfigureAwait(false);

        return await _reader.LookAsync(folder, known, cancellationToken).ConfigureAwait(false) is { } tool
            ? await DescribeAsync(tool, cancellationToken).ConfigureAwait(false)
            : null;
    }

    /// <inheritdoc />
    public async Task<OperationResult<ImportReport>> ImportAsync(
        ImportRequest request,
        IProgress<ImportProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var failures = new List<ImportFailure>();
        var moved = new List<ImportedDatabase>();
        var sites = new List<ImportedSite>();
        DatabaseServer? server = null;

        try
        {
            if (request.Databases.Count > 0)
            {
                var into = request.Source.Tool.Databases.SelectMany(found => found.Into).Distinct().ToList();
                var chosen = await ServerAsync(into, cancellationToken).ConfigureAwait(false);

                if (chosen is null)
                {
                    return OperationResult<ImportReport>.Success(new ImportReport
                    {
                        MissingServer = await NamesAsync(into, cancellationToken).ConfigureAwait(false),
                    });
                }

                if (!chosen.IsRunning)
                {
                    var started = await _services.StartAsync(chosen.PackageId, chosen.Version, cancellationToken).ConfigureAwait(false);

                    if (!started.IsSuccess)
                    {
                        return OperationResult<ImportReport>.Failure([.. started.Problems]);
                    }
                }

                server = chosen;
                var stopped = await MoveDatabasesAsync(request, server, moved, failures, progress, cancellationToken).ConfigureAwait(false);

                // Before anything was copied, and only the user can change it.
                if (stopped is { } problem)
                {
                    return OperationResult<ImportReport>.Failure(problem);
                }
            }

            foreach (var site in request.Sites.Where(site => site.Type is not null))
            {
                progress?.Report(new ImportProgress(ImportStage.Site, site.Name));
                var result = await MoveSiteAsync(site, request.Parent, moved, server, progress, cancellationToken).ConfigureAwait(false);

                if (result.Value is { } done)
                {
                    sites.Add(done);
                }
                else if (result.IsCancelled)
                {
                    break;
                }
                else
                {
                    failures.Add(new ImportFailure(site.Name, result.Problems));
                }
            }
        }
        catch (OperationCanceledException)
        {
            // What is complete stays, and is reported.
        }

        return cancellationToken.IsCancellationRequested && moved.Count == 0 && sites.Count == 0
            ? OperationResult<ImportReport>.Cancelled()
            : OperationResult<ImportReport>.Success(new ImportReport
            {
                Sites = sites,
                Databases = moved,
                Failures = failures,
                Server = server is null ? null : $"{server.Name} {server.Version}",
            });
    }

    /// <returns>Why none of them could be read, when that is for the user to change.</returns>
    private async Task<Problem?> MoveDatabasesAsync(
        ImportRequest request,
        DatabaseServer server,
        List<ImportedDatabase> moved,
        List<ImportFailure> failures,
        IProgress<ImportProgress>? progress,
        CancellationToken cancellationToken)
    {
        var left = request.Databases.ToList();

        foreach (var found in request.Source.Tool.Databases)
        {
            var wanted = found.Names.Where(name => left.Contains(name, StringComparer.OrdinalIgnoreCase)).ToList();

            if (wanted.Count == 0)
            {
                continue;
            }

            left.RemoveAll(name => wanted.Contains(name, StringComparer.OrdinalIgnoreCase));
            progress?.Report(new ImportProgress(ImportStage.ReadingDatabases));

            var opened = await _reader.OpenAsync(found, cancellationToken).ConfigureAwait(false);

            if (opened.Value is not { } source)
            {
                if (opened.IsCancelled)
                {
                    return null;
                }

                if (opened.Problems.FirstOrDefault(problem => problem.Code is ProblemCodes.ImportToolRunning or ProblemCodes.ImportNoSpace) is { } stopping)
                {
                    return stopping;
                }

                failures.AddRange(wanted.Select(name => new ImportFailure(name, opened.Problems)));
                continue;
            }

            await using (source.ConfigureAwait(false))
            {
                foreach (var name in wanted)
                {
                    progress?.Report(new ImportProgress(ImportStage.Database, name));
                    var result = await MoveDatabaseAsync(source, server, name, cancellationToken).ConfigureAwait(false);

                    if (result.Value is { } now)
                    {
                        moved.Add(new ImportedDatabase(name, now));
                    }
                    else if (result.IsCancelled)
                    {
                        return null;
                    }
                    else
                    {
                        failures.Add(new ImportFailure(name, result.Problems));
                    }
                }
            }
        }

        return null;
    }

    private async Task<OperationResult<string>> MoveDatabaseAsync(
        IOtherToolServer source,
        DatabaseServer server,
        string name,
        CancellationToken cancellationToken)
    {
        var file = Path.Combine(source.Folder, $"{Guid.NewGuid():N}.sql.gz");
        var saved = await source.SaveAsync(name, file, cancellationToken).ConfigureAwait(false);

        if (!saved.IsSuccess)
        {
            return Ended(saved);
        }

        var created = await _databases.CreateAsync(server, name, cancellationToken).ConfigureAwait(false);

        if (created.Value is not { } now)
        {
            return created;
        }

        var loaded = await _databases.LoadAsync(server, now, file, cancellationToken).ConfigureAwait(false);

        if (loaded.IsSuccess)
        {
            return created;
        }

        // Half of one is worse than none. It was made here a moment ago.
        await _databases.RemoveAsync(server, now, CancellationToken.None).ConfigureAwait(false);
        return Ended(loaded);

        static OperationResult<string> Ended(OperationResult result) => result.IsCancelled
            ? OperationResult<string>.Cancelled()
            : OperationResult<string>.Failure([.. result.Problems]);
    }

    private async Task<OperationResult<ImportedSite>> MoveSiteAsync(
        ImportSite site,
        string parent,
        List<ImportedDatabase> moved,
        DatabaseServer? server,
        IProgress<ImportProgress>? progress,
        CancellationToken cancellationToken)
    {
        var claimed = await _builder.ClaimFolderAsync(parent, site.Name, cancellationToken).ConfigureAwait(false);

        if (claimed.Value is not { } folder)
        {
            return OperationResult<ImportedSite>.Failure([.. claimed.Problems]);
        }

        var copied = await _builder
            .CopyAsync(site.Folder, folder, progress is null ? null : new Activity(site.Name, progress), cancellationToken)
            .ConfigureAwait(false);

        if (!copied.IsSuccess)
        {
            await _builder.DiscardAsync(folder).ConfigureAwait(false);
            return copied.IsCancelled ? OperationResult<ImportedSite>.Cancelled() : OperationResult<ImportedSite>.Failure([.. copied.Problems]);
        }

        var registered = await _projects.ImportAsync(
            new ProjectRegistrationRequest { Name = site.Name, Location = folder, Type = site.Type!.Type },
            CancellationToken.None).ConfigureAwait(false);

        if (registered.Value is not { } project)
        {
            await _builder.DiscardAsync(folder).ConfigureAwait(false);
            return OperationResult<ImportedSite>.Failure([.. registered.Problems]);
        }

        // It is there now. What follows makes it easier to start, and can be done later on its row.
        // It runs on the server its data went to, which need not be the one a new Project would get.
        var database = moved.FirstOrDefault(entry => string.Equals(entry.Original, site.Database, StringComparison.OrdinalIgnoreCase));
        ProjectDatabase? own = null;

        if (database is not null && server is not null)
        {
            own = new ProjectDatabase(server.PackageId, server.Version, database.Name);
            await _setup
                .SetUpAsync(project.Id, new SuppliedPackage { PackageId = server.PackageId, Version = server.Version }, CancellationToken.None)
                .ConfigureAwait(false);
        }
        else
        {
            await _setup.SetUpAsync(project.Id, CancellationToken.None).ConfigureAwait(false);
        }

        var written = await _settings
            .WriteAsync(project.Id, own, ProjectSettingsUse.Moved, CancellationToken.None)
            .ConfigureAwait(false);

        return OperationResult<ImportedSite>.Success(new ImportedSite(project, own is not null && written.IsSuccess));
    }

    private async Task<ImportSource> DescribeAsync(FoundTool tool, CancellationToken cancellationToken)
    {
        var types = (await _types.ReadAsync(cancellationToken).ConfigureAwait(false)).Value ?? [];
        var sites = new List<ImportSite>();

        foreach (var folder in tool.Sites)
        {
            var type = await _inspector.RecogniseAsync(folder, types, cancellationToken).ConfigureAwait(false);
            var database = type?.Settings is { } settings
                ? await DatabaseOfAsync(folder, settings, cancellationToken).ConfigureAwait(false)
                : null;

            sites.Add(new ImportSite(Path.GetFileName(folder), folder, type, database));
        }

        return new ImportSource
        {
            Tool = tool,
            Sites = sites,
            Databases = [.. tool.Databases.SelectMany(found => found.Names).Distinct(StringComparer.OrdinalIgnoreCase)],
        };
    }

    /// <summary>The name its settings file gives where this application would write one.</summary>
    private async Task<string?> DatabaseOfAsync(string folder, ProjectSettingsFile settings, CancellationToken cancellationToken)
    {
        var names = settings.With
            .SelectMany(part => part.Values)
            .Where(value => value.Value == DeclaredDatabaseServer.DatabasePlaceholder)
            .Select(value => value.Key)
            .Distinct()
            .ToList();

        var read = await _builder.ReadSettingsAsync(folder, settings, names, cancellationToken).ConfigureAwait(false);

        return read.Values.FirstOrDefault(value => value.Length > 0);
    }

    /// <summary>The first of these that is installed, and of its versions one that already runs.</summary>
    private async Task<DatabaseServer?> ServerAsync(List<PackageId> into, CancellationToken cancellationToken)
    {
        var servers = await _databases.ServersAsync(cancellationToken).ConfigureAwait(false);

        return into
            .Select(package => servers.Where(server => server.PackageId == package).OrderByDescending(server => server.IsRunning).FirstOrDefault())
            .FirstOrDefault(server => server is not null);
    }

    private async Task<IReadOnlyList<string>> NamesAsync(List<PackageId> packages, CancellationToken cancellationToken)
    {
        var listed = await _packages.ReadAsync(cancellationToken).ConfigureAwait(false);

        return [.. packages.Select(package => listed.Value?.FirstOrDefault(entry => entry.PackageId == package)?.Name ?? package.Value)];
    }

    private sealed class Activity(string name, IProgress<ImportProgress> progress) : IProgress<string>
    {
        public void Report(string value) => progress.Report(new ImportProgress(ImportStage.Site, name, value));
    }
}
