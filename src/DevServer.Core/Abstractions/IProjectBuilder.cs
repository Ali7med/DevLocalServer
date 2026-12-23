using DevServer.Core.Results;

namespace DevServer.Core.Abstractions;

/// <summary>The work on disk that makes a new Project (CR-65).</summary>
public interface IProjectBuilder
{
    /// <summary>
    /// Makes the folder and returns its full path. Refused when something is already in it.
    /// </summary>
    Task<OperationResult<string>> ClaimFolderAsync(string parent, string name, CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes a folder <see cref="ClaimFolderAsync"/> made, with everything in it. Any other is
    /// left alone, so that no caller can delete what the user already had.
    /// </summary>
    Task DiscardAsync(string folder);

    /// <summary>Does one piece of work in the folder.</summary>
    /// <param name="activity">Told what is happening, in the program's own words.</param>
    Task<OperationResult> WorkAsync(
        ProjectToolset tools,
        ProjectWork work,
        IProgress<string>? activity = null,
        CancellationToken cancellationToken = default);

    /// <summary>Writes these values into the settings file, and leaves the rest of it as it is.</summary>
    Task<OperationResult> WriteSettingsAsync(
        string folder,
        ProjectSettingsFile file,
        IReadOnlyDictionary<string, string> values,
        CancellationToken cancellationToken = default);
}
