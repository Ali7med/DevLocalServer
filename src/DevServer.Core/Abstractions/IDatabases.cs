using DevServer.Core.Domain;
using DevServer.Core.Results;

namespace DevServer.Core.Abstractions;

/// <summary>The databases inside the installed database servers (CR-65).</summary>
public interface IDatabases
{
    /// <summary>Every installed version of every database Package.</summary>
    Task<IReadOnlyList<DatabaseServer>> ServersAsync(CancellationToken cancellationToken = default);

    /// <summary>One of them, or null when it is not installed or holds no databases.</summary>
    Task<DatabaseServer?> ServerAsync(PackageId package, string version, CancellationToken cancellationToken = default);

    /// <summary>The databases the user made, in the server's own order. The server has to run.</summary>
    Task<OperationResult<IReadOnlyList<string>>> ListAsync(DatabaseServer server, CancellationToken cancellationToken = default);

    /// <summary>
    /// Makes an empty database and returns its name: <paramref name="wanted"/> in the characters
    /// every server accepts, with a number after it when the name is taken.
    /// </summary>
    Task<OperationResult<string>> CreateAsync(DatabaseServer server, string wanted, CancellationToken cancellationToken = default);

    /// <summary>Makes an empty database of exactly this name.</summary>
    Task<OperationResult> MakeAsync(DatabaseServer server, string database, CancellationToken cancellationToken = default);

    /// <summary>
    /// <see cref="CreateAsync"/> with the character set and sort order <paramref name="file"/> was
    /// saved with. A server that does not know them makes one with its own, and that is reported.
    /// </summary>
    Task<OperationResult<string>> CreateLikeAsync(DatabaseServer server, string wanted, string file, CancellationToken cancellationToken = default);

    /// <summary><see cref="MakeAsync"/>, in the way of <see cref="CreateLikeAsync"/>.</summary>
    Task<OperationResult> MakeLikeAsync(DatabaseServer server, string database, string file, CancellationToken cancellationToken = default);

    /// <summary>Removes one. For what this application made itself, or has saved first.</summary>
    Task<OperationResult> RemoveAsync(DatabaseServer server, string database, CancellationToken cancellationToken = default);

    /// <summary>Writes one database to a compressed file, with what the database itself was made with.</summary>
    Task<OperationResult> SaveAsync(DatabaseServer server, string database, string file, CancellationToken cancellationToken = default);

    /// <summary>Reads a file into an existing database.</summary>
    Task<OperationResult> LoadAsync(DatabaseServer server, string database, string file, CancellationToken cancellationToken = default);
}

/// <summary>One installed database server.</summary>
public sealed record DatabaseServer
{
    public required PackageId PackageId { get; init; }

    public required string Version { get; init; }

    /// <summary>The product's name.</summary>
    public required string Name { get; init; }

    public required bool IsRunning { get; init; }

    public required DeclaredDatabaseServer Declared { get; init; }
}
