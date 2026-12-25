using DevServer.Core.Abstractions;
using DevServer.Core.Results;

namespace DevServer.Tests.Support;

/// <summary>Connections held in memory.</summary>
internal sealed class FakeDatabaseConnections : IDatabaseConnections
{
    public List<DatabaseConnection> Kept { get; } = [];

    public IReadOnlyList<DatabaseConnection> Current => [.. Kept];

    public Task<OperationResult> SaveAsync(DatabaseConnection connection, CancellationToken cancellationToken = default)
    {
        Kept.RemoveAll(connection.IsSame);
        Kept.Add(connection);
        return Task.FromResult(OperationResult.Success());
    }

    public Task<OperationResult> RemoveAsync(DatabaseConnection connection, CancellationToken cancellationToken = default)
    {
        Kept.RemoveAll(connection.IsSame);
        return Task.FromResult(OperationResult.Success());
    }
}
