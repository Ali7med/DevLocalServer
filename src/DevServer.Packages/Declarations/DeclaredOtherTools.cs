using System.Text.Json;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using Microsoft.Extensions.Logging;

namespace DevServer.Packages.Declarations;

/// <summary>Reads the other tools projects can be brought from, out of <c>ProjectTypes.json</c> (CR-67).</summary>
public sealed class DeclaredOtherTools : IOtherToolSource
{
    private readonly IDeclarationSource _content;
    private readonly ILogger<DeclaredOtherTools> _log;

    public DeclaredOtherTools(IDeclarationSource content, ILogger<DeclaredOtherTools> log)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(log);

        _content = content;
        _log = log;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<OtherTool>> ReadAsync(CancellationToken cancellationToken = default)
    {
        var content = await _content.ReadProjectTypesAsync(cancellationToken).ConfigureAwait(false);
        var tools = content is null ? null : Parse(content);

        if (tools is null)
        {
            _log.LogError("The list of other tools could not be read");
        }

        return tools ?? [];
    }

    /// <summary>The whole list, or null when any of it is wrong.</summary>
    public static IReadOnlyList<OtherTool>? Parse(string content)
    {
        ToolsDocument? document;

        try
        {
            document = JsonSerializer.Deserialize<ToolsDocument>(content, JsonSerializerOptions.Web);
        }
        catch (JsonException)
        {
            return null;
        }

        var tools = new List<OtherTool>();

        foreach (var entry in document?.Tools ?? [])
        {
            var databases = new List<OtherToolDatabases>();

            foreach (var declared in entry.Databases ?? [])
            {
                var into = new List<PackageId>();

                foreach (var name in declared.Into ?? [])
                {
                    if (!PackageId.TryCreate(name, out var package))
                    {
                        return null;
                    }

                    into.Add(package.Value);
                }

                if (!IsInside(declared.Programs) || string.IsNullOrEmpty(declared.Settings) || into.Count == 0 ||
                    (declared.Data is not null && !IsInside(declared.Data)) ||
                    declared.Server is not { Count: > 0 } || declared.Dump is not { Count: > 0 } || declared.Client is not { Count: > 0 } ||
                    (declared.Events ?? []).Append(declared.Describe).Any(question => question?.Contains(DeclaredDatabaseServer.DatabasePlaceholder, StringComparison.Ordinal) == false))
                {
                    return null;
                }

                databases.Add(new OtherToolDatabases
                {
                    Programs = declared.Programs!,
                    Settings = declared.Settings,
                    Data = declared.Data,
                    Server = declared.Server,
                    Dump = declared.Dump,
                    Client = declared.Client,
                    Own = declared.Own ?? [],
                    Into = into,
                    Describe = declared.Describe,
                    Events = declared.Events ?? [],
                });
            }

            // Without a mark every folder would be this tool.
            if (string.IsNullOrWhiteSpace(entry.Name) || entry.Marks is not { Count: > 0 } ||
                !entry.Marks.Append(entry.Sites).Concat(entry.Places ?? []).All(IsInside))
            {
                return null;
            }

            tools.Add(new OtherTool
            {
                Name = entry.Name,
                Places = entry.Places ?? [],
                Marks = entry.Marks,
                Sites = entry.Sites!,
                Skip = entry.Skip ?? [],
                Databases = databases,
            });
        }

        return tools;
    }

    private static bool IsInside(string? path) =>
        !string.IsNullOrWhiteSpace(path) && path[0] is not ('/' or '\\') && !path.Contains(':', StringComparison.Ordinal) &&
        !path.Split('/', '\\').Contains("..", StringComparer.Ordinal);

    private sealed record ToolsDocument(IReadOnlyList<ToolEntry>? Tools);

    private sealed record ToolEntry(
        string? Name,
        IReadOnlyList<string>? Places,
        IReadOnlyList<string>? Marks,
        string? Sites,
        IReadOnlyList<string>? Skip,
        IReadOnlyList<DatabasesEntry>? Databases);

    private sealed record DatabasesEntry(
        string? Programs,
        string? Settings,
        string? Data,
        IReadOnlyList<string>? Server,
        IReadOnlyList<string>? Dump,
        IReadOnlyList<string>? Client,
        IReadOnlyList<string>? Own,
        IReadOnlyList<string>? Into,
        string? Describe,
        IReadOnlyList<string>? Events);
}
