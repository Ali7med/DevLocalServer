using DevServer.Core.Results;

namespace DevServer.Core.Abstractions;

/// <summary>
/// Reads and writes human-editable JSON configuration files.
/// </summary>
/// <remarks>
/// <para>
/// The JSON half of the Hybrid Storage Architecture (10-TECHNOLOGY_STACK.md). Operational
/// data must never be written through this contract.
/// </para>
/// <para>
/// Writes replace atomically: a crash mid-write must not destroy the previous file
/// (14-SOLUTION_ARCHITECTURE.md §10.6).
/// </para>
/// </remarks>
public interface IJsonFileStore
{
    /// <summary>
    /// Reads and deserializes a file.
    /// </summary>
    /// <returns>
    /// Success with the value; success with <see langword="null"/> when the file does not
    /// exist; failure when the file exists but cannot be read or parsed. A corrupt file
    /// is preserved for diagnosis rather than deleted.
    /// </returns>
    Task<OperationResult<T?>> ReadAsync<T>(string path, CancellationToken cancellationToken = default)
        where T : class;

    /// <summary>Serializes and writes a file, replacing any existing file atomically.</summary>
    Task<OperationResult> WriteAsync<T>(string path, T value, CancellationToken cancellationToken = default)
        where T : class;
}
