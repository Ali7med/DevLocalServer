using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Results;

namespace DevServer.Tests.Support;

/// <summary>Knows whatever a test says about the databases of projects.</summary>
internal sealed class FakeProjectDatabases : IProjectDatabases
{
    public ProjectDatabaseUse? Use { get; set; }

    public List<Project> Users { get; } = [];

    public List<string> Deleted { get; } = [];

    public Problem? Refusal { get; set; }

    public Task<ProjectDatabaseUse?> OfAsync(ProjectId project, CancellationToken cancellationToken = default) => Task.FromResult(Use);

    public Task<IReadOnlyList<Project>> UsersAsync(DatabaseServer server, string database, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<Project>>([.. Users]);

    public Task<OperationResult> DeleteAsync(ProjectDatabase database, CancellationToken cancellationToken = default)
    {
        Deleted.Add(database.Name);

        return Task.FromResult(Refusal is { } refusal ? OperationResult.Failure(refusal) : OperationResult.Success());
    }
}
