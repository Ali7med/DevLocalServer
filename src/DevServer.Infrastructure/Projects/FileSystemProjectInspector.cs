using System.IO;
using System.Text.Json;
using DevServer.Core.Abstractions;
using DevServer.Core.Results;
using Microsoft.Extensions.Logging;

namespace DevServer.Infrastructure.Projects;

/// <summary>
/// Looks at a Project's directory, and does nothing else to it.
/// </summary>
/// <remarks>
/// <para>
/// The realization of `14` §6.1's "project inspection is L1". Every member of this type is a
/// question: does this path resolve, is anything there, is what is there a directory. There
/// is no member that creates, writes, moves or deletes, and that absence is the whole point
/// — `04` requires that importing a Project not modify the project files, and the Project
/// Manager holds this contract and no other over that path.
/// </para>
/// <para>
/// <b>It resolves; it does not create.</b> <see cref="Path.GetFullPath(string)"/> normalizes
/// text without touching the disk, which is exactly what is needed: the store must hold an
/// absolute path — a relative one would resolve against the process's current directory the
/// next time anybody used it — and resolving it must not bring the directory into existence
/// as a side effect of asking about it.
/// </para>
/// <para>
/// Every failure is translated at this boundary (`14` §17.3 rule 2). The framework throws
/// for a path the operating system will not accept, and above this line failure is data.
/// </para>
/// </remarks>
internal sealed class FileSystemProjectInspector : IProjectInspector
{
    /// <summary>More than anybody keeps beside each other, and enough to be no reason to wait.</summary>
    private const int MostFolders = 300;

    /// <summary>What a project has inside it, and is none itself.</summary>
    private static readonly string[] Parts = ["node_modules", "vendor"];

    /// <inheritdoc />
    public Task<IReadOnlyList<string>> FoldersAsync(string fullPath, CancellationToken cancellationToken = default) => Task.Run<IReadOnlyList<string>>(
        () =>
        {
            try
            {
                return
                [
                    .. new DirectoryInfo(fullPath)
                        .EnumerateDirectories("*", new EnumerationOptions
                        {
                            IgnoreInaccessible = true, AttributesToSkip = FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint,
                        })
                        .Where(folder => !folder.Name.StartsWith('.') && !Parts.Contains(folder.Name, StringComparer.OrdinalIgnoreCase))
                        .Take(MostFolders)
                        .OrderBy(folder => folder.Name, StringComparer.OrdinalIgnoreCase)
                        .Select(folder => folder.FullName),
                ];
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _log.LogWarning(ex, "The folders in {Folder} could not be listed", fullPath);
                return [];
            }
        },
        cancellationToken);

    /// <summary>Names this component in a <see cref="Problem"/>.</summary>
    private const string Component = "ProjectInspector";

    private readonly ILogger<FileSystemProjectInspector> _log;

    public FileSystemProjectInspector(ILogger<FileSystemProjectInspector> log)
    {
        _log = log;
    }

    /// <inheritdoc />
    public Task<OperationResult<ProjectLocation>> InspectAsync(
        string location,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(location);

        return Task.Run(() => Inspect(location), cancellationToken);
    }

