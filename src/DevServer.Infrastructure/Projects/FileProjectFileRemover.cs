using System.IO;
using DevServer.Core.Abstractions;
using DevServer.Core.Results;
using Microsoft.Extensions.Logging;

namespace DevServer.Infrastructure.Projects;

/// <summary>
/// Deletes a Project's own directory, when the user has asked for it and approved it.
/// </summary>
/// <remarks>
/// <para>
/// The one capability in the Project Manager's graph that can destroy something this
/// application did not create. `04` permits it — "unless explicitly requested by the user" —
/// and slice 3.10 puts an approval in front of it. Whether it was requested and whether it
/// was approved are the module's decisions; this type carries them out and decides nothing
/// (`14` §5.7).
/// </para>
/// <para>
/// <b>What it does own is the refusal.</b> A drive root, or a path with no parent, is
/// refused outright. `04`'s permission is to delete a Project's files; a Project registered
/// at the root of a drive would turn that permission into the deletion of a machine, and the
/// check has to live next to the deletion because that is the only code that could get it
/// wrong. This is the same reasoning
/// <see cref="Packages.FileInstallationRemover"/> uses when it re-checks a containment it
/// derived itself: a recursive delete that trusts its argument is one refactor away from
/// being handed something else.
/// </para>
/// <para>
/// <b>Recursive, and it has to be.</b> A project directory is the user's, so nothing here
/// has a record of what is inside it — unlike an installation, whose created paths are
/// known. Deleting only what was recorded is not an option, because nothing was recorded.
/// What makes this safe is that the directory is not chosen here: it is the location the
/// user registered, that they asked to delete, and that they were shown in the approval.
/// </para>
/// <para>
/// A locked file is reported, never thrown (`14` §17.2 class 1): the user has an editor open
/// on their own project, and the answer is to close it and try again. The outcome says
/// plainly whether anything is left, because "removed" and "mostly removed" send them to two
/// different places (Rule 13).
/// </para>
/// </remarks>
internal sealed class FileProjectFileRemover : IProjectFileRemover
{
    /// <summary>Names this component in a <see cref="Problem"/>.</summary>
    private const string Component = "ProjectFileRemover";

    private readonly ILogger<FileProjectFileRemover> _log;

    public FileProjectFileRemover(ILogger<FileProjectFileRemover> log)
    {
        _log = log;
    }

    /// <inheritdoc />
    public Task<ProjectFileRemovalOutcome> DeleteAsync(
        string location,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(location);

        return Task.Run(() => Delete(location), cancellationToken);
    }

    private ProjectFileRemovalOutcome Delete(string location)
    {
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
            _log.LogError("Refusing to delete {Location}: it is a filesystem root", fullPath);

            return Refused(ProblemCodes.ProjectLocationRefusedForDeletion, fullPath, detail: null);
        }

        if (!Directory.Exists(fullPath))
        {
            // Already gone. The postcondition the caller asked for holds, and a removal that
            // failed because something was already absent is a removal that cannot be
            // retried (Rule 12).
            return new ProjectFileRemovalOutcome { IsComplete = true };
        }

        try
        {
            Directory.Delete(fullPath, recursive: true);

            _log.LogInformation("Project directory {Location} was deleted at the user's request", fullPath);

            // Confirmed rather than assumed. A recursive delete can return having left a
            // handle-locked file behind on Windows, and reporting a completion that did not
            // happen is what would let the user believe their project was gone.
            return Directory.Exists(fullPath)
                ? Refused(ProblemCodes.ProjectFilesNotDeleted, fullPath, detail: null)
                : new ProjectFileRemovalOutcome { IsComplete = true };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Part of the tree may already be gone, and that is exactly why this is reported
            // rather than thrown: the user needs to know that a deletion started, so they do
            // not assume their project is intact.
            _log.LogWarning(ex, "Project directory {Location} could not be fully deleted", fullPath);

            return Refused(ProblemCodes.ProjectFilesNotDeleted, fullPath, ex.Message);
        }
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
