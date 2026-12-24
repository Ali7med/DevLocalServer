namespace DevServer.Infrastructure.Projects;

/// <summary>Everything in a folder and the folders below it, for a copy that says what it leaves out.</summary>
/// <remarks>Windows' own recursive listing passes over a folder it may not open without a word.</remarks>
internal static class FolderWalk
{
    private static readonly EnumerationOptions Everything = new() { IgnoreInaccessible = false, AttributesToSkip = 0 };

    /// <param name="link">Told of every link. None is followed.</param>
    /// <param name="refused">Told of every folder below <paramref name="root"/> that cannot be opened.</param>
    /// <exception cref="UnauthorizedAccessException"><paramref name="root"/> itself cannot be opened.</exception>
    public static IEnumerable<FileSystemInfo> Read(DirectoryInfo root, Action<FileSystemInfo> link, Action<DirectoryInfo> refused)
    {
        var waiting = new Stack<DirectoryInfo>([root]);

        while (waiting.TryPop(out var folder))
        {
            FileSystemInfo[] entries;

            try
            {
                entries = folder.GetFileSystemInfos("*", Everything);
            }
            catch (UnauthorizedAccessException) when (!ReferenceEquals(folder, root))
            {
                refused(folder);
                continue;
            }

            foreach (var entry in entries)
            {
                if ((entry.Attributes & FileAttributes.ReparsePoint) != 0)
                {
                    link(entry);
                    continue;
                }

                if (entry is DirectoryInfo inner)
                {
                    waiting.Push(inner);
                }

                yield return entry;
            }
        }
    }
}
