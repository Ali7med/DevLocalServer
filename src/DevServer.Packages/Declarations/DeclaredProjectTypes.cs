using System.Text.Json;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Results;

namespace DevServer.Packages.Declarations;

/// <summary>Reads the shipped list of Project kinds (CR-26).</summary>
public sealed class DeclaredProjectTypes : IProjectTypeSource
{
    private const string Origin = "ProjectTypes.json";

    private readonly IDeclarationSource _content;

    public DeclaredProjectTypes(IDeclarationSource content)
    {
        ArgumentNullException.ThrowIfNull(content);

        _content = content;
    }

    /// <inheritdoc />
    public async Task<OperationResult<IReadOnlyList<ProjectTypeMarks>>> ReadAsync(CancellationToken cancellationToken = default)
    {
        var content = await _content.ReadProjectTypesAsync(cancellationToken).ConfigureAwait(false);

        return content is null
            ? Refused("missing")
            : Parse(content);
    }

    public static OperationResult<IReadOnlyList<ProjectTypeMarks>> Parse(string content)
    {
        TypesDocument? document;

        try
        {
            document = JsonSerializer.Deserialize<TypesDocument>(content, JsonSerializerOptions.Web);
        }
        catch (JsonException ex)
        {
            return Refused(ex.Message);
        }

        var types = new List<ProjectTypeMarks>();

        foreach (var entry in document?.Types ?? [])
        {
            IReadOnlyList<string> all = entry.All ?? [];
            IReadOnlyList<string> any = entry.Any ?? [];
            var files = all.Concat(any).Concat(entry.Requires is { } required ? [required.File] : []);

            // An entry with no condition would fit every folder and hide everything after it.
            if (!ProjectType.TryCreate(entry.Id, out var type) ||
                string.IsNullOrWhiteSpace(entry.Name) ||
                (all.Count == 0 && any.Count == 0 && entry.Requires is null) ||
                entry.Requires is { Package: null or "" } ||
                !files.All(IsInsideTheProject) ||
                !TryReadPackages(entry.Needs, out var needs) ||
                !TryReadPackages(entry.Uses, out var uses))
            {
                return Refused(entry.Id ?? "?");
            }

            types.Add(new ProjectTypeMarks
            {
                Type = type.Value,
                Name = entry.Name,
                All = all,
                Any = any,
                Requires = entry.Requires,
                Needs = needs,
                Uses = uses,
            });
        }

        return types.Count > 0
            ? OperationResult<IReadOnlyList<ProjectTypeMarks>>.Success(types)
            : Refused("empty");
    }

    private static bool TryReadPackages(
        IReadOnlyList<IReadOnlyList<string>>? declared,
        out IReadOnlyList<IReadOnlyList<PackageId>> groups)
    {
        var read = new List<IReadOnlyList<PackageId>>();
        groups = read;

        foreach (var group in declared ?? [])
        {
            var packages = new List<PackageId>();

            foreach (var name in group)
            {
                if (!PackageId.TryCreate(name, out var package))
                {
                    return false;
                }

                packages.Add(package.Value);
            }

            // A need nothing can meet would leave every such Project waiting for it.
            if (packages.Count == 0)
            {
                return false;
            }

            read.Add(packages);
        }

        return true;
    }

    private static bool IsInsideTheProject(string? file) =>
        !string.IsNullOrWhiteSpace(file) && file[0] is not ('/' or '\\') && !file.Contains(':', StringComparison.Ordinal) &&
        !file.Split('/', '\\').Contains("..", StringComparer.Ordinal);

    private static OperationResult<IReadOnlyList<ProjectTypeMarks>> Refused(string detail) =>
        OperationResult<IReadOnlyList<ProjectTypeMarks>>.Failure(
            Problem.Error(ProblemCodes.ProjectTypesUnreadable, Origin, detail));

    private sealed record TypesDocument(IReadOnlyList<TypeEntry>? Types);

    private sealed record TypeEntry(
        string? Id,
        string? Name,
        IReadOnlyList<string>? All,
        IReadOnlyList<string>? Any,
        RequiredPackage? Requires,
        IReadOnlyList<IReadOnlyList<string>>? Needs,
        IReadOnlyList<IReadOnlyList<string>>? Uses);
}
