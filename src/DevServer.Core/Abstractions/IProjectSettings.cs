using DevServer.Core.Domain;
using DevServer.Core.Results;

namespace DevServer.Core.Abstractions;

/// <summary>Tells a Project, in its own settings file, where its database and its mail are (CR-65).</summary>
public interface IProjectSettings
{
    /// <summary>
    /// Writes the address, the database and what its Environment supplies. A kind without such a
    /// file is left alone and succeeds.
    /// </summary>
    /// <param name="database">Null leaves the database settings as they are.</param>
    /// <param name="withSecrets">
    /// Also writes new random keys. Only for a new Project: they would sign everyone out of a used one.
    /// </param>
    Task<OperationResult> WriteAsync(
        ProjectId projectId,
        string? database,
        bool withSecrets,
        CancellationToken cancellationToken = default);
}
