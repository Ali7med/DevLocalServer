using System.IO;
using System.Text.Json;
using DevServer.Core.Abstractions;
using DevServer.Infrastructure.Discovery;
using Microsoft.Extensions.Logging;

namespace DevServer.Infrastructure.Projects;

/// <inheritdoc />
internal sealed class ProjectFolder(IEnvironmentFacts facts, ILogger<ProjectFolder> log) : IProjectFolder
{
    private static readonly JsonDocumentOptions Lenient = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    /// <inheritdoc />
    public Task<IReadOnlyList<ProjectWorkState>> LookAsync(
        string folder, IReadOnlyList<ProjectWork> pieces, CancellationToken cancellationToken = default) =>
        Task.Run<IReadOnlyList<ProjectWorkState>>(
            () =>
            [
                .. pieces
                    .Where(piece => piece.Where is not { } place || Fits(folder, place))
                    .Select(piece => new ProjectWorkState(piece, piece.Gives.Any(given => Path.Exists(Path.Combine(folder, given))))),
            ],
            cancellationToken);

    /// <inheritdoc />
    public Task<bool> HasFileAsync(string folder, string file, CancellationToken cancellationToken = default) =>
        Task.Run(() => File.Exists(Path.Combine(folder, file)), cancellationToken);

    /// <inheritdoc />
    public Task<bool> HasContentAsync(string folder, string file, CancellationToken cancellationToken = default) =>
        Task.Run(
            () =>
            {
                var path = Path.Combine(folder, file);

                try
                {
                    return File.Exists(path) && File.ReadLines(path).Any(line => !string.IsNullOrWhiteSpace(line));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // It is there, and what is in it is somebody's.
                    log.LogWarning(ex, "{File} could not be read", path);
                    return true;
                }
            },
            cancellationToken);

    /// <inheritdoc />
    public Task<bool> HasProgramAsync(ProjectToolset tools, ProjectWork work, CancellationToken cancellationToken = default) =>
        Task.Run(() => ProjectPrograms.Find(tools, work, facts) is not null, cancellationToken);

    private bool Fits(string folder, ProjectWorkPlace place) =>
        (place.Any.Count == 0 || place.Any.Any(file => File.Exists(Path.Combine(folder, file)))) &&
        (place.File is not { } file || Lists(Path.Combine(folder, file), place));

    private bool Lists(string manifest, ProjectWorkPlace place)
    {
        if (!File.Exists(manifest))
        {
            return false;
        }

        try
        {
            using var stream = File.OpenRead(manifest);
            using var document = JsonDocument.Parse(stream, Lenient);

            return document.RootElement.ValueKind == JsonValueKind.Object &&
                place.Lists.Any(name => document.RootElement.TryGetProperty(name, out var list) && list.ValueKind switch
                {
                    JsonValueKind.Object => place.Named is { } wanted ? list.TryGetProperty(wanted, out _) : list.EnumerateObject().Any(),
                    JsonValueKind.Array => place.Named is null && list.GetArrayLength() > 0,
                    _ => false,
                });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            log.LogInformation(ex, "{Manifest} could not be read to see what its project needs", manifest);
            return false;
        }
    }
}
