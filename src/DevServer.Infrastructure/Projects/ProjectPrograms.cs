using System.IO;
using DevServer.Core.Abstractions;
using DevServer.Infrastructure.Discovery;

namespace DevServer.Infrastructure.Projects;

/// <summary>Finds the program a piece of a Project's work runs.</summary>
internal static class ProjectPrograms
{
    /// <summary>What a program can be called on Windows, in the order a prompt looks for it.</summary>
    private static readonly string[] Suffixes = [".exe", ".bat", ".cmd"];

    /// <remarks>
    /// Usually only among the Project's own tools: another copy on this computer would be another version. Where the
    /// work says that this does not matter, the user's own is found as well.
    /// </remarks>
    public static string? Find(ProjectToolset tools, ProjectWork work, IEnvironmentFacts facts)
    {
        if (work.Run is not { Length: > 0 } program)
        {
            return null;
        }

        IEnumerable<string> folders = tools.Tools.Select(tool => tool.Directory);

        if (work.Anywhere)
        {
            folders = folders
                .Concat(work.Places.Select(place => facts.FolderPath(place.Folder) is { Length: > 0 } folder ? Path.Combine(folder, place.Relative) : string.Empty))
                .Concat(facts.SearchPathDirectories());
        }

        // An entry of the search path may be relative, and would then be a place in the Project.
        return folders
            .Where(Path.IsPathFullyQualified)
            .SelectMany(folder => Suffixes.Select(suffix => Path.Combine(folder, program + suffix)))
            .FirstOrDefault(File.Exists);
    }
}
