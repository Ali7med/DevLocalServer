using System.IO;

namespace DevServer.Infrastructure.Projects;

/// <summary>Some tools, Git among them, leave files that are read only, and Windows takes none of those away.</summary>
internal static class ReadOnlyFiles
{
    /// <summary>Clears the mark in the folder. What a link leads to is not part of it, also when the folder is one.</summary>
    /// <exception cref="IOException">A file could not be changed.</exception>
    /// <exception cref="UnauthorizedAccessException">A file may not be changed.</exception>
    public static void Release(string folder)
    {
        var directory = new DirectoryInfo(folder);

        if (directory.LinkTarget is not null)
        {
            return;
        }

        foreach (var file in directory.EnumerateFiles("*", new EnumerationOptions
        {
            RecurseSubdirectories = true,
            AttributesToSkip = FileAttributes.ReparsePoint,
        }).Where(file => file.IsReadOnly))
        {
            file.IsReadOnly = false;
        }
    }
}
