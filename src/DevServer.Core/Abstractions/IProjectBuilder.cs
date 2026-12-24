using DevServer.Core.Results;

namespace DevServer.Core.Abstractions;

/// <summary>The work on disk that makes a new Project (CR-65).</summary>
public interface IProjectBuilder
{
    /// <summary>
    /// Makes the folder and returns its full path. Refused when something is already in it.
    /// </summary>
    Task<OperationResult<string>> ClaimFolderAsync(string parent, string name, CancellationToken cancellationToken = default);

    /// <summary>Makes a folder where there is none, and leaves one that is there as it is.</summary>
    Task<OperationResult> EnsureFolderAsync(string folder, CancellationToken cancellationToken = default);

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

    /// <summary>Copies everything in one folder into another, and changes nothing in the first (CR-67).</summary>
    /// <param name="activity">Told how much is copied.</param>
    /// <returns>What was not copied. A folder that cannot be opened and a link do not stop the rest.</returns>
    Task<OperationResult<LeftOutOfCopy>> CopyAsync(
        string source,
        string folder,
        IProgress<string>? activity = null,
        CancellationToken cancellationToken = default);

    /// <summary>What the settings file says for these names. Those it does not name are left out.</summary>
    Task<IReadOnlyDictionary<string, string>> ReadSettingsAsync(
        string folder,
        ProjectSettingsFile file,
        IReadOnlyList<string> names,
        CancellationToken cancellationToken = default);

    /// <summary>Writes these values into the settings file, and leaves the rest of it as it is.</summary>
    Task<OperationResult> WriteSettingsAsync(
        string folder,
        ProjectSettingsFile file,
        IReadOnlyDictionary<string, string> values,
        CancellationToken cancellationToken = default);
}
