using System.Text.Json;
using DevServer.Core.Abstractions;
using Microsoft.Extensions.Logging;

namespace DevServer.Packages.Declarations;

/// <summary>Reads the programs people write code in, out of <c>ProjectTypes.json</c>.</summary>
public sealed class DeclaredEditors : IEditorSource
{
    private readonly IDeclarationSource _content;
    private readonly ILogger<DeclaredEditors> _log;

    public DeclaredEditors(IDeclarationSource content, ILogger<DeclaredEditors> log)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(log);

        _content = content;
        _log = log;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<KnownEditor>> ReadAsync(CancellationToken cancellationToken = default)
    {
        var content = await _content.ReadProjectTypesAsync(cancellationToken).ConfigureAwait(false);
        var editors = content is null ? null : Parse(content);

        if (editors is null)
        {
            _log.LogError("The list of editors could not be read");
        }

        return editors ?? [];
    }

    /// <summary>The whole list, or null when any of it is wrong.</summary>
    public static IReadOnlyList<KnownEditor>? Parse(string content)
    {
        EditorsDocument? document;

        try
        {
            document = JsonSerializer.Deserialize<EditorsDocument>(content, JsonSerializerOptions.Web);
        }
        catch (JsonException)
        {
            return null;
        }

        var entries = document?.Editors ?? [];

        return entries.All(IsWhole) && entries.DistinctBy(entry => entry.Id, StringComparer.OrdinalIgnoreCase).Count() == entries.Count
            ? [.. entries.Select(entry => new KnownEditor(entry.Id!, entry.Name!, entry.Program!, entry.Places!))]
            : null;
    }

    /// <summary>A program is a name, and a place begins where Windows says: nothing leads anywhere else.</summary>
    private static bool IsWhole(EditorEntry entry) =>
        !string.IsNullOrWhiteSpace(entry.Id) && !string.IsNullOrWhiteSpace(entry.Name) &&
        entry.Program?.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) == true && entry.Program.IndexOfAny(['/', '\\', ':', '*']) < 0 &&
        entry.Places is { Count: > 0 } &&
        entry.Places.All(place => place.StartsWith('%') && !place.Split('/', '\\').Contains("..", StringComparer.Ordinal));

    private sealed record EditorsDocument(IReadOnlyList<EditorEntry>? Editors);

    private sealed record EditorEntry(string? Id, string? Name, string? Program, IReadOnlyList<string>? Places);
}
