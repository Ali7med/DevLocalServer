using DevServer.Core.Domain;

namespace DevServer.Core.Abstractions;

/// <summary>Asks for the first page of a Project as a browser would, and says what came of it.</summary>
/// <remarks>Asking for a page can have effects, so it is asked for once each time, only at <c>/</c> and only with GET.</remarks>
public interface ISiteCheck
{
    /// <returns>Null for a Project that has no address.</returns>
    Task<SiteFinding?> CheckAsync(ProjectId projectId, CancellationToken cancellationToken = default);
}

public sealed record SiteFinding
{
    public required SiteState State { get; init; }

    /// <summary>Whether the user has something to do about it.</summary>
    public bool IsProblem => Cause is not null || State is SiteState.Fails or SiteState.Silent;

    public int? Status { get; init; }

    public long Milliseconds { get; init; }

    /// <summary>Whether the time ran out before there was an answer.</summary>
    public bool TookTooLong { get; init; }

    /// <summary>Where the page leads to, or null.</summary>
    public string? LeadsTo { get; init; }

    /// <summary>Which of the known reasons it is (<see cref="PageCause.Id"/>), or null when none fits.</summary>
    public string? Cause { get; init; }

    /// <summary>What the reason is about: a file, a table, a database, a server, a version.</summary>
    public string? Name { get; init; }

    /// <summary>Where that is set, or what is there instead of it.</summary>
    public string? In { get; init; }

    /// <summary>What the log or the page says went wrong.</summary>
    public string? Message { get; init; }

    /// <summary>The Project's own file it happened in, relative to its folder.</summary>
    public string? File { get; init; }

    public int? Line { get; init; }

    /// <summary>What can be done, or null when nothing here helps.</summary>
    public SiteRemedy? Remedy { get; init; }

    /// <summary>The log that says more, or null for the one the Project writes itself.</summary>
    public string? Log { get; init; }
}

public enum SiteState
{
    /// <summary>With a page, or with a way to one.</summary>
    Answers,

    /// <summary>With a status that says there is nothing to see here, which can be right.</summary>
    Declines,

    Fails,

    /// <summary>Nobody answered.</summary>
    Silent,

    /// <summary>Its own program runs and does not listen yet. It was not asked.</summary>
    NotYet,
}

/// <summary>One thing that can be done about it. The set is closed: each has its own words on the button.</summary>
public abstract record SiteRemedy
{
    private SiteRemedy()
    {
    }

    /// <summary>Brings what it lacks on this computer.</summary>
    public sealed record Prepare : SiteRemedy;

    /// <summary>Runs the step of its kind that makes the tables.</summary>
    public sealed record MakeTables : SiteRemedy;

    public sealed record Fix(ProblemFix What) : SiteRemedy;

    public sealed record UseVersion(PackageId Package, string Name, string Version) : SiteRemedy;

    /// <summary>No version that is installed would do.</summary>
    public sealed record FindVersion(string Name) : SiteRemedy;

    public sealed record OpenSettings(string Path) : SiteRemedy;

    public sealed record OpenFolder(string Path) : SiteRemedy;
}
