using System.IO;
using DevServer.Core.Abstractions;
using DevServer.Core.Results;
using Microsoft.Extensions.Logging;

namespace DevServer.Infrastructure.Projects;

/// <summary>
/// Moves a Project's own directory to the Recycle Bin, when the user has asked for it.
/// </summary>
/// <remarks>
/// <para>
/// The one capability in the Project Manager's graph that can take away something this
/// application did not create. Whether it was requested and approved are the module's
/// decisions; this type carries them out and decides nothing (`14` §5.7).
/// </para>
/// <para>
/// <b>What it does own is the refusal.</b> A drive root, or a path with no parent, is
/// refused outright: a Project registered at the root of a drive would turn the permission to
/// remove a Project's files into the removal of a machine, and the check has to live next to
/// the only code that could get it wrong.
/// </para>
/// <para>
/// What stops it is reported, never thrown (`14` §17.2 class 1): the user has an editor open
/// on their own project, and the answer is to close it and try again.
/// </para>
/// </remarks>
internal sealed class FileProjectFileRemover : IProjectFileRemover
{
    /// <summary>Names this component in a <see cref="Problem"/>.</summary>
    private const string Component = "ProjectFileRemover";

    private readonly IRecycleBin _bin;
    private readonly ILogger<FileProjectFileRemover> _log;

    public FileProjectFileRemover(IRecycleBin bin, ILogger<FileProjectFileRemover> log)
    {
        _bin = bin;
        _log = log;
    }

    /// <inheritdoc />
    public async Task<ProjectFileRemovalOutcome> RecycleAsync(string location, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(location);

        string fullPath;

        try
        {
            fullPath = Path.GetFullPath(location);
        }
        catch (Exception ex) when (ex is ArgumentException
                                       or NotSupportedException
                                       or PathTooLongException
                                       or System.Security.SecurityException)
        {
            return Refused(ProblemCodes.ProjectLocationUnreadable, location, ex.Message);
        }

        if (IsRoot(fullPath))
        {
            // Refused before anything is enumerated. A Project whose location is a drive
            // root is either a mistake or an attack, and the difference does not matter:
            // neither one is a directory this application will remove.
            _log.LogError("Refusing to remove {Location}: it is a filesystem root", fullPath);

            return Refused(ProblemCodes.ProjectLocationRefusedForDeletion, fullPath, detail: null);
        }

        if (!Directory.Exists(fullPath))
        {
            return new ProjectFileRemovalOutcome { IsComplete = true };
        }

        try
        {
            await Task.Run(() => ReadOnlyFiles.Release(fullPath), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Windows may still take it, and says so if not.
            _log.LogWarning(ex, "Not every file in {Location} could be made writable", fullPath);
        }

        var outcome = await _bin.MoveAsync(fullPath, cancellationToken).ConfigureAwait(false);

        // Looked at rather than believed: what is reported as gone and is not would not be removed again.
        if (outcome == RecycleOutcome.Moved && !Directory.Exists(fullPath))
        {
            _log.LogInformation("Project directory {Location} was moved to the Recycle Bin at the user's request", fullPath);

            return new ProjectFileRemovalOutcome { IsComplete = true };
        }

        _log.LogWarning("Project directory {Location} was not moved to the Recycle Bin: {Outcome}", fullPath, outcome);

        return Refused(
            outcome == RecycleOutcome.Impossible ? ProblemCodes.ProjectFilesCannotBeRecycled : ProblemCodes.ProjectFilesNotRecycled,
            fullPath,
            detail: null);
    }

    /// <summary>Whether a path is a filesystem root, with nothing above it.</summary>
    /// <remarks>
    /// Compared against the framework's own answer for the path's root rather than against a
    /// pattern of drive letters, so a UNC share and a mapped drive are judged by the same
    /// rule as <c>C:\</c>. A path with no parent at all is treated the same way: there is
    /// nothing above it either.
    /// </remarks>
    private static bool IsRoot(string fullPath)
    {
        var root = Path.GetPathRoot(fullPath);

        return string.IsNullOrEmpty(root)
            || string.Equals(
                fullPath.TrimEnd(Path.DirectorySeparatorChar),
                root.TrimEnd(Path.DirectorySeparatorChar),
                StringComparison.OrdinalIgnoreCase)
            || Directory.GetParent(fullPath) is null;
    }

    private static ProjectFileRemovalOutcome Refused(string code, string target, string? detail) => new()
    {
        IsComplete = false,
        Problems = [Problem.Error(code, component: Component, detail: detail ?? target)],
    };
}