    /// <summary>Resolves the path and reports what is at it.</summary>
    /// <remarks>
    /// A path that is not there is a <em>success</em> carrying <c>Exists = false</c>, not a
    /// failure. The caller decides what an absence means: registration refuses it, and
    /// identification reports it as the thing manual selection cannot fix. Only a path the
    /// operating system will not resolve at all is a failure here, because that is the one
    /// case where there is no answer to give.
    /// </remarks>
    /// <inheritdoc />
    public Task<string?> ReadWordAsync(string location, IReadOnlyList<string> files, CancellationToken cancellationToken = default) =>
        Task.Run(
            () =>
            {
                try
                {
                    foreach (var file in files.Select(name => Path.Combine(location, name)).Where(File.Exists))
                    {
                        return File.ReadLines(file).FirstOrDefault()?.Trim();
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
                {
                    // It is then as if the project said nothing.
                    _log.LogWarning(ex, "What {Location} asks for could not be read", location);
                }

                return null;
            },
            cancellationToken);

    private OperationResult<ProjectLocation> Inspect(string location)
    {
        try
        {
            var fullPath = Path.GetFullPath(location);

            // Asked separately rather than inferred from one another. A path may exist as a
            // file, and telling the user "that folder is missing" when they picked their
            // application's entry point sends them looking for a folder that is right there.
            var isDirectory = Directory.Exists(fullPath);
            var exists = isDirectory || File.Exists(fullPath);

            return OperationResult<ProjectLocation>.Success(new ProjectLocation
            {
                FullPath = fullPath,
                Exists = exists,
                IsDirectory = isDirectory,
            });
        }
        catch (Exception ex) when (ex is ArgumentException
                                       or NotSupportedException
                                       or PathTooLongException
                                       or IOException
                                       or UnauthorizedAccessException
                                       or System.Security.SecurityException)
        {
            // Translated rather than propagated. Above this line failure is data (§17.3 rule
            // 2), and a caller that has to tell the user which folder to choose cannot catch
            // six exception types to find out.
            _log.LogWarning(ex, "Project location {Location} could not be examined", location);

            return OperationResult<ProjectLocation>.Failure(Problem.Error(
                ProblemCodes.ProjectLocationUnreadable,
                component: Component,
                detail: ex.Message));
        }
    }

    /// <inheritdoc />
    public Task<ProjectTypeMarks?> RecogniseAsync(
        string fullPath,
        IReadOnlyList<ProjectTypeMarks> types,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(fullPath);
        ArgumentNullException.ThrowIfNull(types);

        return Task.Run(() => types.FirstOrDefault(type => Fits(fullPath, type)), cancellationToken);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<ProjectProcessMark>> ProcessesAsync(
        string location,
        ProjectTypeMarks type,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(location);
        ArgumentNullException.ThrowIfNull(type);

        return type.Processes.Count == 0
            ? Task.FromResult<IReadOnlyList<ProjectProcessMark>>([])
            : Task.Run<IReadOnlyList<ProjectProcessMark>>(
                () => [.. type.Processes.Where(mark => mark.When is not { } when || Has(Path.Combine(location, when.File), when)).DistinctBy(mark => mark.Id)],
                cancellationToken);
    }

    private bool Has(string manifest, ProjectProcessCondition wanted) =>
        File.Exists(manifest) &&
        (wanted.Script is not { } script || Names(manifest, script, "scripts")) &&
        (wanted.Package is not { } package || Names(manifest, package, "require", "dependencies", "devDependencies"));

    private bool Fits(string folder, ProjectTypeMarks type) =>
        type.All.All(file => File.Exists(Path.Combine(folder, file))) &&
        (type.Any.Count == 0 || type.Any.Any(file => File.Exists(Path.Combine(folder, file)))) &&
        (type.Requires is not { } required || Names(Path.Combine(folder, required.File), required.Package, "require"));

    /// <summary>Whether a JSON manifest requires a package.</summary>
    private bool Names(string manifest, string name, params ReadOnlySpan<string> lists)
    {
        try
        {
            if (Path.GetExtension(manifest).Equals(".toml", StringComparison.OrdinalIgnoreCase))
            {
                return NamesInToml(File.ReadLines(manifest), name);
            }

            using var stream = File.OpenRead(manifest);
            using var document = JsonDocument.Parse(
                stream, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });

            foreach (var list in lists)
            {
                if (document.RootElement.ValueKind == JsonValueKind.Object &&
                    document.RootElement.TryGetProperty(list, out var named) &&
                    named.ValueKind == JsonValueKind.Object &&
                    named.TryGetProperty(name, out _))
                {
                    return true;
                }
            }

            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            _log.LogInformation(ex, "{Manifest} could not be read to recognise its project", manifest);
            return false;
        }
    }

    /// <summary>
    /// Whether a TOML manifest depends on a package: <c>name = …</c> among its dependencies, or a
    /// table of its own for it. Nothing else of the format is needed to know that.
    /// </summary>
    internal static bool NamesInToml(IEnumerable<string> lines, string name)
    {
        var isInList = false;

        foreach (var line in lines.Select(line => line.Trim()))
        {
            if (line.StartsWith('['))
            {
                var table = line.Split('#')[0].Trim().Trim('[', ']').Trim();
                isInList = table == "dependencies";

                if (table == $"dependencies.{name}" || table == $"dependencies.\"{name}\"")
                {
                    return true;
                }
            }
            else if (isInList && line.Split(['=', '.'], 2)[0].Trim().Trim('"') == name)
            {
                return true;
            }
        }

        return false;
    }
}
