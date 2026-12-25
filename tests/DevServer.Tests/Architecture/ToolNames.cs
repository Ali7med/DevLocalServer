using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace DevServer.Tests.Architecture;

/// <summary>
/// The names of the tools this application ships a description of, and where they are found in an assembly.
/// </summary>
/// <remarks>
/// Taken from the shipped descriptions and not from a list here, so a tool that is added is watched for from that
/// day on.
/// </remarks>
internal static partial class ToolNames
{
    /// <summary>Words in those names that name no tool: they say what it is, or who makes it.</summary>
    private static readonly string[] Ordinary =
    [
        "another", "app", "c", "cli", "compiler", "database", "driver", "for", "http", "js", "microsoft", "net", "pdo", "program", "server",
        "sql", "static", "tools", "tunnel", "website", "wp",
    ];

    public static IReadOnlyList<string> All { get; } = Read();

    /// <summary>Whether a text names one of them. A short name has to be a word of its own: "digit" is not git.</summary>
    public static bool IsNamedIn(string text) => Pattern.IsMatch(text) || Pattern.IsMatch(Words().Replace(text, " "));

    /// <summary>Every text in the code of an assembly: what it loads, and its constants.</summary>
    public static IReadOnlyList<string> TextsIn(Assembly assembly)
    {
        using var file = File.OpenRead(assembly.Location);
        using var image = new PEReader(file);
        var metadata = image.GetMetadataReader();
        var texts = new HashSet<string>(StringComparer.Ordinal);

        for (var handle = MetadataTokens.UserStringHandle(1); !handle.IsNil; handle = metadata.GetNextHandle(handle))
        {
            texts.Add(metadata.GetUserString(handle));
        }

        foreach (var field in metadata.FieldDefinitions.Select(metadata.GetFieldDefinition))
        {
            if (!field.GetDefaultValue().IsNil &&
                metadata.GetConstant(field.GetDefaultValue()) is { TypeCode: ConstantTypeCode.String } constant)
            {
                texts.Add((string)metadata.GetBlobReader(constant.Value).ReadConstant(ConstantTypeCode.String)!);
            }
        }

        return [.. texts.Order(StringComparer.Ordinal)];
    }

    private static Regex Pattern { get; } = new(
        string.Join('|', All.Select(name => name.Length > 4 ? Regex.Escape(name) : $"(?<![a-z0-9]){Regex.Escape(name)}(?![a-z0-9])")),
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static IReadOnlyList<string> Read()
    {
        var content = Path.Combine(AppContext.BaseDirectory, "Content");
        var names = new List<string>();

        foreach (var file in Directory.EnumerateFiles(Path.Combine(content, "Declarations"), "*.json"))
        {
            using var declaration = Open(file);
            names.Add(declaration.RootElement.GetProperty("id").GetString()!);
            names.Add(declaration.RootElement.GetProperty("name").GetString()!);
        }

        using var types = Open(Path.Combine(content, "ProjectTypes.json"));
        names.AddRange(types.RootElement.GetProperty("types").EnumerateArray().Select(type => type.GetProperty("id").GetString()!));
        names.AddRange(types.RootElement.GetProperty("tools").EnumerateArray().Select(tool => tool.GetProperty("name").GetString()!));

        return
        [
            .. names
                .SelectMany(name => name.ToLowerInvariant().Split([' ', '-', '.', '(', ')'], StringSplitOptions.RemoveEmptyEntries))
                .Except(Ordinary)
                .Distinct()
                .Order(StringComparer.Ordinal),
        ];
    }

    private static JsonDocument Open(string file) => JsonDocument.Parse(
        File.ReadAllText(file), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });

    /// <summary>Between two words of a name in code, as in GitFolder.</summary>
    [GeneratedRegex("(?<=[a-z0-9])(?=[A-Z])")]
    private static partial Regex Words();
}
