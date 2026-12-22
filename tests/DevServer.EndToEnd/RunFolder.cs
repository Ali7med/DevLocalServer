namespace DevServer.EndToEnd;

/// <summary>
/// The folder one run lives in. Only a folder holding this program's marker is ever deleted.
/// </summary>
internal sealed class RunFolder
{
    private const string MarkerName = ".devserver-end-to-end";

    private FileStream? _marker;

    private RunFolder(string path) => Path = path;

    public string Path { get; }

    private string Marker => System.IO.Path.Combine(Path, MarkerName);

    /// <summary>Creates the folder, replacing one an earlier run left behind.</summary>
    /// <exception cref="IOException">The folder is not this program's, or is in use by another run.</exception>
    public static RunFolder Create(string path)
    {
        var folder = new RunFolder(path);

        if (File.Exists(path) || Directory.Exists(path))
        {
            if (!File.Exists(folder.Marker))
            {
                throw new IOException($"'{path}' already exists and was not created by this program. Name a folder that does not exist.");
            }

            // Held open by a run in progress, so this throws rather than delete under it.
            using (File.Open(folder.Marker, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
            }

            Directory.Delete(path, recursive: true);
        }

        Directory.CreateDirectory(path);
        folder._marker = new FileStream(folder.Marker, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);

        return folder;
    }

    /// <summary>Leaves the folder on disk, still marked as this program's.</summary>
    public void Release() => _marker?.Dispose();

    /// <summary>Deletes the folder. Returns why it could not, or null.</summary>
    public async Task<string?> DeleteAsync()
    {
        Release();

        // A scanner or a program that has only just ended can hold a file for a moment.
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                // Subfolders first, the marker after them: a folder half deleted is still recognised.
                foreach (var directory in Directory.GetDirectories(Path))
                {
                    Directory.Delete(directory, recursive: true);
                }

                Directory.Delete(Path, recursive: true);
                return null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (attempt == 10)
                {
                    return ex.Message;
                }

                await Task.Delay(500);
            }
        }
    }
}
