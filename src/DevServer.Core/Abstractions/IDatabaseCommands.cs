using DevServer.Core.Results;

namespace DevServer.Core.Abstractions;

/// <summary>Runs the programs a database came with (CR-65).</summary>
public interface IDatabaseCommands
{
    /// <summary>Runs one and returns what it wrote.</summary>
    Task<OperationResult<string>> RunAsync(DatabaseCommandRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// Writes what the program wrote to a compressed file. The file appears under its name only
    /// once it is complete.
    /// </summary>
    Task<OperationResult> SaveAsync(DatabaseCommandRequest request, string file, CancellationToken cancellationToken = default);

    /// <summary>Gives the program a file to read, compressed or not.</summary>
    Task<OperationResult> LoadAsync(DatabaseCommandRequest request, string file, CancellationToken cancellationToken = default);
}

/// <param name="Command">With the database's name already in it.</param>
/// <param name="Environment">Added to this application's own.</param>
public sealed record DatabaseCommandRequest(DatabaseCommand Command, IReadOnlyDictionary<string, string> Environment);
