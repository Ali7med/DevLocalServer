using System.Collections.Concurrent;
using System.IO;
using System.Text;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using Microsoft.Extensions.Logging;

namespace DevServer.Infrastructure.Sharing;

/// <summary>Keeps each public name in a file, held open for as long as it is true.</summary>
/// <remarks>
/// The window opens the way in, and the program AI tools start writes the same web server's settings
/// (CR-74), so both have to know the name. Windows deletes the file when its last holder closes it, which
/// happens however that process ends. After a power cut one may stay behind: nobody holds it then, and
/// that is how it is told from a true one.
/// </remarks>
internal sealed class PublicNames(IAppPaths paths, ILogger<PublicNames> log) : IPublicNames, IDisposable
{
    /// <summary>Another process looking whether a file is still held can be in the way for a moment.</summary>
    private const int Attempts = 10;

    private static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(20);

    private readonly string _folder = Path.Combine(paths.DataDirectory, "shared");
    private readonly ConcurrentDictionary<ProjectId, (string Name, FileStream File)> _own = new();

    public string? NameOf(ProjectId project)
    {
        if (_own.TryGetValue(project, out var own))
        {
            return own.Name;
        }

        var file = FileOf(project);

        return File.Exists(file) && IsHeld(file) ? Read(file) : null;
    }

    public bool Set(ProjectId project, string name)
    {
        Remove(project);

        for (var attempt = 1; ; attempt++)
        {
            FileStream? file = null;

            try
            {
                Directory.CreateDirectory(_folder);
                file = new FileStream(
                    FileOf(project), FileMode.Create, FileAccess.ReadWrite, FileShare.Read, bufferSize: 1, FileOptions.DeleteOnClose);
                file.Write(Encoding.UTF8.GetBytes(name));
                file.Flush(flushToDisk: false);
                _own[project] = (name, file);

                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                file?.Dispose();

                if (attempt == Attempts)
                {
                    log.LogError(ex, "The public name of {Project} could not be written down", project.Value);
                    return false;
                }

                Thread.Sleep(Pause);
            }
        }
    }

    public void Remove(ProjectId project)
    {
        if (_own.TryRemove(project, out var own))
        {
            own.File.Dispose();
        }
    }

    public void Dispose()
    {
        foreach (var project in _own.Keys)
        {
            Remove(project);
        }
    }

    private string FileOf(ProjectId project) => Path.Combine(_folder, project.Value + ".name");

    /// <summary>
    /// Whether a living process holds the file for writing. One that nobody holds is left from a process
    /// that could not clean up, and is deleted.
    /// </summary>
    private bool IsHeld(string file)
    {
        try
        {
            // Refused while somebody writes to it, because that is not shared here.
            using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
            {
            }
        }
        catch (FileNotFoundException)
        {
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return true;
        }

        try
        {
            // Only while nobody else has it: sharing may begin again at this moment.
            new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None, bufferSize: 1, FileOptions.DeleteOnClose).Dispose();
            log.LogInformation("{File} was left behind and is deleted", file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.LogDebug(ex, "{File} is left behind and could not be deleted", file);
        }

        return false;
    }

    /// <summary>The name, or null when there is none in it yet. Nothing else may reach a web server's settings.</summary>
    private static string? Read(string file)
    {
        try
        {
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            var name = reader.ReadToEnd();

            return Uri.CheckHostName(name) == UriHostNameType.Dns ? name : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
