using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.EnvironmentManager;
using DevServer.Core.Modules.ProjectManager;
using DevServer.Core.Results;

namespace DevServer.Core.Capabilities;

/// <summary>Compares what the Projects' settings files say with the installed servers.</summary>
public sealed class ProjectDatabases : IProjectDatabases
{
    private readonly IProjectOperations _projects;
    private readonly IEnvironmentOperations _environments;
    private readonly IProjectTypeSource _types;
    private readonly IProjectBuilder _builder;
    private readonly IDatabases _databases;
    private readonly IDatabaseBackups _backups;
    private readonly ISuppliedServiceControl _services;

    public ProjectDatabases(
        IProjectOperations projects,
        IEnvironmentOperations environments,
        IProjectTypeSource types,
        IProjectBuilder builder,
        IDatabases databases,
        IDatabaseBackups backups,
        ISuppliedServiceControl services)
    {
        _projects = projects;
        _environments = environments;
        _types = types;
        _builder = builder;
        _databases = databases;
        _backups = backups;
        _services = services;
    }

    /// <inheritdoc />
    public async Task<ProjectDatabaseUse?> OfAsync(ProjectId project, CancellationToken cancellationToken = default)
    {
        if ((await _projects.GetAsync(project, cancellationToken).ConfigureAwait(false)).Value is not { } known)
        {
            return null;
        }

        var types = await TypesAsync(cancellationToken).ConfigureAwait(false);
        var servers = await _databases.ServersAsync(cancellationToken).ConfigureAwait(false);
        var found = await NamedAsync(known, types, servers, cancellationToken).ConfigureAwait(false);

        // Two that are installed can have the same port, and only one of them is what the Project runs on.
        if (found.Count > 1)
        {
            var supplies = await SuppliesAsync(project, cancellationToken).ConfigureAwait(false);
            found = [.. found.Where(use => supplies.Any(
                supplied => supplied.PackageId == use.Server.PackageId && supplied.Version == use.Server.Version))];
        }

        if (found is not [var (server, database)])
        {
            return null;
        }

        if (server.IsRunning &&
            (await _databases.ListAsync(server, cancellationToken).ConfigureAwait(false)).Value?.Contains(database, StringComparer.OrdinalIgnoreCase) != true)
        {
            return null;
        }

        return new ProjectDatabaseUse(
            new ProjectDatabase(server.PackageId, server.Version, database),
            $"{server.Name} {server.Version}",
            (await UsersAsync(server, database, cancellationToken).ConfigureAwait(false)).Any(user => user.Id != project));
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<Project>> UsersAsync(
        DatabaseServer server,
        string database,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(server);

        var types = await TypesAsync(cancellationToken).ConfigureAwait(false);
        var users = new List<Project>();

        // Another installed version that keeps its databases in the same folder has this very one, at a port of its own.
        IReadOnlyList<DatabaseServer> same = server.Declared.Folder is not { } folder ? [server] :
            [server, .. (await _databases.ServersAsync(cancellationToken).ConfigureAwait(false)).Where(other =>
                other.PackageId == server.PackageId && other.Version != server.Version &&
                string.Equals(other.Declared.Folder, folder, StringComparison.OrdinalIgnoreCase))];

        foreach (var project in await _projects.ListAsync(cancellationToken).ConfigureAwait(false))
        {
            // Asked of this server alone: where two have the same port, both answers are worth a warning.
            var found = await NamedAsync(project, types, same, cancellationToken).ConfigureAwait(false);

            if (found.Any(use => string.Equals(use.Database, database, StringComparison.OrdinalIgnoreCase)))
            {
                users.Add(project);
            }
        }

        return users;
    }

    /// <inheritdoc />
    public async Task<OperationResult> DeleteAsync(ProjectDatabase database, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(database);

        if (await _databases.ServerAsync(database.Package, database.Version, cancellationToken).ConfigureAwait(false) is not { } server)
        {
            return OperationResult.Failure(Problem.Error(ProblemCodes.PackageNotInstalled, database.Package.Value));
        }

        if (!server.IsRunning)
        {
            var started = await _services.StartAsync(database.Package, database.Version, cancellationToken).ConfigureAwait(false);

            if (!started.IsSuccess)
            {
                return started;
            }
        }

        var deleted = await _backups.DeleteDatabaseAsync(server, database.Name, cancellationToken).ConfigureAwait(false);

        return deleted.IsSuccess || deleted.Problems is [{ Code: ProblemCodes.DatabaseGone }] ? OperationResult.Success()
            : deleted.IsCancelled ? OperationResult.Cancelled()
            : OperationResult.Failure([.. deleted.Problems]);
    }

    private async Task<IReadOnlyList<ProjectTypeMarks>> TypesAsync(CancellationToken cancellationToken) =>
        (await _types.ReadAsync(cancellationToken).ConfigureAwait(false)).Value ?? [];

    private async Task<IReadOnlyList<SuppliedPackage>> SuppliesAsync(ProjectId project, CancellationToken cancellationToken) =>
        (await _projects.AssignedEnvironmentAsync(project, cancellationToken).ConfigureAwait(false)).Value is { } assigned
            ? (await _environments.GetAsync(assigned, cancellationToken).ConfigureAwait(false)).Value?.Supplies ?? []
            : [];

    /// <summary>The databases a Project's settings name on these servers.</summary>
    private async Task<IReadOnlyList<(DatabaseServer Server, string Database)>> NamedAsync(
        Project project,
        IReadOnlyList<ProjectTypeMarks> types,
        IReadOnlyList<DatabaseServer> servers,
        CancellationToken cancellationToken)
    {
        if (types.FirstOrDefault(type => type.Type == project.Type)?.Settings is not { } file)
        {
            return [];
        }

        var said = await _builder
            .ReadSettingsAsync(project.Location, file, [.. file.With.SelectMany(part => part.Values.Keys).Distinct()], cancellationToken)
            .ConfigureAwait(false);

        // The same question "Prepare it" asks, and the same answer.
        return [.. servers
            .Select(server => (server, Name: ProjectDatabasePlace.NameOn(file, said, server)))
            .Where(use => use.Name is not null)
            .Select(use => (use.server, use.Name!))];
    }
}
