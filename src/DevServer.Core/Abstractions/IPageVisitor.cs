using System.Text.Json.Serialization;
using DevServer.Core.Modules.ServiceManager;

namespace DevServer.Core.Abstractions;

/// <summary>
/// Asks a project's own site for a page, once, and collects what happened meanwhile. For the window and for the program
/// AI tools use.
/// </summary>
/// <remarks>
/// It never leaves this computer whatever the name in the address is, follows no redirect, and ends after a minute.
/// </remarks>
public interface IPageVisitor
{
    Task<PageAnswer> VisitAsync(PageRequest request, CancellationToken cancellationToken = default);
}

public sealed record PageRequest
{
    /// <summary>Where the project answers.</summary>
    public required Uri Address { get; init; }

    /// <summary>The project's servers, whose error logs are read.</summary>
    public required IReadOnlyList<ServiceSubject> Servers { get; init; }

    /// <summary>The logs the project itself writes, as they are when it is asked.</summary>
    public required Func<CancellationToken, Task<IReadOnlyList<string>>> OwnLogs { get; init; }

    /// <summary>
    /// Whether to catch what the page shows with dump() also where nobody does. Without this it is only listened to
    /// while the user has turned that on, and the page keeps its values otherwise.
    /// </summary>
    public bool TakesDumps { get; init; }

    /// <summary>How many of the newest lines of the logs to keep.</summary>
    public int MostLines { get; init; } = 60;
}

/// <summary>What a page answered, and what happened while it did.</summary>
public sealed record PageAnswer
{
    public required string Address { get; init; }

    public int? Status { get; init; }

    public string? Failure { get; init; }

    public string? ContentType { get; init; }

    public string? RedirectsTo { get; init; }

    public long Milliseconds { get; init; }

    public string Body { get; init; } = string.Empty;

    public int BodyLength { get; init; }

    public IReadOnlyList<PageDump> Dumps { get; init; } = [];

    public bool DumpsNeedRepair { get; init; }

    public IReadOnlyList<string> NewErrors { get; init; } = [];

    /// <summary>The same by the log they were written to.</summary>
    [JsonIgnore]
    public IReadOnlyList<PageLog> NewIn { get; init; } = [];

    /// <summary>Whether nobody answered in time, though somebody was there.</summary>
    [JsonIgnore]
    public bool TookTooLong { get; init; }

    /// <summary>Where the page ended itself to show a value, or null.</summary>
    [JsonIgnore]
    public PageDump? EndedAt { get; init; }

    /// <summary>A text as short as this, with how much of it is left out.</summary>
    public static string Cut(string text, int most)
    {
        ArgumentNullException.ThrowIfNull(text);

        return text.Length <= most ? text : string.Concat(text.AsSpan(0, most), $"\n… {text.Length - most} more characters");
    }
}

public sealed record PageDump(string File, int Line, string Label, string Value);

/// <summary>What was written to one log while the page was made, oldest first.</summary>
public sealed record PageLog(string Path, IReadOnlyList<string> Lines);
