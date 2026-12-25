using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using DevServer.Core.Abstractions;
using DevServer.Core.Results;
using DevServer.Infrastructure.Storage;
using Microsoft.Extensions.Logging;

namespace DevServer.Infrastructure.Projects;

/// <inheritdoc />
internal sealed partial class ProjectLogFiles(ILogger<ProjectLogFiles> log) : IProjectLogFiles
{
    /// <summary>Every byte is one letter of it and comes back as it was, whatever the file is written in.</summary>
    private static readonly Encoding AsItIs = Encoding.Latin1;

    /// <inheritdoc />
    public Task<IReadOnlyList<ProjectLogFile>> FindAsync(string folder, string pattern, CancellationToken cancellationToken = default) =>
        Task.Run(() => Find(folder, pattern), cancellationToken);

    private IReadOnlyList<ProjectLogFile> Find(string folder, string pattern)
    {
        var start = pattern.LastIndexOf('/') + 1;
        var place = pattern[..start];
        var directory = Path.Combine(folder, place.Replace('/', Path.DirectorySeparatorChar));

        try
        {
            if (!Directory.Exists(directory))
            {
                return [];
            }

            return
            [
                .. new DirectoryInfo(directory).EnumerateFiles(pattern[start..])
                    .Where(file => RealPath.IsInside(folder, file.FullName))
                    .OrderByDescending(file => file.LastWriteTimeUtc).ThenByDescending(file => file.Name, StringComparer.Ordinal)
                    .Select(file => new ProjectLogFile(place + file.Name, place + Day().Replace(file.Name, string.Empty), file.FullName))
                    .DistinctBy(file => file.Set, StringComparer.OrdinalIgnoreCase),
            ];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.LogWarning(ex, "The logs in {Folder} could not be listed", directory);
            return [];
        }
    }

    /// <inheritdoc />
    public Task<IReadOnlyDictionary<string, bool>?> SwitchesAsync(
        string folder, string file, IReadOnlyList<string> names, CancellationToken cancellationToken = default) =>
        Task.Run<IReadOnlyDictionary<string, bool>?>(
            () => Read(folder, file) is { } text ? names.ToDictionary(name => name, name => DefinedSwitches.IsOn(text, name), StringComparer.Ordinal) : null,
            cancellationToken);

    /// <inheritdoc />
    public Task<OperationResult> SwitchAsync(
        string folder, string file, IReadOnlyList<string> on, IReadOnlyList<string> off, CancellationToken cancellationToken = default) =>
        Task.Run(
            async () =>
            {
                if (Read(folder, file) is not { } text)
                {
                    return OperationResult.Failure(Problem.Error(ProblemCodes.ProjectSettingsNotWritten, file));
                }

                if (DefinedSwitches.Switch(text, on, off) is not { } switched)
                {
                    log.LogInformation("{File} in {Folder} turns its log on in a way of its own, and was left as it is", file, folder);
                    return OperationResult.Failure(Problem.Error(ProblemCodes.ProjectLogNotTurnedOn, file, string.Join(", ", on)));
                }

                if (switched == text)
                {
                    return OperationResult.Success();
                }

                try
                {
                    var path = Path.Combine(folder, file);
                    WholeFile.TakeAwayLeft(path);
                    await SettingsFile.WriteAsync(folder, path, new SettingsFile.Content(switched, AsItIs)).ConfigureAwait(false);
                    return OperationResult.Success();
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    log.LogError(ex, "{File} in {Folder} could not be written", file, folder);
                    return OperationResult.Failure(Problem.Error(ProblemCodes.ProjectSettingsNotWritten, file, ex.Message));
                }
            },
            cancellationToken);

    private string? Read(string folder, string file)
    {
        var path = Path.Combine(folder, file);

        try
        {
            return RealPath.IsInside(folder, path) && new FileInfo(path).Length <= SettingsFile.MostBytes ? AsItIs.GetString(File.ReadAllBytes(path)) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.LogWarning(ex, "{File} could not be read", path);
            return null;
        }
    }

    /// <summary>The day in the name of a log that begins a new file each day.</summary>
    [GeneratedRegex(@"[-_.]?\d{4}-?\d{2}-?\d{2}(?!\d)")]
    private static partial Regex Day();
}
