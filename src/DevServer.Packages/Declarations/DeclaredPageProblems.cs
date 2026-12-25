using System.Text.Json;
using System.Text.RegularExpressions;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Results;

namespace DevServer.Packages.Declarations;

/// <summary>Reads the shipped list of reasons why a first page fails.</summary>
public sealed class DeclaredPageProblems : IPageProblemSource
{
    private const string Origin = "PageProblems.json";

    /// <summary>A line of a log may be made to keep a search busy. It is one line of hundreds.</summary>
    private static readonly TimeSpan Longest = TimeSpan.FromMilliseconds(200);

    private readonly IDeclarationSource _content;
    private OperationResult<PageProblems>? _read;

    public DeclaredPageProblems(IDeclarationSource content)
    {
        ArgumentNullException.ThrowIfNull(content);

        _content = content;
    }

    /// <inheritdoc />
    public async Task<OperationResult<PageProblems>> ReadAsync(CancellationToken cancellationToken = default) =>
        _read ??= await _content.ReadPageProblemsAsync(cancellationToken).ConfigureAwait(false) is { } content ? Parse(content) : Refused("missing");

    public static OperationResult<PageProblems> Parse(string content)
    {
        try
        {
            var document = JsonSerializer.Deserialize<Document>(content, JsonSerializerOptions.Web);
            var causes = new List<PageCause>();

            foreach (var entry in document?.Causes ?? [])
            {
                if (Read(entry) is not { } cause || causes.Any(other => other.Id == cause.Id))
                {
                    return Refused(entry.Id ?? "?");
                }

                causes.Add(cause);
            }

            return causes.Count == 0 ? Refused("empty") : OperationResult<PageProblems>.Success(new PageProblems
            {
                Causes = causes,
                Failures = Patterns(document!.Failures),
                Messages = Patterns(document.Messages),
                Places = Patterns(document.Places),
                Libraries = document.Libraries ?? [],
                Entrances = document.Entrances ?? [],
            });
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException)
        {
            // A pattern that is none is an argument that is none.
            return Refused(ex.Message);
        }
    }

    private static PageCause? Read(Entry entry)
    {
        var says = (entry.Says ?? []).Select(text => new PageMark(Pattern(text)))
            .Concat((entry.Names ?? new Dictionary<string, IReadOnlyList<string>>()).SelectMany(named => named.Value.Select(text => new PageMark(Pattern(text), named.Key))))
            .ToList();
        PackageId? package = null;

        // The identifier names the texts. One without a condition would be said of every page that fails.
        if (string.IsNullOrEmpty(entry.Id) || !entry.Id.All(letter => char.IsAsciiLetterLower(letter) || letter == '-') ||
            (says.Count == 0 && entry.LeadsTo is null && entry.Page is null && !entry.Ends && entry.Without is not { Count: > 0 } && entry.State is null) ||
            !TryRead<PageState>(entry.State, out var state) ||
            !TryRead<PageRemedy>(entry.Remedy, out var remedy) ||
            (entry.Package is not null && !PackageId.TryCreate(entry.Package, out package)) ||
            (remedy is PageRemedy.TurnOnModule or PageRemedy.UseVersion && package is null) ||
            (remedy is PageRemedy.StartServer && state is not (PageState.DatabaseStopped or PageState.ServerStopped)) ||
            entry.Without?.Any(file => string.IsNullOrWhiteSpace(file) || file.Contains("..", StringComparison.Ordinal) || Path.IsPathRooted(file)) == true)
        {
            return null;
        }

        return new PageCause
        {
            Id = entry.Id,
            Status = entry.Status ?? [],
            Says = says,
            LeadsTo = entry.LeadsTo is { } leads ? Pattern(leads) : null,
            Page = entry.Page is { } page ? Pattern(page) : null,
            Ends = entry.Ends,
            Without = entry.Without ?? [],
            State = state,
            Remedy = remedy,
            Package = package,
        };
    }

    private static bool TryRead<T>(string? text, out T value)
        where T : struct, Enum
    {
        value = default;
        return text is null || (Enum.TryParse(text, ignoreCase: true, out value) && Enum.IsDefined(value) && !char.IsDigit(text[0]));
    }

    private static IReadOnlyList<Regex> Patterns(IReadOnlyList<string>? texts) => [.. (texts ?? []).Select(Pattern)];

    private static Regex Pattern(string text) => new(text, RegexOptions.CultureInvariant, Longest);

    private static OperationResult<PageProblems> Refused(string detail) =>
        OperationResult<PageProblems>.Failure(Problem.Error(ProblemCodes.PageProblemsUnreadable, Origin, detail));

    private sealed record Document(
        IReadOnlyList<Entry>? Causes,
        IReadOnlyList<string>? Failures,
        IReadOnlyList<string>? Messages,
        IReadOnlyList<string>? Places,
        IReadOnlyList<string>? Libraries,
        IReadOnlyList<string>? Entrances);

    private sealed record Entry(
        string? Id,
        IReadOnlyList<int>? Status,
        IReadOnlyList<string>? Says,
        IReadOnlyDictionary<string, IReadOnlyList<string>>? Names,
        string? LeadsTo,
        string? Page,
        bool Ends,
        IReadOnlyList<string>? Without,
        string? State,
        string? Remedy,
        string? Package);
}
