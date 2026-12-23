using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Results;
using Microsoft.Extensions.Logging;

namespace DevServer.Infrastructure.Projects;

/// <summary><c>devserver.json</c> in a Project's folder (CR-69). Meant to be read by people and kept with the code.</summary>
internal sealed class ProjectBlueprintFile : IProjectBlueprintFile
{
    private const int CurrentFormat = 1;

    private const long Largest = 64 * 1024;

    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,

        // Arabic names as they are, instead of as numbers. It is a file and not a web page.
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly ILogger<ProjectBlueprintFile> _log;

    public ProjectBlueprintFile(ILogger<ProjectBlueprintFile> log)
    {
        _log = log;
    }

    /// <inheritdoc />
    public string Name => "devserver.json";

    /// <inheritdoc />
    public async Task<OperationResult<ProjectBlueprint?>> ReadAsync(string folder, CancellationToken cancellationToken = default)
    {
        var path = Path.Combine(folder, Name);

        try
        {
            if (!File.Exists(path))
            {
                return OperationResult<ProjectBlueprint?>.Success(null);
            }

            if (new FileInfo(path).Length > Largest)
            {
                return Unreadable("too large");
            }

            var document = JsonSerializer.Deserialize<Document>(await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false), Options);

            if (document is null || document.Format is null or < 1)
            {
                return Unreadable("format");
            }

            if (document.Format > CurrentFormat)
            {
                return OperationResult<ProjectBlueprint?>.Failure(Problem.Error(ProblemCodes.BlueprintTooNew, Name));
            }

            var packages = new List<WantedPackage>();
            var modules = new Dictionary<PackageId, IReadOnlyList<string>>();

            foreach (var (name, version) in document.Packages ?? [])
            {
                // It comes from a repository, so nothing in it is taken as a path or an address.
                if (!PackageId.TryCreate(name, out var package) || !PackageVersion.TryParse(version, out _))
                {
                    return Unreadable($"{name} {version}");
                }

                packages.Add(new WantedPackage(package.Value, version));
            }

            foreach (var (name, names) in document.Extensions ?? [])
            {
                if (!PackageId.TryCreate(name, out var package) || !names.All(ModuleList.IsName))
                {
                    return Unreadable(name);
                }

                modules[package.Value] = names;
            }

            return OperationResult<ProjectBlueprint?>.Success(new ProjectBlueprint
            {
                Name = document.Name,
                Type = ProjectType.TryCreate(document.Type, out var type) ? type : null,
                Packages = packages,
                Modules = modules,
                Database = document.Database,
                Settings = document.Settings ?? new Dictionary<string, string>(StringComparer.Ordinal),
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            _log.LogWarning(ex, "{File} could not be read", path);
            return Unreadable(ex.Message);
        }

        OperationResult<ProjectBlueprint?> Unreadable(string detail) =>
            OperationResult<ProjectBlueprint?>.Failure(Problem.Error(ProblemCodes.BlueprintUnreadable, Name, detail));
    }

    /// <inheritdoc />
    public async Task<OperationResult<string>> WriteAsync(string folder, ProjectBlueprint blueprint, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(blueprint);

        var path = Path.Combine(folder, Name);
        var partial = path + ".partial";

        try
        {
            var text = JsonSerializer.Serialize(
                new Document(
                    CurrentFormat,
                    blueprint.Name,
                    blueprint.Type?.Value,
                    blueprint.Packages.ToDictionary(package => package.PackageId.Value, package => package.Version ?? string.Empty),
                    blueprint.Modules.Count > 0 ? blueprint.Modules.ToDictionary(entry => entry.Key.Value, entry => entry.Value) : null,
                    blueprint.Database,
                    blueprint.Settings.Count > 0 ? blueprint.Settings : null),
                Options);

            await File.WriteAllTextAsync(partial, text + Environment.NewLine, cancellationToken).ConfigureAwait(false);
            File.Move(partial, path, overwrite: true);

            return OperationResult<string>.Success(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.LogError(ex, "{File} could not be written", path);
            return OperationResult<string>.Failure(Problem.Error(ProblemCodes.BlueprintNotWritten, Name, ex.Message));
        }
    }

    private sealed record Document(
        [property: JsonPropertyName("devserver")] int? Format,
        string? Name,
        string? Type,
        Dictionary<string, string>? Packages,
        Dictionary<string, IReadOnlyList<string>>? Extensions,
        string? Database,
        IReadOnlyDictionary<string, string>? Settings);
}
