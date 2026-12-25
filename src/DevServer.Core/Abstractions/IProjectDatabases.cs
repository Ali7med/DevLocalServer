using DevServer.Core.Domain;
using DevServer.Core.Results;

namespace DevServer.Core.Abstractions;

/// <summary>Which database belongs to which Project, read out of the Projects' own settings files.</summary>
/// <remarks>
/// A Project uses a database when its settings name this computer, the port of an installed server and the database on
/// it. Nothing is concluded from a name alone: two servers can each have a database called shop.
/// </remarks>
public interface IProjectDatabases
{
    /// <summary>The database of a Project, or null when its settings do not say for certain which one that is.</summary>
    Task<ProjectDatabaseUse?> OfAsync(ProjectId project, CancellationToken cancellationToken = default);

    /// <summary>The Projects whose settings name this database.</summary>
    Task<IReadOnlyList<Project>> UsersAsync(DatabaseServer server, string database, CancellationToken cancellationToken = default);

    /// <summary>
    /// Saves a Project's database and then deletes it. Its server is started for that when it is stopped. One that is
    /// not there any more needs nothing.
    /// </summary>
    Task<OperationResult> DeleteAsync(ProjectDatabase database, CancellationToken cancellationToken = default);
}

/// <param name="Server">What to call the server it is on.</param>
/// <param name="IsShared">Whether the settings of another Project name it too.</param>
public sealed record ProjectDatabaseUse(ProjectDatabase Database, string Server, bool IsShared);
